using GPTMailServer.Models.ViewModel;
using Microsoft.EntityFrameworkCore;
using static GPTMailServer.Models.MailDbModel;

namespace GPTMailServer.Data.Repositories
{
    /// <summary>
    /// Reads and changes a user's mail. Every method takes the signed-in user's id and filters on it,
    /// so one user can never read or change another user's messages by guessing an id.
    /// </summary>
    public class MailboxRepository
    {
        public const string SpamLabel = "spam";
        private const int SnippetLength = 160;

        private readonly MailDbContext _db;

        public MailboxRepository(MailDbContext db)
        {
            _db = db;
        }

        // ---------- lists ----------

        public async Task<(List<MailListItem> Items, int Total)> ListInboxAsync(
            long userId, MailboxFolder folder, string? search, int page, int pageSize, CancellationToken ct = default)
        {
            var query = InboxFolderQuery(userId, folder);
            query = ApplyInboxSearch(query, search);

            var total = await query.CountAsync(ct);
            var items = await query
                .OrderByDescending(i => i.receivedat).ThenByDescending(i => i.inboxid)
                .Skip((page - 1) * pageSize).Take(pageSize)
                .Select(i => new MailListItem
                {
                    Kind = MailKind.Inbox,
                    Id = i.inboxid,
                    Correspondent = i.sendername ?? i.senderemail,
                    CorrespondentEmail = i.senderemail,
                    Subject = i.subject ?? string.Empty,
                    Snippet = i.body == null ? string.Empty : i.body.Substring(0, SnippetLength),
                    Date = i.receivedat,
                    IsRead = i.isread,
                    IsStarred = i.isstarred,
                    HasAttachments = i.hasattachments
                })
                .ToListAsync(ct);

            return (items, total);
        }

        public async Task<(List<MailListItem> Items, int Total)> ListSentAsync(
            long userId, bool starredOnly, string? search, int page, int pageSize, CancellationToken ct = default)
        {
            var query = _db.SentBoxs.AsNoTracking().Where(s => s.mailuserid == userId && !s.isdelete);
            if (starredOnly)
            {
                query = query.Where(s => s.isstarred);
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var pattern = LikePattern(search);
                query = query.Where(s => EF.Functions.ILike(s.subject ?? string.Empty, pattern, "\\")
                    || EF.Functions.ILike(s.body ?? string.Empty, pattern, "\\")
                    || s.Recipients.Any(r => EF.Functions.ILike(r.email, pattern, "\\") || EF.Functions.ILike(r.name ?? string.Empty, pattern, "\\")));
            }

            var total = await query.CountAsync(ct);
            var rows = await query
                .OrderByDescending(s => s.sentat).ThenByDescending(s => s.sentboxid)
                .Skip((page - 1) * pageSize).Take(pageSize)
                .Select(s => new
                {
                    s.sentboxid,
                    s.subject,
                    Snippet = s.body == null ? string.Empty : s.body.Substring(0, SnippetLength),
                    s.sentat,
                    s.isstarred,
                    s.hasattachments,
                    s.deliverystatus,
                    Recipients = s.Recipients.Where(r => r.type != "bcc").OrderBy(r => r.sentboxrecipientsid).Select(r => new { r.email, r.name }).Take(3).ToList()
                })
                .ToListAsync(ct);

            var items = rows.Select(s => new MailListItem
            {
                Kind = MailKind.Sent,
                Id = s.sentboxid,
                Correspondent = s.Recipients.Count == 0
                    ? "(no recipients)"
                    : "To: " + string.Join(", ", s.Recipients.Select(r => string.IsNullOrWhiteSpace(r.name) ? r.email : r.name)),
                Subject = s.subject ?? string.Empty,
                Snippet = s.Snippet,
                Date = s.sentat,
                IsStarred = s.isstarred,
                HasAttachments = s.hasattachments,
                Status = s.deliverystatus
            }).ToList();

            return (items, total);
        }

