using System.Linq.Expressions;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using static GPTMailServer.Models.MailDbModel;

namespace GPTMailServer.Data
{
    /// <summary>
    /// The mail database. The schema is defined here and created and updated by the EF Core migrations
    /// in Data/Migrations, which run at startup (see DatabaseMigrationExtensions).
    /// Tables, columns, keys and indexes are lower case so they can be queried without quotes.
    /// </summary>
    public class MailDbContext : DbContext
    {
        public const string MigrationsHistoryTable = "__MailMigrationsHistory";

        /// <summary>RFC 5321 limit for a whole address.</summary>
        private const int AddressLength = 320;

        /// <summary>RFC 5322 limit for a Message-ID and similar header values.</summary>
        private const int MessageIdLength = 998;

        public MailDbContext(DbContextOptions<MailDbContext> options)
            : base(options)
        {
        }

        public DbSet<MailUser> MailUsers => Set<MailUser>();
        public DbSet<DomainList> DomainLists => Set<DomainList>();
        public DbSet<Client> Clients => Set<Client>();
        public DbSet<ClientApiKey> ClientApiKeys => Set<ClientApiKey>();
        public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

        public DbSet<Inbox> Inboxes => Set<Inbox>();
        public DbSet<InboxAttachment> InboxAttachments => Set<InboxAttachment>();

        public DbSet<SentBox> SentBoxs => Set<SentBox>();
        public DbSet<SentBoxRecipient> SentBoxRecipients => Set<SentBoxRecipient>();
        public DbSet<SentBoxAttachment> SentBoxAttachments => Set<SentBoxAttachment>();

        public DbSet<DraftsBox> DraftsBoxs => Set<DraftsBox>();
        public DbSet<DraftsBoxRecipient> DraftsBoxRecipients => Set<DraftsBoxRecipient>();
        public DbSet<DraftBoxAttachment> DraftBoxAttachments => Set<DraftBoxAttachment>();

