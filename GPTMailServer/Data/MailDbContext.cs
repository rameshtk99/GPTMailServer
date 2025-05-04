using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using static GPTMailServer.Models.MailDbModel;

namespace GPTMailServer.Data
{
    public class MailDbContext : DbContext
    {
        public MailDbContext()
        {
        }

        // Constructor that accepts DbContextOptions
        public MailDbContext(DbContextOptions<MailDbContext> options)
            : base(options)
        {
        }

        public DbSet<MailUser> MailUsers { get; set; }
        public DbSet<DomainList> DomainLists { get; set; }  

        public DbSet<Inbox> Inboxes { get; set; }
        public DbSet<InboxAttachment> InboxAttachments { get; set; }

        public DbSet<SentBox> SentBoxs { get; set; }
        public DbSet<SentBoxRecipient> SentBoxRecipients { get; set; }
        public DbSet<SentBoxAttachment> SentBoxAttachments { get; set; }
        

        public DbSet<DraftsBox> DraftsBoxs { get; set; }
        public DbSet<DraftsBoxRecipient> DraftsBoxRecipient { get; set; }
        public DbSet<DraftBoxAttachment> DraftBoxAttachments { get; set; }



        // Add other DbSets...

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            // Configure relationships and indexes
            //modelBuilder.Entity<Inbox>()
            //    .HasMany(i => i.hasattachments)
            //    .WithOne()
            //    .HasForeignKey(a => a.InboxId)
            //    .OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<Inbox>(entity =>
            {
                entity.Property(i => i.headers)
                      .HasColumnType("jsonb")
                      .HasConversion(
                          v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
                          v => JsonSerializer.Deserialize<Dictionary<string, string>>(v, (JsonSerializerOptions?)null)!);

            });

            modelBuilder.Entity<SentBox>(entity =>
            {
                entity.Property(i => i.headers).HasColumnType("jsonb")
                        .HasConversion(
                            v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
                                  v => JsonSerializer.Deserialize<Dictionary<string, string>>(v, (JsonSerializerOptions?)null)!);

            });
            modelBuilder.Entity<SentBoxRecipient>().HasOne<SentBox>().WithMany(s => s.Recipients)
                        .HasForeignKey(r => r.sentboxid).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<SentBoxAttachment>().HasOne<SentBox>().WithMany(s => s.Attachments)
                        .HasForeignKey(r => r.sentboxid).OnDelete(DeleteBehavior.Cascade);

            // Configure other relationships...
            //modelBuilder.Entity<MailUser>(entity => { entity.HasKey(u => u.mailuserid); });
            modelBuilder.Entity<InboxAttachment>(entity => { entity.HasKey(u => u.inboxattachmentsid); });
            modelBuilder.Entity<DraftBoxAttachment>(entity => { entity.HasKey(u => u.DraftBoxAttachmentsId); });
            modelBuilder.Entity<DraftsBoxRecipient>(entity => { entity.HasKey(u => u.DraftsBoxRecipientsId); });
            modelBuilder.Entity<SentBoxAttachment>(entity => { entity.HasKey(u => u.sentboxattachmentsid); });
            modelBuilder.Entity<SentBoxRecipient>(entity => { entity.HasKey(u => u.sentboxrecipientsid); });
            modelBuilder.Entity<MailUser>().ToTable("mailuser");
            modelBuilder.Entity<MailUser>() .Property(p => p.mailuserid) .HasIdentityOptions(startValue: 1, incrementBy: 1);
            modelBuilder.Entity<Inbox>().ToTable("inbox");
            modelBuilder.Entity<InboxAttachment>().ToTable("inboxattachment");

            modelBuilder.Entity<SentBox>().ToTable("sentbox");
            modelBuilder.Entity<SentBoxAttachment>().ToTable("sentboxattachments");
            modelBuilder.Entity<SentBoxRecipient>().ToTable("sentboxrecipients");

            modelBuilder.Entity<DraftsBox>().ToTable("draftsbox");
            modelBuilder.Entity<DraftsBoxRecipient>().ToTable("draftsboxrecipient");
            modelBuilder.Entity<DraftBoxAttachment>().ToTable("draftboxattachment");
            modelBuilder.Entity<DomainList>().ToTable("domainlist");

        }
    }

}