        /// <summary>Starred mail from the inbox and from sent mail, newest first.</summary>
        public async Task<(List<MailListItem> Items, int Total)> ListStarredAsync(
            long userId, string? search, int page, int pageSize, CancellationToken ct = default)
        {
            var take = page * pageSize;
            var inbox = await ListInboxAsync(userId, MailboxFolder.Starred, search, 1, take, ct);
            var sent = await ListSentAsync(userId, starredOnly: true, search, 1, take, ct);
            var merged = inbox.Items.Concat(sent.Items)
                .OrderByDescending(i => i.Date)
                .Skip((page - 1) * pageSize).Take(pageSize)
                .ToList();
            return (merged, inbox.Total + sent.Total);
        }

        public async Task<(List<MailListItem> Items, int Total)> ListDraftsAsync(
            long userId, string? search, int page, int pageSize, CancellationToken ct = default)
        {
            var query = _db.DraftsBoxs.AsNoTracking().Where(d => d.MailUserId == userId);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var pattern = LikePattern(search);
                query = query.Where(d => EF.Functions.ILike(d.Subject ?? string.Empty, pattern, "\\")
                    || EF.Functions.ILike(d.Body ?? string.Empty, pattern, "\\"));
            }

            var total = await query.CountAsync(ct);
            var rows = await query
                .OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.DraftsBoxId)
                .Skip((page - 1) * pageSize).Take(pageSize)
                .Select(d => new
                {
                    d.DraftsBoxId,
                    d.Subject,
                    d.Body,
                    d.CreatedAt,
                    d.HasAttachments,
                    Recipients = d.Recipients.Where(r => r.Type == "to").Select(r => r.Email).Take(3).ToList()
                })
                .ToListAsync(ct);

            var items = rows.Select(d => new MailListItem
            {
                Kind = MailKind.Draft,
                Id = d.DraftsBoxId,
                Correspondent = d.Recipients.Count == 0 ? "Draft" : string.Join(", ", d.Recipients),
                Subject = d.Subject ?? string.Empty,
                Snippet = Text.HtmlText.ToSnippet(d.Body, SnippetLength),
                Date = d.CreatedAt,
                HasAttachments = d.HasAttachments,
                Status = "draft"
            }).ToList();

