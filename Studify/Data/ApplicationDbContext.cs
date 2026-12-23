using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Studify.Data;

public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    public DbSet<Group> Groups => Set<Group>();
    public DbSet<CourseTask> CourseTasks => Set<CourseTask>();
    public DbSet<TaskGroup> TaskGroups => Set<TaskGroup>();
    public DbSet<TaskAttachment> TaskAttachments => Set<TaskAttachment>();
    public DbSet<TaskSubmission> TaskSubmissions => Set<TaskSubmission>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();
    public DbSet<Section> Sections => Set<Section>();
    public DbSet<SectionGroup> SectionGroups => Set<SectionGroup>();
    public DbSet<Post> Posts => Set<Post>();
    public DbSet<PostStep> PostSteps => Set<PostStep>();
    public DbSet<PostImage> PostImages => Set<PostImage>();
    public DbSet<Video> Videos => Set<Video>();
    public DbSet<AuditLogEntry> AuditLogs => Set<AuditLogEntry>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<Group>().HasIndex(group => group.Name).IsUnique();
        // Группы колледжа больше не засеиваются: чистые установки начинаются
        // с мастера настройки, а существующие данные не затрагиваются.

        builder.Entity<AuditLogEntry>(entry =>
        {
            entry.Property(item => item.ActorId).HasMaxLength(450);
            entry.Property(item => item.ActorName).HasMaxLength(150).IsRequired();
            entry.Property(item => item.Action).HasMaxLength(80).IsRequired();
            entry.Property(item => item.EntityType).HasMaxLength(60).IsRequired();
            entry.Property(item => item.EntityId).HasMaxLength(80);
            entry.Property(item => item.Details).HasMaxLength(2000).IsRequired();
            entry.HasIndex(item => item.Timestamp);
            entry.HasIndex(item => new { item.EntityType, item.EntityId });
        });

        builder.Entity<CourseTask>(task =>
        {
            task.Property(courseTask => courseTask.Title).HasMaxLength(200).IsRequired();
            task.Property(courseTask => courseTask.Description).HasMaxLength(4000);
            task.Property(courseTask => courseTask.MaxScore).HasDefaultValue(100);
            task.Property(courseTask => courseTask.Kind)
                .HasConversion<int>()
                .HasDefaultValue(CourseTaskKind.Assignment);
            task.HasOne(courseTask => courseTask.Teacher)
                .WithMany()
                .HasForeignKey(courseTask => courseTask.TeacherId)
                .OnDelete(DeleteBehavior.Restrict);
            task.HasIndex(courseTask => courseTask.PostId);
            task.HasOne(courseTask => courseTask.Post)
                .WithMany(post => post.Tasks)
                .HasForeignKey(courseTask => courseTask.PostId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<TaskGroup>(entity =>
        {
            entity.HasKey(tg => new { tg.TaskId, tg.GroupId });
            entity.Property(tg => tg.IsOpen).HasDefaultValue(false);
            entity.HasOne(tg => tg.CourseTask)
                .WithMany(courseTask => courseTask.TaskGroups)
                .HasForeignKey(tg => tg.TaskId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(tg => tg.Group)
                .WithMany(group => group.TaskGroups)
                .HasForeignKey(tg => tg.GroupId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<TaskAttachment>(attachment =>
        {
            attachment.Property(a => a.FileName).HasMaxLength(260).IsRequired();
            attachment.Property(a => a.StoredName).HasMaxLength(80).IsRequired();
            attachment.Property(a => a.ContentType).HasMaxLength(150).IsRequired();
            attachment.HasOne(a => a.CourseTask)
                .WithMany(courseTask => courseTask.Attachments)
                .HasForeignKey(a => a.TaskId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<TaskSubmission>(submission =>
        {
            submission.Property(s => s.FileName).HasMaxLength(260).IsRequired();
            submission.Property(s => s.StoredName).HasMaxLength(80).IsRequired();
            submission.Property(s => s.ContentType).HasMaxLength(150).IsRequired();
            submission.Property(s => s.Comment).HasMaxLength(2000);
            submission.Property(s => s.Feedback).HasMaxLength(4000);
            submission.Property(s => s.IsAfterRevision).HasDefaultValue(false);
            submission.HasIndex(s => new { s.TaskId, s.StudentId });
            submission.HasOne(s => s.CourseTask)
                .WithMany(courseTask => courseTask.Submissions)
                .HasForeignKey(s => s.TaskId)
                .OnDelete(DeleteBehavior.Cascade);
            submission.HasOne(s => s.Student)
                .WithMany()
                .HasForeignKey(s => s.StudentId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<SystemSetting>(setting =>
        {
            setting.Property(item => item.Id).ValueGeneratedNever();
            setting.Property(item => item.MaxUploadSizeMb).HasDefaultValue(SystemSetting.DefaultMaxUploadSizeMb);
            setting.Property(item => item.MaxTaskFiles).HasDefaultValue(SystemSetting.DefaultTaskFiles);
            setting.Property(item => item.MaxTaskFilesTotalMb).HasDefaultValue(SystemSetting.DefaultTaskFilesTotalMb);
            setting.Property(item => item.MaxVideoSizeMb).HasDefaultValue(SystemSetting.DefaultMaxVideoSizeMb);
            setting.Property(item => item.MaxPostImageSizeMb).HasDefaultValue(SystemSetting.DefaultMaxPostImageSizeMb);
            setting.Property(item => item.MaxPostImagesPerStep).HasDefaultValue(SystemSetting.DefaultMaxPostImagesPerStep);
            setting.Property(item => item.TerminologyMode)
                .HasConversion<int>()
                .HasDefaultValue(TerminologyMode.GroupsTeachers);
            setting.Property(item => item.SetupCompleted).HasDefaultValue(false);
            setting.HasOne(item => item.UpdatedBy)
                .WithMany()
                .HasForeignKey(item => item.UpdatedById)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<SystemSetting>().HasData(new SystemSetting
        {
            Id = SystemSetting.SingletonId,
            MaxUploadSizeMb = SystemSetting.DefaultMaxUploadSizeMb,
            MaxTaskFiles = SystemSetting.DefaultTaskFiles,
            MaxTaskFilesTotalMb = SystemSetting.DefaultTaskFilesTotalMb,
            MaxVideoSizeMb = SystemSetting.DefaultMaxVideoSizeMb,
            MaxPostImageSizeMb = SystemSetting.DefaultMaxPostImageSizeMb,
            MaxPostImagesPerStep = SystemSetting.DefaultMaxPostImagesPerStep,
            UpdatedAt = new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero)
        });

        builder.Entity<Section>(section =>
        {
            section.Property(s => s.Title).HasMaxLength(200).IsRequired();
            section.Property(s => s.Description).HasMaxLength(2000);
            section.Property(s => s.Icon).HasMaxLength(40);
            section.Property(s => s.VisibleToAllGroups).HasDefaultValue(true);
            section.Property(s => s.OwnerId).IsRequired();
            section.HasIndex(s => s.SortOrder);
            section.HasIndex(s => s.OwnerId);
            section.HasOne(s => s.Owner)
                .WithMany()
                .HasForeignKey(s => s.OwnerId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<SectionGroup>(entity =>
        {
            entity.HasKey(link => new { link.SectionId, link.GroupId });
            entity.HasIndex(link => link.GroupId);
            entity.HasOne(link => link.Section)
                .WithMany(section => section.GroupVisibility)
                .HasForeignKey(link => link.SectionId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(link => link.Group)
                .WithMany(group => group.SectionGroups)
                .HasForeignKey(link => link.GroupId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Post>(post =>
        {
            post.Property(p => p.Title).HasMaxLength(200).IsRequired();
            post.Property(p => p.Summary).HasMaxLength(500).IsRequired();
            post.Property(p => p.Content).HasMaxLength(8000).IsRequired();
            post.Property(p => p.Status).HasConversion<int>().HasDefaultValue(PostStatus.Draft);
            post.HasIndex(p => new { p.SectionId, p.Status });
            post.HasOne(p => p.Section)
                .WithMany(section => section.Posts)
                .HasForeignKey(p => p.SectionId)
                .OnDelete(DeleteBehavior.Restrict);
            post.HasOne(p => p.Author)
                .WithMany()
                .HasForeignKey(p => p.AuthorId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<PostStep>(step =>
        {
            step.Property(s => s.Title).HasMaxLength(200).IsRequired();
            step.Property(s => s.Content).HasMaxLength(4000).IsRequired();
            step.HasIndex(s => new { s.PostId, s.SortOrder });
            step.HasOne(s => s.Post)
                .WithMany(post => post.Steps)
                .HasForeignKey(s => s.PostId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<PostImage>(image =>
        {
            image.Property(i => i.FileName).HasMaxLength(260).IsRequired();
            image.Property(i => i.StoredName).HasMaxLength(80).IsRequired();
            image.Property(i => i.ContentType).HasMaxLength(150).IsRequired();
            image.HasIndex(i => new { i.PostStepId, i.SortOrder });
            image.HasOne(i => i.PostStep)
                .WithMany(step => step.Images)
                .HasForeignKey(i => i.PostStepId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Video>(video =>
        {
            video.Property(v => v.Title).HasMaxLength(200).IsRequired();
            video.Property(v => v.Description).HasMaxLength(4000).IsRequired();
            video.Property(v => v.FileName).HasMaxLength(260).IsRequired();
            video.Property(v => v.StoredName).HasMaxLength(80).IsRequired();
            video.Property(v => v.ContentType).HasMaxLength(150).IsRequired();
            video.HasIndex(v => new { v.SectionId, v.UploadedAt });
            video.HasOne(v => v.Section)
                .WithMany(section => section.Videos)
                .HasForeignKey(v => v.SectionId)
                .OnDelete(DeleteBehavior.Restrict);
            video.HasOne(v => v.Post)
                .WithMany(post => post.Videos)
                .HasForeignKey(v => v.PostId)
                .OnDelete(DeleteBehavior.SetNull);
            video.HasOne(v => v.Author)
                .WithMany()
                .HasForeignKey(v => v.AuthorId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<IdentityRole>().HasData(
            new IdentityRole
            {
                Id = "a0000000-0000-0000-0000-000000000001",
                Name = ApplicationRoles.Administrator,
                NormalizedName = ApplicationRoles.Administrator.ToUpperInvariant(),
                ConcurrencyStamp = "a0000000-0000-0000-0000-000000000001"
            },
            new IdentityRole
            {
                Id = "a0000000-0000-0000-0000-000000000002",
                Name = ApplicationRoles.Teacher,
                NormalizedName = ApplicationRoles.Teacher.ToUpperInvariant(),
                ConcurrencyStamp = "a0000000-0000-0000-0000-000000000002"
            },
            new IdentityRole
            {
                Id = "a0000000-0000-0000-0000-000000000003",
                Name = ApplicationRoles.Student,
                NormalizedName = ApplicationRoles.Student.ToUpperInvariant(),
                ConcurrencyStamp = "a0000000-0000-0000-0000-000000000003"
            });
        // Группы колледжа больше не засеиваются: чистые установки начинаются
        // с мастера настройки, а существующие данные не затрагиваются.
    }
}
