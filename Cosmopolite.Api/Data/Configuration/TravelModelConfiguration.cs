using Cosmopolite.Api.Models.Travel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cosmopolite.Api.Data.Configurations;

public static class TravelModelConfiguration
{
    public static void ConfigureTravelModels(
        this ModelBuilder builder)
    {
        ConfigureTrip(builder.Entity<Trip>());
        ConfigureTripCountry(builder.Entity<TripCountry>());
        ConfigurePlace(builder.Entity<Place>());
        ConfigureVisit(builder.Entity<Visit>());
    }

    private static void ConfigureCommon<TEntity>(
        EntityTypeBuilder<TEntity> entity)
        where TEntity : class, ITravelEntity
    {
        entity.HasKey(nameof(ITravelEntity.Id));

        entity.Property<Guid>(nameof(ITravelEntity.Id))
            .ValueGeneratedNever();

        entity.Property<DateTime>(
                nameof(ITravelEntity.CreatedAtUtc))
            .HasColumnType("datetime(6)")
            .IsRequired();

        entity.Property<DateTime>(
                nameof(ITravelEntity.UpdatedAtUtc))
            .HasColumnType("datetime(6)")
            .IsRequired();

        entity.Property<DateTime?>(
                nameof(ITravelEntity.DeletedAtUtc))
            .HasColumnType("datetime(6)");

        entity.Property<long>(
                nameof(ITravelEntity.Version))
            .HasDefaultValue(1L)
            .IsConcurrencyToken()
            .IsRequired();
    }

    private static void ConfigureTrip(
        EntityTypeBuilder<Trip> entity)
    {
        entity.ToTable("Trips", table =>
        {
            table.HasCheckConstraint(
                "CK_Trips_DateRange",
                "StartDate IS NULL OR EndDate IS NULL " +
                "OR EndDate >= StartDate");

            table.HasCheckConstraint(
                "CK_Trips_Status",
                "Status IN ('Planned', 'Completed')");
        });

        ConfigureCommon(entity);

        entity.Property(x => x.Title)
            .HasMaxLength(150)
            .IsRequired();

        entity.Property(x => x.StartDate)
            .HasColumnType("date");

        entity.Property(x => x.EndDate)
            .HasColumnType("date");

        entity.Property(x => x.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        entity.Property(x => x.Note)
            .HasColumnType("text");

        entity.Property(x => x.Emotion)
            .HasMaxLength(30);

        entity.HasIndex(x => new
        {
            x.UserId,
            x.Status,
            x.StartDate
        });

        entity.HasIndex(x => new
        {
            x.UserId,
            x.UpdatedAtUtc
        });

        entity.HasAlternateKey(x => new
        {
            x.Id,
            x.UserId
        });

        entity.HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureTripCountry(
        EntityTypeBuilder<TripCountry> entity)
    {
        entity.ToTable("TripCountries", table =>
        {
            table.HasCheckConstraint(
                "CK_TripCountries_DateRange",
                "ArrivalDate IS NULL OR DepartureDate IS NULL " +
                "OR DepartureDate >= ArrivalDate");
        });

        ConfigureCommon(entity);

        entity.Property(x => x.CountryCode)
            .HasColumnType("char(2)")
            .HasMaxLength(2)
            .IsFixedLength()
            .IsRequired();

        entity.Property(x => x.ArrivalDate)
            .HasColumnType("date");

        entity.Property(x => x.DepartureDate)
            .HasColumnType("date");

        entity.HasIndex(x => new
        {
            x.TripId,
            x.CountryCode
        });

        entity.HasIndex(x => new
        {
            x.CountryCode,
            x.TripId
        });

        entity.HasOne(x => x.Trip)
            .WithMany(x => x.Countries)
            .HasForeignKey(x => x.TripId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigurePlace(
        EntityTypeBuilder<Place> entity)
    {
        entity.ToTable("Places", table =>
        {
            table.HasCheckConstraint(
                "CK_Places_Latitude",
                "Latitude BETWEEN -90 AND 90");

            table.HasCheckConstraint(
                "CK_Places_Longitude",
                "Longitude BETWEEN -180 AND 180");
        });

        ConfigureCommon(entity);

        entity.Property(x => x.Name)
            .HasMaxLength(200)
            .IsRequired();

        entity.Property(x => x.CountryCode)
            .HasColumnType("char(2)")
            .HasMaxLength(2)
            .IsFixedLength()
            .IsRequired();

        entity.Property(x => x.City)
            .HasMaxLength(120);

        entity.Property(x => x.Latitude)
            .HasPrecision(9, 6)
            .IsRequired();

        entity.Property(x => x.Longitude)
            .HasPrecision(9, 6)
            .IsRequired();

        entity.HasIndex(x => new
        {
            x.UserId,
            x.CountryCode,
            x.City
        });

        entity.HasIndex(x => new
        {
            x.UserId,
            x.UpdatedAtUtc
        });

        entity.HasAlternateKey(x => new
        {
            x.Id,
            x.UserId
        });

        entity.HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureVisit(
        EntityTypeBuilder<Visit> entity)
    {
        entity.ToTable("Visits", table =>
        {
            table.HasCheckConstraint(
                "CK_Visits_Rating",
                "Rating IS NULL OR Rating BETWEEN 1 AND 5");
        });

        ConfigureCommon(entity);

        entity.Property(x => x.VisitedAt)
            .HasColumnType("date")
            .IsRequired();

        entity.Property(x => x.Note)
            .HasColumnType("text");

        entity.Property(x => x.Emotion)
            .HasMaxLength(30);

        entity.Property(x => x.Rating)
            .HasColumnType("tinyint unsigned");

        entity.HasIndex(x => new
        {
            x.UserId,
            x.VisitedAt
        });

        entity.HasIndex(x => new
        {
            x.TripId,
            x.VisitedAt
        });

        entity.HasIndex(x => new
        {
            x.PlaceId,
            x.VisitedAt
        });

        entity.HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasOne(x => x.Place)
            .WithMany(x => x.Visits)
            .HasForeignKey(x => new
            {
                x.PlaceId,
                x.UserId
            })
            .HasPrincipalKey(x => new
            {
                x.Id,
                x.UserId
            })
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasOne(x => x.Trip)
            .WithMany(x => x.Visits)
            .HasForeignKey(x => new
            {
                x.TripId,
                x.UserId
            })
            .HasPrincipalKey(x => new
            {
                x.Id,
                x.UserId
            })
            .OnDelete(DeleteBehavior.Restrict);
    }
}