            return (items, total);
        }

        public async Task<FolderCounts> GetCountsAsync(long userId, CancellationToken ct = default)
        {
            var inboxUnread = await InboxFolderQuery(userId, MailboxFolder.Inbox).CountAsync(i => !i.isread, ct);
            var spamUnread = await InboxFolderQuery(userId, MailboxFolder.Spam).CountAsync(i => !i.isread, ct);
            var drafts = await _db.DraftsBoxs.CountAsync(d => d.MailUserId == userId, ct);
            return new FolderCounts { InboxUnread = inboxUnread, SpamUnread = spamUnread, Drafts = drafts };
        }

        // ---------- single messages ----------

        public Task<Inbox?> GetInboxAsync(long userId, long inboxId, CancellationToken ct = default)
        {
            return _db.Inboxes.Include(i => i.attachments)
                .FirstOrDefaultAsync(i => i.inboxid == inboxId && i.mailuserid == userId && i.isdeleted != true, ct);
        }

        public Task<long> FindInboxIdByMessageIdAsync(long userId, string messageId, CancellationToken ct = default)
        {
            return _db.Inboxes.Where(i => i.mailuserid == userId && i.messageid == messageId && i.isdeleted != true)
                .Select(i => i.inboxid).FirstOrDefaultAsync(ct);
        }

        public Task<SentBox?> GetSentAsync(long userId, long sentBoxId, CancellationToken ct = default)
        {
            return _db.SentBoxs.Include(s => s.Recipients).Include(s => s.Attachments)
                .FirstOrDefaultAsync(s => s.sentboxid == sentBoxId && s.mailuserid == userId && !s.isdelete, ct);
        }

        public Task<long> FindSentIdByMessageIdAsync(long userId, string messageId, CancellationToken ct = default)
        {
            return _db.SentBoxs.Where(s => s.mailuserid == userId && s.messageid == messageId && !s.isdelete)
                .Select(s => s.sentboxid).FirstOrDefaultAsync(ct);
        }

        public Task<DraftsBox?> GetDraftAsync(long userId, long draftId, CancellationToken ct = default)
        {
            return _db.DraftsBoxs.Include(d => d.Recipients).Include(d => d.Attachments)
                .FirstOrDefaultAsync(d => d.DraftsBoxId == draftId && d.MailUserId == userId, ct);
        }

        public Task<InboxAttachment?> GetInboxAttachmentAsync(long userId, long attachmentId, CancellationToken ct = default)
        {
            return (from a in _db.InboxAttachments
                    join i in _db.Inboxes on a.inboxid equals i.inboxid
                    where a.inboxattachmentsid == attachmentId && i.mailuserid == userId && i.isdeleted != true
                    select a).FirstOrDefaultAsync(ct);
        }

        public Task<SentBoxAttachment?> GetSentAttachmentAsync(long userId, long attachmentId, CancellationToken ct = default)
        {
            return (from a in _db.SentBoxAttachments
                    join s in _db.SentBoxs on a.sentboxid equals s.sentboxid
                    where a.sentboxattachmentsid == attachmentId && s.mailuserid == userId && !s.isdelete
                    select a).FirstOrDefaultAsync(ct);
        }

        public Task<DraftBoxAttachment?> GetDraftAttachmentAsync(long userId, long attachmentId, CancellationToken ct = default)
        {
            return (from a in _db.DraftBoxAttachments
                    join d in _db.DraftsBoxs on a.DraftsBoxId equals d.DraftsBoxId
                    where a.DraftBoxAttachmentsId == attachmentId && d.MailUserId == userId
                    select a).FirstOrDefaultAsync(ct);
        }

        public async Task IncrementInboxDownloadAsync(long attachmentId, CancellationToken ct = default)
        {
            await _db.InboxAttachments.Where(a => a.inboxattachmentsid == attachmentId)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.downloadcount, a => a.downloadcount + 1), ct);
        }

        public async Task IncrementSentDownloadAsync(long attachmentId, CancellationToken ct = default)
        {
            await _db.SentBoxAttachments.Where(a => a.sentboxattachmentsid == attachmentId)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.downloadcount, a => a.downloadcount + 1), ct);
        }

        // ---------- changes (all scoped to the user) ----------

        public Task<int> SetInboxReadAsync(long userId, IReadOnlyCollection<long> ids, bool read, CancellationToken ct = default)
        {
            return OwnedInbox(userId, ids).ExecuteUpdateAsync(s => s.SetProperty(i => i.isread, read), ct);
        }

        public Task<int> SetInboxStarAsync(long userId, IReadOnlyCollection<long> ids, bool starred, CancellationToken ct = default)
        {
            return OwnedInbox(userId, ids).ExecuteUpdateAsync(s => s.SetProperty(i => i.isstarred, starred), ct);
        }

        public Task<int> SetSentStarAsync(long userId, IReadOnlyCollection<long> ids, bool starred, CancellationToken ct = default)
        {
            return _db.SentBoxs.Where(s => s.mailuserid == userId && ids.Contains(s.sentboxid) && !s.isdelete)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.isstarred, starred), ct);
        }

        public Task<int> SetInboxTrashAsync(long userId, IReadOnlyCollection<long> ids, bool trash, CancellationToken ct = default)
        {
            return OwnedInbox(userId, ids).ExecuteUpdateAsync(s => s.SetProperty(i => i.istrash, trash), ct);
        }

        /// <summary>Removes messages from Trash for good (they stay in the table, flagged deleted, for the audit trail).</summary>
        public Task<int> DeleteInboxForeverAsync(long userId, IReadOnlyCollection<long> ids, CancellationToken ct = default)
        {
            return OwnedInbox(userId, ids).Where(i => i.istrash == true)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.isdeleted, true), ct);
        }

        public Task<int> EmptyTrashAsync(long userId, CancellationToken ct = default)
        {
            return _db.Inboxes.Where(i => i.mailuserid == userId && i.istrash == true && i.isdeleted != true)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.isdeleted, true), ct);
        }

        public Task<int> DeleteSentAsync(long userId, IReadOnlyCollection<long> ids, CancellationToken ct = default)
        {
            return _db.SentBoxs.Where(s => s.mailuserid == userId && ids.Contains(s.sentboxid))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.isdelete, true), ct);
        }

        public async Task<int> SetSpamAsync(long userId, IReadOnlyCollection<long> ids, bool spam, CancellationToken ct = default)
        {
            var messages = await OwnedInbox(userId, ids).ToListAsync(ct);
            foreach (var message in messages)
            {
                var labels = message.labels ?? new List<string>();
                labels.RemoveAll(l => string.Equals(l, SpamLabel, StringComparison.OrdinalIgnoreCase));
                if (spam)
                {
                    labels.Add(SpamLabel);
                }

                message.labels = labels;
            }

            await _db.SaveChangesAsync(ct);
            return messages.Count;
        }

        public async Task<DraftsBox> SaveDraftAsync(DraftsBox draft, CancellationToken ct = default)
        {
            if (draft.DraftsBoxId == 0)
            {
                _db.DraftsBoxs.Add(draft);
            }

            await _db.SaveChangesAsync(ct);
            return draft;
        }

        public async Task<bool> DeleteDraftAsync(long userId, long draftId, CancellationToken ct = default)
        {
            var deleted = await _db.DraftsBoxs.Where(d => d.DraftsBoxId == draftId && d.MailUserId == userId)
                .ExecuteDeleteAsync(ct);
            return deleted > 0;
        }

        public void RemoveDraftRecipients(DraftsBox draft)
        {
            _db.DraftsBoxRecipients.RemoveRange(draft.Recipients);
            draft.Recipients.Clear();
        }

        public void RemoveDraftAttachment(DraftBoxAttachment attachment)
        {
            _db.DraftBoxAttachments.Remove(attachment);
        }

        // ---------- helpers ----------

        private IQueryable<Inbox> OwnedInbox(long userId, IReadOnlyCollection<long> ids)
        {
            return _db.Inboxes.Where(i => i.mailuserid == userId && ids.Contains(i.inboxid) && i.isdeleted != true);
        }

        private IQueryable<Inbox> InboxFolderQuery(long userId, MailboxFolder folder)
        {
            var query = _db.Inboxes.AsNoTracking().Where(i => i.mailuserid == userId && i.isdeleted != true);
            return folder switch
            {
                MailboxFolder.Trash => query.Where(i => i.istrash == true),
                MailboxFolder.Spam => query.Where(i => i.istrash != true && i.labels != null && i.labels.Contains(SpamLabel)),
                MailboxFolder.Starred => query.Where(i => i.istrash != true && i.isstarred),
                _ => query.Where(i => i.istrash != true && (i.labels == null || !i.labels.Contains(SpamLabel)))
            };
        }

        private static IQueryable<Inbox> ApplyInboxSearch(IQueryable<Inbox> query, string? search)
        {
            if (string.IsNullOrWhiteSpace(search))
            {
                return query;
            }

            var pattern = LikePattern(search);
            return query.Where(i => EF.Functions.ILike(i.subject ?? string.Empty, pattern, "\\")
                || EF.Functions.ILike(i.senderemail, pattern, "\\")
                || EF.Functions.ILike(i.sendername ?? string.Empty, pattern, "\\")
                || EF.Functions.ILike(i.body ?? string.Empty, pattern, "\\"));
        }

        /// <summary>Builds a "contains" pattern with LIKE wildcards in the user's text escaped.</summary>
        internal static string LikePattern(string search)
        {
            var trimmed = search.Trim();
            if (trimmed.Length > 200)
            {
                trimmed = trimmed[..200];
            }

            var escaped = trimmed.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
            return "%" + escaped + "%";
        }
    }
}
