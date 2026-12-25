using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Laneway.Api;

public class ApplicationDbContext : DbContext, IDataProtectionKeyContext
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options)
    {
    }

    public DbSet<WorkSpace> WorkSpaces { get; set; }
    public DbSet<Board> Boards { get; set; }
    public DbSet<WorkspaceMember> WorkspaceMembers { get; set; }
    public DbSet<BoardMember> BoardMembers { get; set; }
    public DbSet<FormerReader> FormerReaders { get; set; }
    public DbSet<DeletedPlace> DeletedPlaces { get; set; }
    public DbSet<Invite> Invites { get; set; }
    public DbSet<List> Lists { get; set; }
    public DbSet<Card> Cards { get; set; }
    public DbSet<Label> Labels { get; set; }
    public DbSet<Checklist> Checklists { get; set; }
    public DbSet<CheckItem> CheckItems { get; set; }
    public DbSet<Attachment> Attachments { get; set; }
    public DbSet<PendingObjectDelete> PendingObjectDeletes { get; set; }
    public DbSet<ActivityEntry> ActivityEntries { get; set; }
    public DbSet<CopyJob> CopyJobs { get; set; }
    public DbSet<Delivery> Deliveries { get; set; }
    public DbSet<Suppression> Suppressions { get; set; }
    public DbSet<BrevoLogDelete> BrevoLogDeletes { get; set; }
    public DbSet<LedgerWrite> LedgerWrites { get; set; }
    public DbSet<User> Users { get; set; }
    public DbSet<Account> Accounts { get; set; }
    public DbSet<Session> Sessions { get; set; }
    public DbSet<RefreshToken> RefreshTokens { get; set; }
    public DbSet<AuthToken> AuthTokens { get; set; }
    public DbSet<PasswordHistoryEntry> PasswordHistory { get; set; }
    public DbSet<ExternalLogin> ExternalLogins { get; set; }
    public DbSet<TermsAcceptance> TermsAcceptances { get; set; }
    public DbSet<ExportRecord> ExportRecords { get; set; }
    public DbSet<DataProtectionKey> DataProtectionKeys { get; set; }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<Enum>().HaveConversion<string>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Account>(entity =>
        {
            entity.HasKey(a => a.Id);
            entity.Property(a => a.Id)
                .IsRequired();
            entity.Property(a => a.Name)
                .HasColumnType("varchar(100)")
                .IsRequired();
            entity.Property(a => a.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP AT TIME ZONE 'UTC'")
                .HasColumnType("timestamp with time zone");
            entity.Property(a => a.UpdatedAt)
            .HasColumnType("timestamp with time zone")
                .IsRequired(false);
            entity.HasOne(a => a.User)
                .WithMany(u => u.Accounts)
                .HasForeignKey(a => a.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasQueryFilter(a => a.User != null && a.User.DeletedAt == null);
            ActorKeys(entity);
        });

        modelBuilder.Entity<User>(entity =>
        {
            entity.HasKey(u => u.Id);
            entity.Property(u => u.Id)
                .IsRequired();
            entity.Property(u => u.FirstName)
                .HasColumnType($"varchar({FieldLimits.UserFirstName})")
                 .IsRequired();
            entity.Property(u => u.LastName)
                .HasColumnType($"varchar({FieldLimits.UserLastName})")
                .IsRequired();
            entity.Property(u => u.Username)
                .HasColumnType($"varchar({FieldLimits.Username})")
                .IsRequired();
            entity.HasIndex(u => u.Username)
                .IsUnique()
                .HasFilter("\"DeletedAt\" IS NULL");
            entity.Property(u => u.Email)
                .HasColumnType($"varchar({FieldLimits.UserEmail})")
                .IsRequired();
            entity.HasIndex(u => u.Email)
                .IsUnique()
                .HasFilter("\"DeletedAt\" IS NULL");
            entity.Property(u => u.PasswordHash)
                .HasColumnType("varchar(500)");
            entity.Property(u => u.PhoneNumber)
                .HasColumnType($"varchar({FieldLimits.UserPhoneNumber})")
                .HasDefaultValue(string.Empty);
            entity.Property(u => u.ProfilePictureUrl);
            entity.Property(u => u.Bio)
                .HasColumnType($"varchar({FieldLimits.UserBio})")
                .HasDefaultValue(string.Empty);
            entity.Property(u => u.Language)
                .HasColumnType($"varchar({FieldLimits.UserLanguage})")
               .HasDefaultValue("en-US");
            entity.Property(u => u.TimeZone)
                .HasColumnType($"varchar({FieldLimits.UserTimeZone})")
                .HasDefaultValue("UTC");
            entity.Property(u => u.Location)
                .HasColumnType($"varchar({FieldLimits.UserLocation})");
            entity.Property(u => u.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP AT TIME ZONE 'UTC'")
                .HasColumnType("timestamp with time zone");
            entity.Property(u => u.CreatedBy)
                .IsRequired();
            entity.Property(u => u.UpdatedAt)
                 .HasColumnType("timestamp with time zone")
                .IsRequired(false);
            entity.Property(u => u.UpdatedBy)
                .IsRequired(false);
            entity.Property(u => u.DeletedAt)
                .HasColumnType("timestamp with time zone")
                .IsRequired(false);
            entity.Property(u => u.DeletionDate)
                .HasColumnType("timestamp with time zone");
            entity.Property(u => u.PurgedAt)
                .HasColumnType("timestamp with time zone");
            entity.HasQueryFilter(u => u.DeletedAt == null);
            ActorKeys(entity);
        });

        modelBuilder.Entity<Session>(entity =>
        {
            entity.Property(s => s.UserAgent).HasColumnType($"varchar({FieldLimits.SessionUserAgent})");
            entity.Property(s => s.EndReason).HasColumnType("varchar(32)");
            entity.HasOne<User>()
                .WithMany()
                .HasForeignKey(s => s.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(s => s.UserId);
        });

        modelBuilder.Entity<RefreshToken>(entity =>
        {
            entity.HasOne<Session>()
                .WithMany()
                .HasForeignKey(t => t.SessionId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(t => t.TokenHash).IsUnique();
        });

        modelBuilder.Entity<AuthToken>(entity =>
        {
            entity.Property(t => t.Kind).HasColumnType("varchar(32)");
            entity.Property(t => t.Email).HasColumnType($"varchar({FieldLimits.UserEmail})");
            entity.HasOne<User>()
                .WithMany()
                .HasForeignKey(t => t.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(t => t.TokenHash).IsUnique();
            entity.HasIndex(t => new { t.UserId, t.Kind });
        });

        modelBuilder.Entity<ExportRecord>(entity =>
        {
            entity.HasOne<User>()
                .WithMany()
                .HasForeignKey(r => r.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(r => new { r.UserId, r.StartedAt });
            entity.HasIndex(r => r.StartedAt);
        });

        modelBuilder.Entity<PasswordHistoryEntry>(entity =>
        {
            entity.Property(h => h.PasswordHash).HasColumnType("varchar(500)");
            entity.HasOne<User>()
                .WithMany()
                .HasForeignKey(h => h.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(h => new { h.UserId, h.ReplacedAt });
        });

        modelBuilder.Entity<ExternalLogin>(entity =>
        {
            entity.Property(l => l.Provider).HasColumnType("varchar(32)");
            entity.Property(l => l.Subject).HasColumnType($"varchar({FieldLimits.ExternalLoginSubject})");
            entity.HasOne<User>()
                .WithMany()
                .HasForeignKey(l => l.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(l => new { l.Provider, l.Subject }).IsUnique().HasDatabaseName(ExternalLogin.SubjectIndex);
            entity.HasIndex(l => new { l.UserId, l.Provider }).IsUnique();
        });

        modelBuilder.Entity<TermsAcceptance>(entity =>
        {
            entity.HasOne<User>()
                .WithMany()
                .HasForeignKey(a => a.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(a => new { a.UserId, a.AcceptedAt });
        });

        modelBuilder.Entity<WorkSpace>(entity =>
        {
            entity.Property(ws => ws.Name).HasColumnType($"varchar({FieldLimits.WorkspaceName})");
            entity.Property(ws => ws.Description).HasColumnType($"varchar({FieldLimits.WorkspaceDescription})");
            ActorKeys(entity);
        });

        modelBuilder.Entity<Board>(entity =>
        {
            entity.Property(b => b.Name).HasColumnType($"varchar({FieldLimits.BoardName})");
            entity.Property(b => b.Description).HasColumnType($"varchar({FieldLimits.BoardDescription})");
            entity.HasOne<WorkSpace>()
                .WithMany(ws => ws.Boards)
                .HasForeignKey(b => b.WorkspaceId)
                .OnDelete(DeleteBehavior.Restrict);
            ActorKeys(entity);
        });

        modelBuilder.Entity<WorkspaceMember>(entity =>
        {
            entity.HasOne<WorkSpace>()
                .WithMany()
                .HasForeignKey(m => m.WorkspaceId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<User>()
                .WithMany()
                .HasForeignKey(m => m.UserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(m => new { m.WorkspaceId, m.UserId }).IsUnique();
            entity.HasIndex(m => m.UserId);
            ActorKeys(entity);
        });

        modelBuilder.Entity<BoardMember>(entity =>
        {
            entity.HasOne<Board>()
                .WithMany()
                .HasForeignKey(m => m.BoardId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<User>()
                .WithMany()
                .HasForeignKey(m => m.UserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(m => new { m.BoardId, m.UserId }).IsUnique();
            entity.HasIndex(m => m.UserId);
            ActorKeys(entity);
        });

        modelBuilder.Entity<Invite>(entity =>
        {
            entity.Property(i => i.Email).HasColumnType($"varchar({FieldLimits.UserEmail})");
            entity.Property(i => i.Role).HasColumnType("varchar(20)");
            entity.Property(i => i.CreatedAt).HasColumnType("timestamp with time zone");
            entity.Property(i => i.ExpiresAt).HasColumnType("timestamp with time zone");
            entity.Property(i => i.EmailedAt).HasColumnType("timestamp with time zone");
            entity.HasOne<WorkSpace>()
                .WithMany()
                .HasForeignKey(i => i.WorkspaceId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Board>()
                .WithMany()
                .HasForeignKey(i => i.BoardId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<User>()
                .WithMany()
                .HasForeignKey(i => i.InvitedBy)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(i => new { i.WorkspaceId, i.Email }).IsUnique();
            entity.HasIndex(i => new { i.BoardId, i.Email }).IsUnique();
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Invites_OnePlace", "(\"WorkspaceId\" IS NULL) <> (\"BoardId\" IS NULL)"));
        });

        modelBuilder.Entity<FormerReader>(entity =>
        {
            entity.HasKey(reader => new { reader.PlaceId, reader.UserId });
            entity.HasOne<User>()
                .WithMany()
                .HasForeignKey(reader => reader.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(reader => reader.UserId);
        });

        modelBuilder.Entity<DeletedPlace>(entity =>
        {
            entity.HasKey(place => place.PlaceId);
            entity.Property(place => place.DeletedAt).HasColumnType("timestamp with time zone");
            entity.HasIndex(place => place.DeletedAt);
        });

        modelBuilder.Entity<List>(entity =>
        {
            entity.Property(l => l.Name).HasColumnType($"varchar({FieldLimits.ListName})");
            entity.HasIndex(l => new { l.BoardId, l.Position });
            ActorKeys(entity);
        });

        modelBuilder.Entity<Card>(entity =>
        {
            entity.Property(c => c.Title).HasColumnType($"varchar({FieldLimits.CardTitle})");
            entity.Property(c => c.Description).HasColumnType($"varchar({FieldLimits.CardDescription})");
            entity.HasIndex(c => new { c.ListId, c.Position });
            entity.HasMany(c => c.Labels)
                .WithMany(l => l.Cards)
                .UsingEntity(j => j.ToTable("CardLabels"));
            entity.HasOne<Attachment>()
                .WithMany()
                .HasForeignKey(c => c.CoverAttachmentId)
                .OnDelete(DeleteBehavior.SetNull);
            ActorKeys(entity);
        });

        modelBuilder.Entity<Attachment>(entity =>
        {
            entity.Property(a => a.Name).HasColumnType($"varchar({FieldLimits.AttachmentName})");
            entity.Property(a => a.Url).HasColumnType($"varchar({FieldLimits.AttachmentUrl})");
            entity.Property(a => a.FileName).HasColumnType($"varchar({FieldLimits.AttachmentFileName})");
            entity.Property(a => a.MimeType).HasColumnType($"varchar({FieldLimits.AttachmentMimeType})");
            entity.Property(a => a.ObjectKey).HasColumnType($"varchar({FieldLimits.AttachmentObjectKey})");
            entity.HasOne<Card>()
                .WithMany()
                .HasForeignKey(a => a.CardId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.ToTable(table => table.HasCheckConstraint("CK_Attachments_Kind", KindHoldsItsColumns));
            ActorKeys(entity);
        });

        modelBuilder.Entity<PendingObjectDelete>(entity =>
        {
            entity.HasKey(p => p.ObjectKey);
            entity.Property(p => p.ObjectKey).HasColumnType($"varchar({FieldLimits.AttachmentObjectKey})");
            entity.Property(p => p.NotBefore).HasColumnType("timestamp with time zone");
            entity.HasIndex(p => p.NotBefore);
        });

        modelBuilder.Entity<Checklist>(entity =>
        {
            entity.Property(c => c.Name).HasColumnType($"varchar({FieldLimits.ChecklistName})");
            entity.HasOne<Card>()
                .WithMany()
                .HasForeignKey(c => c.CardId)
                .OnDelete(DeleteBehavior.Cascade);
            ActorKeys(entity);
        });

        modelBuilder.Entity<CheckItem>(entity =>
        {
            entity.Property(i => i.Name).HasColumnType($"varchar({FieldLimits.CheckItemName})");
            entity.HasOne<Checklist>()
                .WithMany(c => c.CheckItems)
                .HasForeignKey(i => i.ChecklistId)
                .OnDelete(DeleteBehavior.Cascade);
            ActorKeys(entity);
        });

        modelBuilder.Entity<ActivityEntry>(entity =>
        {
            entity.Property(e => e.CreatedAt).HasColumnType("timestamp with time zone");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp with time zone");
            entity.Property(e => e.Data).HasColumnType("jsonb");
            entity.Property(e => e.Text).HasColumnType($"varchar({FieldLimits.CommentText})");
            entity.HasOne<User>()
                .WithMany()
                .HasForeignKey(e => e.CreatedBy)
                .OnDelete(DeleteBehavior.Restrict);
            foreach (var place in PlaceColumns)
            {
                entity.HasIndex(place, nameof(ActivityEntry.CreatedAt), nameof(ActivityEntry.Id))
                    .IsDescending(false, true, true);
            }
            entity.HasIndex(e => e.UserIds).HasMethod("gin");
            entity.HasIndex(e => e.CardId)
                .HasDatabaseName("IX_ActivityEntries_CardId_Comment")
                .HasFilter($"\"Type\" = '{nameof(ActivityType.Comment)}'");
        });

        modelBuilder.Entity<CopyJob>(entity =>
        {
            entity.Property(job => job.Request).HasColumnType("jsonb");
            entity.Property(job => job.Errors).HasColumnType("jsonb");
            entity.Property(job => job.CreatedAt).HasColumnType("timestamp with time zone");
            entity.Property(job => job.StartedAt).HasColumnType("timestamp with time zone");
            entity.Property(job => job.FinishedAt).HasColumnType("timestamp with time zone");
            entity.Property(job => job.Traceparent).HasColumnType("varchar(55)");
            entity.HasOne<User>()
                .WithMany()
                .HasForeignKey(job => job.CreatedBy)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(job => new { job.FinishedAt, job.CreatedAt });
        });

        modelBuilder.Entity<Delivery>(entity =>
        {
            entity.Property(d => d.Message).HasColumnType("jsonb");
            entity.Property(d => d.Address).HasColumnType("varchar(255)");
            entity.Property(d => d.CreatedAt).HasColumnType("timestamp with time zone");
            entity.Property(d => d.NextAttemptAt).HasColumnType("timestamp with time zone");
            entity.Property(d => d.SendBy).HasColumnType("timestamp with time zone");
            entity.Property(d => d.Traceparent).HasColumnType("varchar(55)");
            entity.HasIndex(d => new { d.Status, d.NextAttemptAt });
            entity.HasIndex(d => d.CreatedAt);
            entity.HasIndex(d => d.ProviderMessageId);
        });

        modelBuilder.Entity<BrevoLogDelete>(entity =>
        {
            entity.Property(d => d.Address).HasColumnType($"varchar({FieldLimits.UserEmail})");
            entity.Property(d => d.CreatedAt).HasColumnType("timestamp with time zone");
            entity.Property(d => d.NextAttemptAt).HasColumnType("timestamp with time zone");
            entity.HasIndex(d => d.NextAttemptAt);
        });

        modelBuilder.Entity<LedgerWrite>(entity =>
        {
            entity.Property(w => w.DeletionDate).HasColumnType("timestamp with time zone");
            entity.Property(w => w.CreatedAt).HasColumnType("timestamp with time zone");
            entity.Property(w => w.NextAttemptAt).HasColumnType("timestamp with time zone");
            entity.HasIndex(w => w.NextAttemptAt);
        });

        modelBuilder.Entity<Suppression>(entity =>
        {
            entity.HasKey(s => new { s.AddressHash, s.Kind });
            entity.Property(s => s.SuppressedAt).HasColumnType("timestamp with time zone");
        });

        modelBuilder.Entity<Label>(entity =>
        {
            entity.Property(l => l.Name).HasColumnType($"varchar({FieldLimits.LabelName})");
            entity.HasOne<Board>()
                .WithMany()
                .HasForeignKey(l => l.BoardId)
                .OnDelete(DeleteBehavior.Cascade);
            ActorKeys(entity);
        });
    }

    private static readonly string[] PlaceColumns =
    [
        nameof(ActivityEntry.WorkspaceId),
        nameof(ActivityEntry.BoardId),
        nameof(ActivityEntry.ListId),
        nameof(ActivityEntry.CardId),
        nameof(ActivityEntry.FromWorkspaceId),
        nameof(ActivityEntry.FromBoardId),
        nameof(ActivityEntry.FromListId)
    ];

    private const string KindHoldsItsColumns = """
        ("Kind" = 'File'
            AND "Url" IS NULL
            AND "FileName" IS NOT NULL AND "MimeType" IS NOT NULL
            AND "Bytes" IS NOT NULL AND "ObjectKey" IS NOT NULL)
        OR ("Kind" = 'Link'
            AND "Url" IS NOT NULL
            AND "FileName" IS NULL AND "MimeType" IS NULL
            AND "Bytes" IS NULL AND "ObjectKey" IS NULL)
        """;

    private static void ActorKeys<TEntity>(EntityTypeBuilder<TEntity> entity) where TEntity : BaseEntity
    {
        entity.HasOne<User>()
            .WithMany()
            .HasForeignKey(e => e.CreatedBy)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<User>()
            .WithMany()
            .HasForeignKey(e => e.UpdatedBy)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
