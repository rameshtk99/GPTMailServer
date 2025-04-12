using Microsoft.EntityFrameworkCore;
using static GPTMailServer.Models.MailDbModel;

namespace GPTMailServer.Data
{
    public class MailDbContext : DbContext
    {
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
            modelBuilder.Entity<Inbox>()
                .HasMany(i => i.Attachments)
                .WithOne()
                .HasForeignKey(a => a.InboxId)
                .OnDelete(DeleteBehavior.Cascade);

            // Configure other relationships...
        }
    }

}
