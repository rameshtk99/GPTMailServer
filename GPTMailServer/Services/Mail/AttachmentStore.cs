using System.Security.Cryptography;
using System.Text;
using GPTMailServer.Options;
using Microsoft.Extensions.Options;

namespace GPTMailServer.Services.Mail
{
    public enum MailFolder
    {
        Inbox,
        Sent,
        Draft
    }

    public sealed record StoredFile(string FileName, string FullPath, long Size, string Sha256);

    /// <summary>
    /// Keeps attachments and raw messages on disk under the folders in the FileLocation settings.
    /// Every path is built from a sanitized file name and checked to stay inside its folder,
    /// so a crafted attachment name can never write or read outside the mail store.
    /// </summary>
    public class AttachmentStore
    {
        private readonly StorageOptions _options;
        private readonly string _defaultRoot;

        public AttachmentStore(IOptions<StorageOptions> options, IWebHostEnvironment environment)
        {
            _options = options.Value;
            _defaultRoot = Path.Combine(environment.ContentRootPath, "App_Data", "Mail");
        }

        public string GetRoot(MailFolder folder)
        {
            var configured = folder switch
            {
                MailFolder.Inbox => _options.Inbox,
                MailFolder.Sent => _options.Sent,
                _ => _options.Draft
            };

            var root = string.IsNullOrWhiteSpace(configured)
                ? Path.Combine(_defaultRoot, folder.ToString())
                : configured;

            return Path.GetFullPath(root);
        }

        /// <summary>Creates a new, empty directory for one message's files and returns its full path.</summary>
        public string CreateMessageDirectory(MailFolder folder, long userId)
        {
            var dir = Path.Combine(GetRoot(folder), userId.ToString(System.Globalization.CultureInfo.InvariantCulture), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        public async Task<StoredFile> SaveAsync(string messageDirectory, string? fileName, Stream content, CancellationToken cancellationToken = default)
        {
            var safeName = FileNameSanitizer.Sanitize(fileName);
            var path = UniquePath(messageDirectory, safeName);
            EnsureInside(messageDirectory, path);

            using var sha = SHA256.Create();
            long size;
            await using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            await using (var hashing = new CryptoStream(file, sha, CryptoStreamMode.Write))
            {
                await content.CopyToAsync(hashing, cancellationToken);
                await hashing.FlushFinalBlockAsync(cancellationToken);
                size = file.Length;
            }

            var hash = Convert.ToHexString(sha.Hash!).ToLowerInvariant();
            return new StoredFile(Path.GetFileName(path), path, size, hash);
        }

        public async Task<StoredFile> SaveBytesAsync(string messageDirectory, string? fileName, byte[] content, CancellationToken cancellationToken = default)
        {
            await using var ms = new MemoryStream(content, writable: false);
            return await SaveAsync(messageDirectory, fileName, ms, cancellationToken);
        }

        /// <summary>Opens a stored file for reading, or returns null when it is missing or outside the mail store.</summary>
        public Stream? OpenRead(MailFolder folder, string? storedPath)
        {
            if (string.IsNullOrWhiteSpace(storedPath))
            {
                return null;
            }

            var full = Path.GetFullPath(storedPath);
            if (!IsInside(GetRoot(folder), full) || !File.Exists(full))
            {
                return null;
            }

            return new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        }

        public void TryDeleteDirectory(MailFolder folder, string? directory)
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                return;
            }

            try
            {
                var full = Path.GetFullPath(directory);
                if (IsInside(GetRoot(folder), full) && Directory.Exists(full))
                {
                    Directory.Delete(full, recursive: true);
                }
            }
            catch (IOException)
            {
                // Best effort clean-up of an unused directory.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private static string UniquePath(string directory, string fileName)
        {
            var path = Path.Combine(directory, fileName);
            if (!File.Exists(path))
            {
                return path;
            }

            var stem = Path.GetFileNameWithoutExtension(fileName);
            var ext = Path.GetExtension(fileName);
            for (var i = 1; i < 1000; i++)
            {
                path = Path.Combine(directory, $"{stem} ({i}){ext}");
                if (!File.Exists(path))
                {
                    return path;
                }
            }

            return Path.Combine(directory, $"{stem}_{Guid.NewGuid():N}{ext}");
        }

        private static void EnsureInside(string directory, string path)
        {
            if (!IsInside(directory, path))
            {
                throw new InvalidOperationException("Refused to write outside the mail store.");
            }
        }

        internal static bool IsInside(string root, string path)
        {
            var normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var normalizedPath = Path.GetFullPath(path);
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            return normalizedPath.StartsWith(normalizedRoot, comparison);
        }
    }

    public static class FileNameSanitizer
    {
        private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        private const int MaxLength = 150;

        /// <summary>Leaves room under the 255-byte limit for the " (n)" or "_guid" suffix added to duplicate names.</summary>
        private const int MaxBytes = 200;

        /// <summary>Turns any attachment name into a plain file name that is safe on Windows and Linux.</summary>
        public static string Sanitize(string? fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
            {
                return "attachment";
            }

            // Drop any directory part, whichever separator the sender used.
            var name = fileName.Replace('\\', '/');
            var slash = name.LastIndexOf('/');
            if (slash >= 0)
            {
                name = name[(slash + 1)..];
            }

            var invalid = new HashSet<char>(Path.GetInvalidFileNameChars()) { '<', '>', ':', '"', '|', '?', '*', '/', '\\' };
            var sb = new StringBuilder(name.Length);
            foreach (var c in name)
            {
                sb.Append(char.IsControl(c) || invalid.Contains(c) ? '_' : c);
            }

            name = sb.ToString().Trim().Trim('.', ' ');
            if (string.IsNullOrEmpty(name) || name.All(c => c == '_'))
            {
                return "attachment";
            }

            var stem = Path.GetFileNameWithoutExtension(name);
            var ext = Path.GetExtension(name);
            if (ReservedNames.Contains(stem))
            {
                stem = "_" + stem;
            }

            if (ext.Length > 20)
            {
                ext = ext[..20];
            }

            // File systems limit a name to 255 bytes, and a Devanagari letter takes three, so trim by bytes as well as
            // characters. Whole text elements are kept so a letter and its vowel sign are never split.
            var maxStemBytes = MaxBytes - Encoding.UTF8.GetByteCount(ext);
            var elements = System.Globalization.StringInfo.GetTextElementEnumerator(stem);
            var kept = new StringBuilder();
            var bytes = 0;
            while (elements.MoveNext())
            {
                var element = elements.GetTextElement();
                var size = Encoding.UTF8.GetByteCount(element);
                if (kept.Length + element.Length > MaxLength - ext.Length || bytes + size > maxStemBytes)
                {
                    break;
                }

                kept.Append(element);
                bytes += size;
            }

            stem = kept.ToString().TrimEnd('.', ' ');
            return string.IsNullOrEmpty(stem) ? "attachment" + ext : stem + ext;
        }
    }
}
