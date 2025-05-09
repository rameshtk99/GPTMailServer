namespace GPTMailServer.Views.Shared.Utilities
{
    public static class FileHelper
    {
        public static string FormatFileSize(long bytes)
        {
            string[] sizes = { "B", "KB", "MB", "GB" };
            int order = 0;
            while (bytes >= 1024 && order < sizes.Length - 1)
            {
                order++;
                bytes = bytes / 1024;
            }
            return $"{bytes:0.##} {sizes[order]}";
        }

        public static string GetFileIcon(string fileName)
        {
            var extension = Path.GetExtension(fileName)?.ToLower();
            return extension switch
            {
                ".pdf" => "bi-file-earmark-pdf",
                ".doc" or ".docx" => "bi-file-earmark-word",
                ".xls" or ".xlsx" => "bi-file-earmark-excel",
                ".ppt" or ".pptx" => "bi-file-earmark-ppt",
                ".jpg" or ".jpeg" or ".png" or ".gif" => "bi-file-earmark-image",
                ".zip" or ".rar" or ".7z" => "bi-file-earmark-zip",
                _ => "bi-file-earmark-text"
            };
        }
    }

}