        public DbSet<OutboundMessage> OutboundMessages => Set<OutboundMessage>();
        public DbSet<OutboundRecipient> OutboundRecipients => Set<OutboundRecipient>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<DomainList>(e =>
            {
                e.ToTable("domainlist", t =>
                {
                    t.HasCheckConstraint("ck_domainlist_lowercase", "domainname = lower(domainname)");
                    t.HasCheckConstraint("ck_domainlist_maxusers", "maxusers IS NULL OR maxusers > 0");
                });
                e.HasKey(d => d.DomainListId);
                e.Property(d => d.DomainName).HasMaxLength(253);
                e.HasIndex(d => d.DomainName).IsUnique();
                e.Property(d => d.CreatedAt).HasDefaultValueSql("now()");
                e.Property(d => d.UpdatedAt).HasDefaultValueSql("now()");
                e.Property(d => d.DkimSelector).HasMaxLength(63).HasDefaultValue("default");
                e.Property(d => d.DkimPublicKey).HasMaxLength(1000);
                e.Property(d => d.PostmasterAddress).HasMaxLength(AddressLength);
                e.Property(d => d.Notes).HasMaxLength(2000);
                e.HasIndex(d => d.ClientId);
                e.HasOne(d => d.Client).WithMany(c => c.Domains).HasForeignKey(d => d.ClientId).OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<Client>(e =>
            {
                e.ToTable("client");
                e.HasKey(c => c.ClientId);
                e.Property(c => c.Name).HasMaxLength(200);
                e.HasIndex(c => c.Name).IsUnique();
                e.Property(c => c.ContactPerson).HasMaxLength(200);
                e.Property(c => c.Phone).HasMaxLength(30);
                e.Property(c => c.Email).HasMaxLength(AddressLength);
                e.Property(c => c.Address).HasMaxLength(500);
                e.Property(c => c.Notes).HasMaxLength(2000);
                e.Property(c => c.CreatedAt).HasDefaultValueSql("now()");
                e.Property(c => c.UpdatedAt).HasDefaultValueSql("now()");
            });

            modelBuilder.Entity<ClientApiKey>(e =>
            {
                e.ToTable("clientapikey");
                e.HasKey(k => k.ClientApiKeyId);
                e.Property(k => k.Name).HasMaxLength(100);
                e.Property(k => k.KeyPrefix).HasMaxLength(16);
                e.Property(k => k.KeyHash).HasMaxLength(64).IsFixedLength();
                e.HasIndex(k => k.KeyHash).IsUnique();
                e.HasIndex(k => k.ClientId);
                e.Property(k => k.CreatedAt).HasDefaultValueSql("now()");
                e.HasOne(k => k.Client).WithMany().HasForeignKey(k => k.ClientId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<AuditLog>(e =>
            {
                e.ToTable("auditlog");
                e.HasKey(a => a.AuditLogId);
                e.Property(a => a.ActorEmail).HasMaxLength(AddressLength);
                e.Property(a => a.Action).HasMaxLength(50);
                e.Property(a => a.Entity).HasMaxLength(50);
                e.Property(a => a.EntityKey).HasMaxLength(AddressLength);
                e.Property(a => a.Details).HasMaxLength(2000);
                e.Property(a => a.IpAddress).HasMaxLength(64);
                e.Property(a => a.CreatedAt).HasDefaultValueSql("now()");
                e.HasIndex(a => a.CreatedAt).IsDescending();
            });

            modelBuilder.Entity<MailUser>(e =>
            {
                e.ToTable("mailuser", t =>
                {
                    t.HasCheckConstraint("ck_mailuser_email_lowercase", "emailaddress = lower(emailaddress)");
                    t.HasCheckConstraint("ck_mailuser_gender", "gender IN ('M', 'F', 'O')");
                });
                e.HasKey(u => u.mailuserid);
                e.Property(u => u.fullname).HasMaxLength(100);
                e.Property(u => u.gender).HasColumnType("character(1)");
                e.Property(u => u.mobileno).HasMaxLength(20);
                e.Property(u => u.recoveryemail).HasMaxLength(AddressLength);
                e.Property(u => u.emailaddress).HasMaxLength(AddressLength);
                e.Property(u => u.passwordhash).HasMaxLength(500);
                e.Property(u => u.salt).HasMaxLength(100);
                e.Property(u => u.createdat).HasDefaultValueSql("now()");
                e.HasIndex(u => u.emailaddress).IsUnique();
                e.HasIndex(u => u.domainlistid);
                e.HasOne(u => u.Domain).WithMany().HasForeignKey(u => u.domainlistid).OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<Inbox>(e =>
            {
                e.ToTable("inbox");
                e.HasKey(i => i.inboxid);
                MessageIdFields(e, i => i.messageid, i => i.inreplyto, i => i.threadid);
                e.Property(i => i.headers).HasColumnType("jsonb").HasConversion(HeaderConverter, HeaderComparer);
                e.Property(i => i.senderemail).HasMaxLength(AddressLength);
                e.Property(i => i.sendername).HasMaxLength(255);
                e.Property(i => i.subject).HasMaxLength(500);
                e.Property(i => i.rawpath).HasMaxLength(1024);
                e.HasOne<MailUser>().WithMany().HasForeignKey(i => i.mailuserid).OnDelete(DeleteBehavior.Cascade);
                e.HasMany(i => i.attachments).WithOne().HasForeignKey(a => a.inboxid).OnDelete(DeleteBehavior.Cascade);

                // The same message can reach several local users, so a Message-ID is unique per mailbox only.
                e.HasIndex(i => new { i.mailuserid, i.messageid }).IsUnique();
                e.HasIndex(i => new { i.mailuserid, i.istrash, i.isdeleted, i.isspam, i.receivedat })
                    .IsDescending(false, false, false, false, true)
                    .HasDatabaseName("ix_inbox_folder");
                e.HasIndex(i => new { i.mailuserid, i.threadid });
            });

            modelBuilder.Entity<InboxAttachment>(e =>
            {
                e.ToTable("inboxattachments");
                e.HasKey(a => a.inboxattachmentsid);
                AttachmentFields(e, a => a.filename, a => a.filepath, a => a.contenttype, a => a.hashsha256, a => a.contentid, a => a.createdat);
                e.HasIndex(a => a.inboxid);
            });

            modelBuilder.Entity<SentBox>(e =>
            {
                e.ToTable("sentbox");
                e.HasKey(s => s.sentboxid);
                MessageIdFields(e, s => s.messageid, s => s.inreplyto, s => s.threadid);
                e.Property(s => s.headers).HasColumnType("jsonb").HasConversion(HeaderConverter, HeaderComparer);
                e.Property(s => s.subject).HasMaxLength(500);
                e.Property(s => s.deliverystatus).HasMaxLength(20);
                e.Property(s => s.sentat).HasDefaultValueSql("now()");
                e.HasOne<MailUser>().WithMany().HasForeignKey(s => s.mailuserid).OnDelete(DeleteBehavior.Cascade);
                e.HasMany(s => s.Recipients).WithOne().HasForeignKey(r => r.sentboxid).OnDelete(DeleteBehavior.Cascade);
                e.HasMany(s => s.Attachments).WithOne().HasForeignKey(a => a.sentboxid).OnDelete(DeleteBehavior.Cascade);
                e.HasIndex(s => new { s.mailuserid, s.messageid }).IsUnique();
                e.HasIndex(s => new { s.mailuserid, s.isdelete, s.sentat })
                    .IsDescending(false, false, true)
                    .HasDatabaseName("ix_sentbox_folder");
            });

            modelBuilder.Entity<SentBoxRecipient>(e =>
            {
                e.ToTable("sentboxrecipients", t => t.HasCheckConstraint("ck_sentboxrecipients_type", "type IN ('to', 'cc', 'bcc')"));
                e.HasKey(r => r.sentboxrecipientsid);
                e.Property(r => r.email).HasMaxLength(AddressLength);
                e.Property(r => r.name).HasMaxLength(255);
                e.Property(r => r.type).HasMaxLength(3);
                e.Property(r => r.deliverystatus).HasMaxLength(20);
                e.HasIndex(r => r.sentboxid);
                e.HasIndex(r => r.email);
            });

            modelBuilder.Entity<SentBoxAttachment>(e =>
            {
                e.ToTable("sentboxattachments");
                e.HasKey(a => a.sentboxattachmentsid);
                AttachmentFields(e, a => a.filename, a => a.filepath, a => a.contenttype, a => a.hashsha256, a => a.contentid, a => a.createdat);
                e.HasIndex(a => a.sentboxid);
            });

            modelBuilder.Entity<DraftsBox>(e =>
            {
                e.ToTable("draftsbox");
                e.HasKey(d => d.DraftsBoxId);
                MessageIdFields(e, d => d.MessageId, d => d.InReplyTo, d => d.ThreadId);
                e.Property(d => d.Headers).HasColumnType("jsonb").HasConversion(HeaderConverter, HeaderComparer);
                e.Property(d => d.Subject).HasMaxLength(500);
                e.Property(d => d.Status).HasMaxLength(20);
                e.Property(d => d.CreatedAt).HasDefaultValueSql("now()");
                e.HasOne<MailUser>().WithMany().HasForeignKey(d => d.MailUserId).OnDelete(DeleteBehavior.Cascade);
                e.HasMany(d => d.Recipients).WithOne().HasForeignKey(r => r.DraftsBoxId).OnDelete(DeleteBehavior.Cascade);
                e.HasMany(d => d.Attachments).WithOne().HasForeignKey(a => a.DraftsBoxId).OnDelete(DeleteBehavior.Cascade);
                e.HasIndex(d => new { d.MailUserId, d.CreatedAt }).IsDescending(false, true).HasDatabaseName("ix_draftsbox_folder");
            });

            modelBuilder.Entity<DraftsBoxRecipient>(e =>
            {
                e.ToTable("draftsboxrecipients", t => t.HasCheckConstraint("ck_draftsboxrecipients_type", "type IN ('to', 'cc', 'bcc')"));
                e.HasKey(r => r.DraftsBoxRecipientsId);
                e.Property(r => r.Email).HasMaxLength(AddressLength);
                e.Property(r => r.Name).HasMaxLength(255);
                e.Property(r => r.Type).HasMaxLength(3);
                e.Property(r => r.DeliveryStatus).HasMaxLength(20);
                e.HasIndex(r => r.DraftsBoxId);
            });

            modelBuilder.Entity<DraftBoxAttachment>(e =>
            {
                e.ToTable("draftboxattachments");
                e.HasKey(a => a.DraftBoxAttachmentsId);
                AttachmentFields(e, a => a.FileName, a => a.FilePath, a => a.ContentType, a => a.HashSha256, a => a.ContentId, a => a.CreatedAt);
                e.HasIndex(a => a.DraftsBoxId);
            });

            modelBuilder.Entity<OutboundMessage>(e =>
            {
                e.ToTable("outboundmessage");
                e.HasKey(m => m.outboundmessageid);
                e.Property(m => m.mailfrom).HasMaxLength(AddressLength);
                e.Property(m => m.createdat).HasDefaultValueSql("now()");
                e.HasOne<SentBox>().WithMany().HasForeignKey(m => m.sentboxid).OnDelete(DeleteBehavior.SetNull);
                e.HasMany(m => m.Recipients).WithOne(r => r.Message!).HasForeignKey(r => r.outboundmessageid).OnDelete(DeleteBehavior.Cascade);
                e.HasIndex(m => m.sentboxid);
            });

            modelBuilder.Entity<OutboundRecipient>(e =>
            {
                e.ToTable("outboundrecipient", t => t.HasCheckConstraint("ck_outboundrecipient_status", "status IN ('pending', 'sent', 'failed')"));
                e.HasKey(r => r.outboundrecipientid);
                e.Property(r => r.address).HasMaxLength(AddressLength);
                e.Property(r => r.domain).HasMaxLength(253);
                e.Property(r => r.status).HasMaxLength(20);
                e.Property(r => r.lasterror).HasMaxLength(2000);
                e.HasIndex(r => new { r.status, r.nextattemptat }).HasDatabaseName("ix_outboundrecipient_due");
                e.HasIndex(r => r.outboundmessageid);
            });

            // Every timestamp is stored as timestamptz in UTC. Values without a kind are taken as UTC.
            var utcConverter = new ValueConverter<DateTime, DateTime>(v => ToUtc(v), v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
            var nullableUtcConverter = new ValueConverter<DateTime?, DateTime?>(
                v => v.HasValue ? ToUtc(v.Value) : v,
                v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);

            foreach (var entity in modelBuilder.Model.GetEntityTypes())
            {
                foreach (var property in entity.GetProperties())
                {
                    property.SetColumnName(property.Name.ToLowerInvariant());
                    if (property.ClrType == typeof(DateTime))
                    {
                        property.SetColumnType("timestamp with time zone");
                        property.SetValueConverter(utcConverter);
                    }
                    else if (property.ClrType == typeof(DateTime?))
                    {
                        property.SetColumnType("timestamp with time zone");
                        property.SetValueConverter(nullableUtcConverter);
                    }
                }

                foreach (var key in entity.GetKeys())
                {
                    key.SetName(key.GetName()?.ToLowerInvariant());
                }

                foreach (var foreignKey in entity.GetForeignKeys())
                {
                    foreignKey.SetConstraintName(foreignKey.GetConstraintName()?.ToLowerInvariant());
                }

                foreach (var index in entity.GetIndexes())
                {
                    index.SetDatabaseName(index.GetDatabaseName()?.ToLowerInvariant());
                }
            }
        }

        public static DateTime ToUtc(DateTime value) => value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };

        private static readonly ValueConverter<Dictionary<string, string>?, string> HeaderConverter = new(
            v => JsonSerializer.Serialize(v ?? new Dictionary<string, string>(), (JsonSerializerOptions?)null),
            v => JsonSerializer.Deserialize<Dictionary<string, string>>(v, (JsonSerializerOptions?)null) ?? new Dictionary<string, string>());

        private static readonly ValueComparer<Dictionary<string, string>?> HeaderComparer = new(
            (a, b) => JsonSerializer.Serialize(a, (JsonSerializerOptions?)null) == JsonSerializer.Serialize(b, (JsonSerializerOptions?)null),
            v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null).GetHashCode(),
            v => v == null ? null : new Dictionary<string, string>(v));

        private static void MessageIdFields<T>(
            EntityTypeBuilder<T> e,
            Expression<Func<T, string?>> messageId,
            Expression<Func<T, string?>> inReplyTo,
            Expression<Func<T, string?>> threadId)
            where T : class
        {
            e.Property(messageId).HasMaxLength(MessageIdLength);
            e.Property(inReplyTo).HasMaxLength(MessageIdLength);
            e.Property(threadId).HasMaxLength(MessageIdLength);
        }

        private static void AttachmentFields<T>(
            EntityTypeBuilder<T> e,
            Expression<Func<T, string?>> fileName,
            Expression<Func<T, string?>> filePath,
            Expression<Func<T, string?>> contentType,
            Expression<Func<T, string?>> hash,
            Expression<Func<T, string?>> contentId,
            Expression<Func<T, DateTime>> createdAt)
            where T : class
        {
            e.Property(fileName).HasMaxLength(255);
            e.Property(filePath).HasMaxLength(1024);
            e.Property(contentType).HasMaxLength(255);
            e.Property(hash).HasMaxLength(64);
            e.Property(contentId).HasMaxLength(255);
            e.Property(createdAt).HasDefaultValueSql("now()");
        }
    }
}
