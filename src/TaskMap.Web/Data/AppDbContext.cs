using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using TaskMap.Web.Data.Entities;

namespace TaskMap.Web.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityDbContext<AppUser>(options)
{
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<TaskItem> TaskItems => Set<TaskItem>();
    public DbSet<Label> Labels => Set<Label>();
    public DbSet<TaskLabel> TaskLabels => Set<TaskLabel>();
    public DbSet<TaskComment> TaskComments => Set<TaskComment>();
    public DbSet<TaskVote> TaskVotes => Set<TaskVote>();
    public DbSet<UserNotification> UserNotifications => Set<UserNotification>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<AppUser>(entity =>
        {
            entity.Property(u => u.FullName)
                .IsRequired()
                .HasMaxLength(120);

            entity.Property(u => u.JobTitle)
                .HasMaxLength(80);

            entity.Property(u => u.AvatarToken)
                .IsRequired()
                .HasMaxLength(24)
                .HasDefaultValue("blue");
        });

        builder.Entity<Project>(entity =>
        {
            entity.Property(p => p.Key)
                .IsRequired()
                .HasMaxLength(16);

            entity.Property(p => p.Name)
                .IsRequired()
                .HasMaxLength(120);

            entity.Property(p => p.Description)
                .IsRequired()
                .HasMaxLength(1000)
                .HasDefaultValue(string.Empty);

            entity.HasIndex(p => p.Key)
                .IsUnique();

            entity.HasOne(p => p.Owner)
                .WithMany(u => u.OwnedProjects)
                .HasForeignKey(p => p.OwnerId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<TaskItem>(entity =>
        {
            entity.Property(t => t.Title)
                .IsRequired()
                .HasMaxLength(200);

            entity.Property(t => t.Description)
                .IsRequired()
                .HasMaxLength(4000)
                .HasDefaultValue(string.Empty);

            entity.HasIndex(t => new { t.ProjectId, t.Status });
            entity.HasIndex(t => t.Title);
            entity.HasIndex(t => t.CreatedAt);
            entity.HasIndex(t => new { t.Priority, t.DueDate });

            entity.HasOne(t => t.Project)
                .WithMany(p => p.Tasks)
                .HasForeignKey(t => t.ProjectId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(t => t.CreatedBy)
                .WithMany(u => u.CreatedTasks)
                .HasForeignKey(t => t.CreatedById)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(t => t.Assignee)
                .WithMany(u => u.AssignedTasks)
                .HasForeignKey(t => t.AssigneeId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<Label>(entity =>
        {
            entity.Property(l => l.Name)
                .IsRequired()
                .HasMaxLength(40);

            entity.Property(l => l.ColorToken)
                .IsRequired()
                .HasMaxLength(24);

            entity.Property(l => l.ColorHex)
                .IsRequired()
                .HasMaxLength(7);

            entity.Property(l => l.Description)
                .IsRequired()
                .HasMaxLength(200)
                .HasDefaultValue(string.Empty);

            entity.HasIndex(l => l.Name)
                .IsUnique();
        });

        builder.Entity<TaskLabel>(entity =>
        {
            entity.HasKey(tl => new { tl.TaskItemId, tl.LabelId });

            entity.HasOne(tl => tl.TaskItem)
                .WithMany(t => t.TaskLabels)
                .HasForeignKey(tl => tl.TaskItemId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(tl => tl.Label)
                .WithMany(l => l.TaskLabels)
                .HasForeignKey(tl => tl.LabelId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<TaskComment>(entity =>
        {
            entity.Property(c => c.Body)
                .IsRequired()
                .HasMaxLength(2000);

            entity.HasOne(c => c.TaskItem)
                .WithMany(t => t.Comments)
                .HasForeignKey(c => c.TaskItemId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(c => c.Author)
                .WithMany(u => u.Comments)
                .HasForeignKey(c => c.AuthorId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<TaskVote>(entity =>
        {
            entity.HasKey(tv => new { tv.TaskItemId, tv.UserId });

            entity.HasOne(tv => tv.TaskItem)
                .WithMany(t => t.Votes)
                .HasForeignKey(tv => tv.TaskItemId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(tv => tv.User)
                .WithMany(u => u.TaskVotes)
                .HasForeignKey(tv => tv.UserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<UserNotification>(entity =>
        {
            entity.Property(n => n.EventType)
                .IsRequired()
                .HasMaxLength(64);

            entity.Property(n => n.Message)
                .IsRequired()
                .HasMaxLength(500);

            entity.HasIndex(n => new { n.UserId, n.IsRead, n.CreatedAt });

            entity.HasOne(n => n.User)
                .WithMany(u => u.Notifications)
                .HasForeignKey(n => n.UserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(n => n.Project)
                .WithMany(p => p.Notifications)
                .HasForeignKey(n => n.ProjectId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.SetNull);
        });
    }
}
