using Amazon.Runtime;
using Instory.API.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Instory.API.Data;

public class InstoryDbContext(DbContextOptions<InstoryDbContext> options) : IdentityDbContext<User, Role, int>(options)
{

    public DbSet<Post> Posts => Set<Post>();
    public DbSet<Comment> Comments => Set<Comment>();
    public DbSet<Like> Likes => Set<Like>();
    public DbSet<Story> Stories => Set<Story>();
    public DbSet<StoryView> StoryViews => Set<StoryView>();
    public DbSet<Follow> Follows => Set<Follow>();
    public DbSet<Friendship> Friendships => Set<Friendship>();
    public DbSet<SharePost> SharePosts => Set<SharePost>();
    public DbSet<PostReport> PostReports => Set<PostReport>();
    public DbSet<Hashtag> Hashtags => Set<Hashtag>();
    public DbSet<PostHashtag> PostHashtags => Set<PostHashtag>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<Chat> Chats => Set<Chat>();
    public DbSet<ChatParticipant> ChatParticipants => Set<ChatParticipant>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<StoryHighlight> StoryHighlights => Set<StoryHighlight>();
    public DbSet<StoryHighlightStory> StoryHighlightStories => Set<StoryHighlightStory>();
    public DbSet<EmailOtp> EmailOtps => Set<EmailOtp>();
    public DbSet<ReportReason> ReportReasons => Set<ReportReason>();
    public DbSet<HashtagTrend> HashtagTrends { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Message>().HasIndex(message => message.CallId).IsUnique();

        modelBuilder.Entity<ReportReason>().HasData(
            new ReportReason { Id = 1, Code = "SPAM", Name = "Spam", CreatedAt = DateTime.UnixEpoch },
            new ReportReason { Id = 2, Code = "HARASSMENT", Name = "Quấy rối", CreatedAt = DateTime.UnixEpoch },
            new ReportReason { Id = 3, Code = "OTHER", Name = "Lý do khác", CreatedAt = DateTime.UnixEpoch });

        modelBuilder.Entity<Follow>()
            .HasOne(f => f.Follower)
            .WithMany(u => u.Followers)
            .HasForeignKey(f => f.FollowerId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Follow>()
            .HasOne(f => f.Following)
            .WithMany(u => u.Following)
            .HasForeignKey(f => f.FollowingId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Friendship>()
            .HasOne(f => f.Requester)
            .WithMany(u => u.SentFriendRequests)
            .HasForeignKey(f => f.RequesterId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Friendship>()
            .HasOne(f => f.Addressee)
            .WithMany(u => u.ReceivedFriendRequests)
            .HasForeignKey(f => f.AddresseeId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Follow>()
            .HasIndex(f => new { f.FollowerId, f.FollowingId })
            .IsUnique();

        modelBuilder.Entity<Like>()
            .HasIndex(l => new { l.PostId, l.UserId })
            .IsUnique();

        modelBuilder.Entity<PostHashtag>()
            .HasIndex(ph => new { ph.PostId, ph.HashtagId })
            .IsUnique();

        modelBuilder.Entity<ChatParticipant>()
            .HasKey(cp => new { cp.ChatId, cp.UserId });

        modelBuilder.Entity<ChatParticipant>()
            .HasOne(cp => cp.Chat)
            .WithMany(c => c.Participants)
            .HasForeignKey(cp => cp.ChatId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<ChatParticipant>()
            .HasOne(cp => cp.User)
            .WithMany(u => u.ChatParticipants)
            .HasForeignKey(cp => cp.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Message>()
            .HasOne(m => m.Chat)
            .WithMany(c => c.Messages)
            .HasForeignKey(m => m.ChatId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Message>()
            .HasOne(m => m.Sender)
            .WithMany(u => u.Messages)
            .HasForeignKey(m => m.SenderId)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Notification>()
            .HasOne(n => n.User)
            .WithMany(u => u.Notifications)
            .HasForeignKey(n => n.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Notification>()
            .HasOne(n => n.Actor)
            .WithMany()
            .HasForeignKey(n => n.ActorId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<StoryHighlightStory>()
            .HasKey(x => new { x.HighlightId, x.StoryId });

        modelBuilder.Entity<StoryHighlightStory>()
            .HasOne(x => x.Highlight)
            .WithMany(h => h.HighlightStories)
            .HasForeignKey(x => x.HighlightId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<StoryHighlightStory>()
            .HasOne(x => x.Story)
            .WithMany()
            .HasForeignKey(x => x.StoryId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<HashtagTrend>(builder =>
        {
            builder.ToTable("hashtagtrend");

            builder.HasKey(x => x.Id);

            builder.Property(x => x.HashtagId)
                .HasColumnName("hashtag_id")
                .IsRequired();

            builder.Property(x => x.Date)
                .HasColumnName("date")
                .HasColumnType("date")
                .IsRequired();

            builder.Property(x => x.PostCount)
                .HasColumnName("post_count")
                .HasDefaultValue(0);


            builder.HasOne(x => x.Hashtag)
                .WithMany(h => h.HashtagTrends)
                .HasForeignKey(x => x.HashtagId);

            builder.HasIndex(x => new { x.HashtagId, x.Date })
                .IsUnique();
        });

        modelBuilder.Entity<PostImage>(builder =>
        {
            builder.ToTable("post_images");

            builder.HasKey(pi => pi.Id);

            builder.Property(pi => pi.ImageUrl)
                .HasColumnName("imageurl")
                .HasMaxLength(255)
                .IsRequired();

            builder.Property(pi => pi.PostId)
                .HasColumnName("post_id")
                .IsRequired();

            builder.Property(pi => pi.SortOrder)
                .HasColumnName("sort_order")
                .HasDefaultValue(0);

            builder.HasOne(pi => pi.Post)
                .WithMany(p => p.PostImages)
                .HasForeignKey(pi => pi.PostId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<Hashtag>()
        .Property(h => h.TotalPost)
        .HasDefaultValue(0);

        modelBuilder.Entity<PostReport>()
        .HasOne(pr => pr.ReportReason)
        .WithMany(rr => rr.PostReports)
        .HasForeignKey(pr => pr.ReasonId)
        .OnDelete(DeleteBehavior.Restrict); // không xóa nếu đang được sử dụng

        modelBuilder.Entity<PostReport>()
        .Property(x => x.Status)
        .HasConversion<string>()
        .HasMaxLength(20);
    }

    public override int SaveChanges()
    {
        var entries = ChangeTracker
            .Entries()
            .Where(e => e.Entity is ITrackable && (
                e.State == EntityState.Added || e.State == EntityState.Modified));

        foreach (var entityEntry in entries)
        {
            ((ITrackable)entityEntry.Entity).UpdatedAt = DateTime.UtcNow;

            if (entityEntry.State == EntityState.Added)
            {
                ((ITrackable)entityEntry.Entity).CreatedAt = DateTime.UtcNow;
            }
        }

        return base.SaveChanges();
    }
}
