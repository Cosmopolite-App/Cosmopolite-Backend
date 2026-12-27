using Cosmopolite.Api.Models.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Cosmopolite.Api.Models.Travel;
using Cosmopolite.Api.Data.Configurations;

namespace Cosmopolite.Api.Data;

public class AppDbContext
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public DbSet<UserProfile> UserProfiles => Set<UserProfile>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    
    public DbSet<UserSession> UserSessions => Set<UserSession>();
    
    public DbSet<EmailVerificationSession> EmailVerificationSessions => Set<EmailVerificationSession>();

    public DbSet<RegistrationRecoveryToken> RegistrationRecoveryTokens => Set<RegistrationRecoveryToken>();

    // Travel

    public DbSet<Trip> Trips => Set<Trip>();

    public DbSet<TripCountry> TripCountries => Set<TripCountry>();

    public DbSet<Place> Places => Set<Place>();

    public DbSet<Visit> Visits => Set<Visit>();
    
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // UserProfiles
        builder.Entity<UserProfile>(entity =>
        {
            entity.HasKey(x => x.UserId);

            entity.Property(x => x.DisplayName)
                .IsRequired()
                .HasMaxLength(80);

            entity.Property(x => x.PublicSlug)
                .HasMaxLength(60);

            entity.Property(x => x.CountryOfOriginCode)
                .HasMaxLength(2)
                .IsUnicode(false);

            entity.HasIndex(x => x.PublicSlug)
                .IsUnique();

            entity.HasOne(x => x.User)
                .WithOne(x => x.Profile)
                .HasForeignKey<UserProfile>(x => x.UserId);
        });

        builder.Entity<UserSession>(entity =>
        {
            entity.ToTable("UserSessions");

            entity.HasKey(x => x.Id);

            entity.Property(x => x.DeviceName)
                .IsRequired()
                .HasMaxLength(120);
            
            entity.Property(x => x.Platform)
                .IsRequired()
                .HasMaxLength(120);
            
            entity.Property(x => x.OperatingSystem)
                .HasMaxLength(120);

            entity.Property(x => x.AppVersion)
                .HasMaxLength(32);

            entity.HasIndex(x => new
            {
                x.UserId,
                x.RevokedAtUtc,
                x.ExpiresAtUtc
            });

            entity.HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        
        // RefreshTokens
        builder.Entity<RefreshToken>(entity =>
        {
            entity.HasKey(x => x.Id);

            entity.Property(x => x.TokenHash)
                .IsRequired()
                .HasMaxLength(64)
                .IsFixedLength();

            entity.HasIndex(x => x.TokenHash)
                .IsUnique();

            entity.HasIndex(x => new
            {
                x.UserId,
                x.ExpiresAtUtc
            });

            entity.HasIndex(x => x.TokenFamilyId);

            entity.HasOne(x => x.User)
                .WithMany(x => x.RefreshTokens)
                .HasForeignKey(x => x.UserId);
        });

        builder.Entity<EmailVerificationSession>(entity =>
        {
            entity.ToTable("EmailVerificationSessions");
            
            entity.HasKey(x => x.Id);

            entity.Property(x => x.TokenHash)
                .IsRequired()
                .HasMaxLength(64)
                .IsFixedLength();
            
            entity.HasIndex(x => x.TokenHash)
                .IsUnique();

            entity.HasIndex(x => new
            {
                x.UserId,
                x.RevokedAtUtc,
                x.ExpiresAtUtc
            });
            
            entity.HasOne(x => x.User)
                .WithMany(x => x.EmailVerificationSessions)
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<RegistrationRecoveryToken>(entity =>
        {
            entity.ToTable("RegistrationRecoveryTokens");

            entity.HasKey(x => x.Id);

            entity.Property(x => x.TokenHash)
                .IsRequired()
                .HasMaxLength(64)
                .IsFixedLength();

            entity.HasIndex(x => x.TokenHash)
                .IsUnique();

            entity.HasIndex(x => new
            {
                x.UserId,
                x.RevokedAtUtc,
                x.ExpiresAtUtc
            });

            entity.HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        
        // Logins
        builder.Entity<IdentityUserLogin<Guid>>(entity =>
        {
            entity.Property(x => x.LoginProvider)
                .HasMaxLength(128);

            entity.Property(x => x.ProviderKey)
                .HasMaxLength(256);

            entity.Property(x => x.ProviderDisplayName)
                .HasMaxLength(256);
        });
        
        builder.ConfigureTravelModels();
    }
    
    public override int SaveChanges(
        bool acceptAllChangesOnSuccess)
    {
        UpdateTravelMetadata();

        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        UpdateTravelMetadata();

        return base.SaveChangesAsync(
            acceptAllChangesOnSuccess,
            cancellationToken);
    }

    private void UpdateTravelMetadata()
    {
        var now = DateTime.UtcNow;

        foreach (var entry in ChangeTracker.Entries<ITravelEntity>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                {
                    entry.Entity.CreatedAtUtc = now;
                    entry.Entity.UpdatedAtUtc = now;
                    entry.Entity.Version = 1;

                    break;
                }

                case EntityState.Modified:
                {
                    entry.Property(x => x.CreatedAtUtc)
                        .IsModified = false;

                    entry.Entity.UpdatedAtUtc = now;

                    var versionProperty =
                        entry.Property(x => x.Version);

                    entry.Entity.Version =
                        versionProperty.OriginalValue + 1;

                    break;
                }
            }
        }
    }
}