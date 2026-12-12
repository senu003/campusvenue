using CampusVenue.Api.Modules.Events.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CampusVenue.Api.Modules.Events.Configurations;

public sealed class EventConfiguration : IEntityTypeConfiguration<Event>
{
    public void Configure(EntityTypeBuilder<Event> b)
    {
        b.ToTable("events", t =>
        {
            t.HasCheckConstraint(
                "ck_events_status",
                "status IN ('Draft', 'Published')");
            t.HasCheckConstraint(
                "ck_events_admission_mode",
                "admission_mode IN ('GeneralAdmission', 'AssignedSeating', 'Open')");
            t.HasCheckConstraint(
                "ck_events_registration_window",
                "(registration_opens_at_utc IS NULL AND registration_closes_at_utc IS NULL) " +
                "OR (registration_opens_at_utc IS NOT NULL AND registration_closes_at_utc IS NOT NULL AND registration_closes_at_utc > registration_opens_at_utc)");
            t.HasCheckConstraint(
                "ck_events_registration_capacity_positive",
                "max_registration_capacity IS NULL OR max_registration_capacity > 0");
            t.HasCheckConstraint(
                "ck_events_admission_mode_config",
                "(admission_mode = 'Open' AND max_registration_capacity IS NULL AND registration_opens_at_utc IS NULL AND registration_closes_at_utc IS NULL) " +
                "OR (admission_mode IN ('GeneralAdmission', 'AssignedSeating') AND max_registration_capacity IS NOT NULL AND max_registration_capacity > 0 AND registration_opens_at_utc IS NOT NULL AND registration_closes_at_utc IS NOT NULL)");
            t.HasCheckConstraint(
                "ck_events_category",
                "category IN ('Academic', 'Conference', 'Workshop', 'Seminar', 'Cultural', 'StudentClub', 'Sports', 'General')");
            t.HasCheckConstraint(
                "ck_events_banner_consistency",
                "(banner_storage_key IS NULL AND banner_original_file_name IS NULL AND banner_content_type IS NULL AND banner_size_bytes IS NULL AND banner_width IS NULL AND banner_height IS NULL) " +
                "OR (banner_storage_key IS NOT NULL AND banner_original_file_name IS NOT NULL AND banner_content_type IS NOT NULL AND banner_size_bytes > 0 AND banner_width > 0 AND banner_height > 0)");
        });

        b.HasKey(e => e.Id).HasName("pk_events");
        b.Property(e => e.Id).HasColumnName("id");
        b.Property(e => e.CoordinatorId).HasColumnName("coordinator_id").IsRequired();
        b.Property(e => e.CreatedByUserId).HasColumnName("created_by_user_id").IsRequired();
        b.Property(e => e.Title).HasColumnName("title").HasMaxLength(200).IsRequired();
        b.Property(e => e.Description).HasColumnName("description").HasMaxLength(4000);
        b.Property(e => e.Category).HasColumnName("category").HasMaxLength(50).HasDefaultValue(EventCategory.General).IsRequired();
        b.Property(e => e.OrganizingUnit).HasColumnName("organizing_unit").HasMaxLength(200);
        b.Property(e => e.Status).HasColumnName("status").HasMaxLength(30).HasDefaultValue(EventStatus.Draft).IsRequired();
        b.Property(e => e.AdmissionMode).HasColumnName("admission_mode").HasMaxLength(30).HasDefaultValue(EventAdmissionMode.Open).IsRequired();
        b.Property(e => e.RegistrationOpensAtUtc).HasColumnName("registration_opens_at_utc").HasColumnType("timestamp with time zone");
        b.Property(e => e.RegistrationClosesAtUtc).HasColumnName("registration_closes_at_utc").HasColumnType("timestamp with time zone");
        b.Property(e => e.MaxRegistrationCapacity).HasColumnName("max_registration_capacity");
        b.Property(e => e.BannerStorageKey).HasColumnName("banner_storage_key").HasMaxLength(260);
        b.Property(e => e.BannerOriginalFileName).HasColumnName("banner_original_file_name").HasMaxLength(255);
        b.Property(e => e.BannerContentType).HasColumnName("banner_content_type").HasMaxLength(100);
        b.Property(e => e.BannerSizeBytes).HasColumnName("banner_size_bytes");
        b.Property(e => e.BannerWidth).HasColumnName("banner_width");
        b.Property(e => e.BannerHeight).HasColumnName("banner_height");
        b.Property(e => e.BannerAltText).HasColumnName("banner_alt_text").HasMaxLength(300);
        b.Property(e => e.PublishedAtUtc).HasColumnName("published_at_utc").HasColumnType("timestamp with time zone");
        b.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        b.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone").IsRequired();

        b.HasOne(e => e.Coordinator)
            .WithMany()
            .HasForeignKey(e => e.CoordinatorId)
            .HasConstraintName("fk_events_users_coordinator_id")
            .OnDelete(DeleteBehavior.Restrict);

        b.HasOne(e => e.CreatedByUser)
            .WithMany()
            .HasForeignKey(e => e.CreatedByUserId)
            .HasConstraintName("fk_events_users_created_by_user_id")
            .OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(e => e.CoordinatorId).HasDatabaseName("ix_events_coordinator_id");
        b.HasIndex(e => e.CreatedByUserId).HasDatabaseName("ix_events_created_by_user_id");
        b.HasIndex(e => new { e.Status, e.PublishedAtUtc }).HasDatabaseName("ix_events_status_published_at_utc");
        b.HasIndex(e => e.Category).HasDatabaseName("ix_events_category");
        b.HasIndex(e => e.BannerStorageKey)
            .IsUnique()
            .HasFilter("banner_storage_key IS NOT NULL")
            .HasDatabaseName("ux_events_banner_storage_key");
    }
}
