using Microsoft.EntityFrameworkCore;
using static GPTMailServer.Models.MailDbModel;

namespace GPTMailServer.Data.Repositories
{
    /// <summary>The database-backed queue of messages waiting to be delivered to other mail servers.</summary>
    public class OutboundQueueRepository
    {
        private readonly MailDbContext _db;

        public OutboundQueueRepository(MailDbContext db)
        {
            _db = db;
        }

        public void Add(OutboundMessage message)
        {
            _db.OutboundMessages.Add(message);
        }

        /// <summary>
        /// Locks up to batchSize due recipients for this worker. Rows locked by another worker are skipped,
        /// so several app instances can share one queue safely.
        /// </summary>
        public async Task<List<OutboundRecipient>> ClaimDueAsync(int batchSize, TimeSpan lockFor, CancellationToken ct = default)
        {
            var now = DateTime.UtcNow;
            var lockedUntil = now.Add(lockFor);

            var ids = await _db.Database.SqlQuery<long>($@"
                UPDATE outboundrecipient
                   SET lockeduntil = {lockedUntil}
                 WHERE outboundrecipientid IN (
                       SELECT outboundrecipientid
                         FROM outboundrecipient
                        WHERE status = 'pending'
                          AND nextattemptat <= {now}
                          AND (lockeduntil IS NULL OR lockeduntil < {now})
                        ORDER BY nextattemptat
                        LIMIT {batchSize}
                        FOR UPDATE SKIP LOCKED)
             RETURNING outboundrecipientid AS ""Value""").ToListAsync(ct);

            if (ids.Count == 0)
            {
                return new List<OutboundRecipient>();
            }

            return await _db.OutboundRecipients
                .Include(r => r.Message)
                .Where(r => ids.Contains(r.outboundrecipientid))
                .ToListAsync(ct);
        }

        public async Task MarkSentAsync(OutboundRecipient recipient, CancellationToken ct = default)
        {
            recipient.status = OutboundStatus.Sent;
            recipient.attempts++;
            recipient.lastattemptat = DateTime.UtcNow;
            recipient.lasterror = null;
            recipient.lockeduntil = null;
            await UpdateSentBoxStatusAsync(recipient, "delivered", ct);
            await _db.SaveChangesAsync(ct);
        }

        public async Task MarkRetryAsync(OutboundRecipient recipient, string error, DateTime nextAttemptUtc, CancellationToken ct = default)
        {
            recipient.attempts++;
            recipient.lastattemptat = DateTime.UtcNow;
            recipient.lasterror = Truncate(error);
            recipient.nextattemptat = nextAttemptUtc;
            recipient.lockeduntil = null;
            await UpdateSentBoxStatusAsync(recipient, "retrying", ct);
            await _db.SaveChangesAsync(ct);
        }

        public async Task MarkFailedAsync(OutboundRecipient recipient, string error, CancellationToken ct = default)
        {
            recipient.status = OutboundStatus.Failed;
            recipient.attempts++;
            recipient.lastattemptat = DateTime.UtcNow;
            recipient.lasterror = Truncate(error);
            recipient.lockeduntil = null;
            await UpdateSentBoxStatusAsync(recipient, "failed", ct);
            await _db.SaveChangesAsync(ct);
        }

        /// <summary>Keeps the Sent copy's per-recipient and overall status in step with the queue.</summary>
        private async Task UpdateSentBoxStatusAsync(OutboundRecipient recipient, string status, CancellationToken ct)
        {
            var sentBoxId = recipient.Message?.sentboxid;
            if (sentBoxId == null)
            {
                return;
            }

            var address = recipient.address.ToLower();
            await _db.SentBoxRecipients
                .Where(r => r.sentboxid == sentBoxId && r.email.ToLower() == address)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.deliverystatus, status), ct);

            var statuses = await _db.SentBoxRecipients
                .Where(r => r.sentboxid == sentBoxId)
                .Select(r => r.deliverystatus)
                .ToListAsync(ct);

            string overall;
            if (statuses.Any(s => s == "failed"))
            {
                overall = statuses.All(s => s == "failed") ? "failed" : "partially failed";
            }
            else if (statuses.Any(s => s is "queued" or "retrying"))
            {
                overall = "sending";
            }
            else
            {
                overall = "sent";
            }

            await _db.SentBoxs.Where(s => s.sentboxid == sentBoxId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.deliverystatus, overall), ct);
        }

        private static string Truncate(string value)
        {
            return value.Length <= 2000 ? value : value[..2000];
        }
    }
}
