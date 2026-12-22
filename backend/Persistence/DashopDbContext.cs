using Dashop.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Dashop.Api.Persistence;

public class DashopDbContext(DbContextOptions<DashopDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<UserSegment> UserSegments => Set<UserSegment>();
    public DbSet<Station> Stations => Set<Station>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<DatabaseInitialization> DatabaseInitializations => Set<DatabaseInitialization>();

    public static readonly ServerVersion ServerVersion = new MySqlServerVersion(new Version(8, 4, 0));

    public static DbContextOptions<DashopDbContext> CreateOptions(string connectionString) =>
        new DbContextOptionsBuilder<DashopDbContext>()
            .UseMySql(connectionString, ServerVersion)
            .Options;

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>()
            .HaveColumnType("datetime(6)")
            .HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateTime?>()
            .HaveColumnType("datetime(6)")
            .HaveConversion<UtcNullableDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasCharSet("utf8mb4");
        modelBuilder.UseCollation("utf8mb4_0900_ai_ci");

        modelBuilder.Entity<User>(entity =>
        {
            entity.ToTable("users");
            entity.HasKey(user => user.Id);
            entity.Property(user => user.Id).HasColumnName("id").HasMaxLength(64);
            entity.Property(user => user.Username).HasColumnName("username").HasMaxLength(256);
            entity.Property(user => user.FirstName).HasColumnName("first_name").HasMaxLength(256);
            entity.Property(user => user.LastName).HasColumnName("last_name").HasMaxLength(256);
            entity.Property(user => user.Email).HasColumnName("email").HasMaxLength(256);
            entity.Property(user => user.PasswordHash).HasColumnName("password_hash").HasMaxLength(512);
            entity.HasIndex(user => user.Username).IsUnique().HasDatabaseName("ux_users_username");
            entity.HasIndex(user => user.Email).IsUnique().HasDatabaseName("ux_users_email");
            entity.HasMany(user => user.Roles)
                .WithOne(role => role.User)
                .HasForeignKey(role => role.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasMany(user => user.Segments)
                .WithOne(segment => segment.User)
                .HasForeignKey(segment => segment.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserRole>(entity =>
        {
            entity.ToTable("user_roles");
            entity.HasKey(role => new { role.UserId, role.RoleName });
            entity.Property(role => role.UserId).HasColumnName("user_id").HasMaxLength(64);
            entity.Property(role => role.RoleName).HasColumnName("role_name").HasMaxLength(128);
            entity.Property(role => role.SortOrder).HasColumnName("sort_order");
        });

        modelBuilder.Entity<UserSegment>(entity =>
        {
            entity.ToTable("user_segments");
            entity.HasKey(segment => new { segment.UserId, segment.SegmentName });
            entity.Property(segment => segment.UserId).HasColumnName("user_id").HasMaxLength(64);
            entity.Property(segment => segment.SegmentName).HasColumnName("segment_name").HasMaxLength(128);
            entity.Property(segment => segment.SortOrder).HasColumnName("sort_order");
        });

        modelBuilder.Entity<Station>(entity =>
        {
            entity.ToTable("stations", table =>
            {
                table.HasCheckConstraint(
                    "ck_stations_status",
                    "`status` IN ('Blocked', 'TemporarilyReleased')");
            });
            entity.HasKey(station => station.Id);
            entity.Property(station => station.Id).HasColumnName("id").HasMaxLength(64);
            entity.Property(station => station.Mac).HasColumnName("mac").HasMaxLength(64);
            entity.Property(station => station.Ip).HasColumnName("ip").HasMaxLength(64);
            entity.Property(station => station.SwitchDetails).HasColumnName("switch_details").HasMaxLength(256);
            entity.Property(station => station.OperatingSystem).HasColumnName("operating_system").HasMaxLength(128);
            entity.Property(station => station.Faculty).HasColumnName("faculty").HasMaxLength(128);
            entity.Property(station => station.BlockType).HasColumnName("block_type").HasMaxLength(128);
            entity.Property(station => station.Status).HasColumnName("status").HasMaxLength(32);
            entity.Property(station => station.ReleasedUntil).HasColumnName("released_until");
            entity.HasIndex(station => station.Status).HasDatabaseName("ix_stations_status");
            entity.HasIndex(station => station.ReleasedUntil).HasDatabaseName("ix_stations_released_until");
        });

        modelBuilder.Entity<Message>(entity =>
        {
            entity.ToTable("messages");
            entity.HasKey(message => message.Id);
            entity.Property(message => message.Id).HasColumnName("id").HasMaxLength(64);
            entity.Property(message => message.Type).HasColumnName("type").HasMaxLength(64);
            entity.Property(message => message.Text).HasColumnName("text").HasColumnType("text");
            entity.Property(message => message.CreatedAt).HasColumnName("created_at");
            entity.HasIndex(message => message.CreatedAt).HasDatabaseName("ix_messages_created_at");
        });

        modelBuilder.Entity<DatabaseInitialization>(entity =>
        {
            entity.ToTable("database_initialization");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Id).HasColumnName("id").HasMaxLength(32);
            entity.Property(row => row.CompletedAt).HasColumnName("completed_at");
        });
    }
}

public sealed class DashopDesignTimeDbContextFactory : IDesignTimeDbContextFactory<DashopDbContext>
{
    public DashopDbContext CreateDbContext(string[] args)
    {
        var connectionString = "Server=127.0.0.1;Port=3307;Database=dashop;User=dashop;Password=dashop-local";
        return new DashopDbContext(DashopDbContext.CreateOptions(connectionString));
    }
}
