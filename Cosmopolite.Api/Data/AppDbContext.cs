using Cosmopolite.Api.Models.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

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
    
    public DbSet<EmailVerificationSession> EmailVerificationSessions => Set<EmailVerificationSession>();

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

            entity.HasIndex(x => x.PublicSlug)
                .IsUnique();

            entity.HasOne(x => x.User)
                .WithOne(x => x.Profile)
                .HasForeignKey<UserProfile>(x => x.UserId);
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
    }
}