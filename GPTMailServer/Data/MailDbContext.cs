using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using static GPTMailServer.Models.MailDbModel;

namespace GPTMailServer.Data
{
    public class MailDbContext : DbContext
    {
        public MailDbContext(DbContextOptions<MailDbContext> options)
            : base(options)
        {
        }

        public DbSet<MailUser> MailUsers => Set<MailUser>();
        public DbSet<DomainList> DomainLists => Set<DomainList>();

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
            var headerComparer = new ValueComparer<Dictionary<string, string>?>(
                (a, b) => JsonSerializer.Serialize(a, (JsonSerializerOptions?)null) == JsonSerializer.Serialize(b, (JsonSerializerOptions?)null),
                v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null).GetHashCode(),
                v => v == null ? null : new Dictionary<string, string>(v));

            modelBuilder.Entity<MailUser>(e =>
            {
                e.ToTable("mailuser");
                e.HasKey(u => u.mailuserid);
            });

            modelBuilder.Entity<DomainList>(e =>
            {
                e.ToTable("domainlist");
                e.HasKey(d => d.DomainListId);
            });

            modelBuilder.Entity<Inbox>(e =>
            {
                e.ToTable("inbox");
                e.HasKey(i => i.inboxid);
                e.Property(i => i.headers)
                    .HasColumnType("jsonb")
                    .HasConversion(
                        v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
                        v => JsonSerializer.Deserialize<Dictionary<string, string>>(v, (JsonSerializerOptions?)null) ?? new Dictionary<string, string>(),
                        headerComparer);
                e.HasMany(i => i.attachments).WithOne().HasForeignKey(a => a.inboxid).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<InboxAttachment>(e =>
            {
                e.ToTable("inboxattachments");
                e.HasKey(a => a.inboxattachmentsid);
            });

            modelBuilder.Entity<SentBox>(e =>
            {
                e.ToTable("sentbox");
                e.HasKey(s => s.sentboxid);
                e.Property(s => s.headers)
                    .HasColumnType("jsonb")
                    .HasConversion(
                        v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
                        v => JsonSerializer.Deserialize<Dictionary<string, string>>(v, (JsonSerializerOptions?)null) ?? new Dictionary<string, string>(),
                        headerComparer);
                e.HasMany(s => s.Recipients).WithOne().HasForeignKey(r => r.sentboxid).OnDelete(DeleteBehavior.Cascade);
                e.HasMany(s => s.Attachments).WithOne().HasForeignKey(a => a.sentboxid).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<SentBoxRecipient>(e =>
            {
                e.ToTable("sentboxrecipients");
                e.HasKey(r => r.sentboxrecipientsid);
            });

            modelBuilder.Entity<SentBoxAttachment>(e =>
            {
                e.ToTable("sentboxattachments");
                e.HasKey(a => a.sentboxattachmentsid);
            });

            modelBuilder.Entity<DraftsBox>(e =>
            {
                e.ToTable("draftsbox");
                e.HasKey(d => d.DraftsBoxId);
                e.Property(d => d.Headers)
                    .HasColumnType("jsonb")
                    .HasConversion(
                        v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
                        v => JsonSerializer.Deserialize<Dictionary<string, string>>(v, (JsonSerializerOptions?)null) ?? new Dictionary<string, string>(),
                        headerComparer);
                e.HasMany(d => d.Recipients).WithOne().HasForeignKey(r => r.DraftsBoxId).OnDelete(DeleteBehavior.Cascade);
                e.HasMany(d => d.Attachments).WithOne().HasForeignKey(a => a.DraftsBoxId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<DraftsBoxRecipient>(e =>
            {
                e.ToTable("draftsboxrecipients");
                e.HasKey(r => r.DraftsBoxRecipientsId);
            });

            modelBuilder.Entity<DraftBoxAttachment>(e =>
            {
                e.ToTable("draftboxattachments");
                e.HasKey(a => a.DraftBoxAttachmentsId);
            });

            modelBuilder.Entity<OutboundMessage>(e =>
            {
                e.ToTable("outboundmessage");
                e.HasKey(m => m.outboundmessageid);
                e.HasMany(m => m.Recipients).WithOne(r => r.Message!).HasForeignKey(r => r.outboundmessageid).OnDelete(DeleteBehavior.Cascade);
                e.Property(m => m.createdat).HasColumnType("timestamp with time zone");
            });

            modelBuilder.Entity<OutboundRecipient>(e =>
            {
                e.ToTable("outboundrecipient");
                e.HasKey(r => r.outboundrecipientid);
                e.Property(r => r.nextattemptat).HasColumnType("timestamp with time zone");
                e.Property(r => r.lastattemptat).HasColumnType("timestamp with time zone");
                e.Property(r => r.lockeduntil).HasColumnType("timestamp with time zone");
            });

            // Older tables use "timestamp without time zone". Those values are written and read as UTC.
            var utcConverter = new ValueConverter<DateTime, DateTime>(
                v => DateTime.SpecifyKind(v.Kind == DateTimeKind.Local ? v.ToUniversalTime() : v, DateTimeKind.Unspecified),
                v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
            var nullableUtcConverter = new ValueConverter<DateTime?, DateTime?>(
                v => v.HasValue ? DateTime.SpecifyKind(v.Value.Kind == DateTimeKind.Local ? v.Value.ToUniversalTime() : v.Value, DateTimeKind.Unspecified) : v,
                v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);

            // The schema was created with unquoted (case-folded) identifiers, so every column is lower case.
            foreach (var entity in modelBuilder.Model.GetEntityTypes())
            {
                foreach (var property in entity.GetProperties())
                {
                    property.SetColumnName(property.Name.ToLowerInvariant());

                    if (property.GetColumnType() == "timestamp with time zone")
                    {
                        continue;
                    }

                    if (property.ClrType == typeof(DateTime))
                    {
                        property.SetColumnType("timestamp without time zone");
                        property.SetValueConverter(utcConverter);
                    }
                    else if (property.ClrType == typeof(DateTime?))
                    {
                        property.SetColumnType("timestamp without time zone");
                        property.SetValueConverter(nullableUtcConverter);
                    }
                }
            }
        }
    }
}
