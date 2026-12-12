using CampusVenue.Api.Modules.Registrations.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CampusVenue.Api.Modules.Registrations.Configurations;

public sealed class EventRegistrationQuotaConfiguration : IEntityTypeConfiguration<EventRegistrationQuota>
{
    public void Configure(EntityTypeBuilder<EventRegistrationQuota> b)
    {
        b.ToTable("event_registration_quotas", t =>
        {
            t.HasCheckConstraint(
                "ck_event_registration_quotas_max_capacity_positive",
                "max_capacity > 0");
            t.HasCheckConstraint(
                "ck_event_registration_quotas_active_nonnegative",
                "active_count >= 0");
            t.HasCheckConstraint(
                "ck_event_registration_quotas_within_capacity",
                "active_count <= max_capacity");
        });

        b.HasKey(q => q.EventId).HasName("pk_event_registration_quotas");
        b.Property(q => q.EventId).HasColumnName("event_id").ValueGeneratedNever();
        b.Property(q => q.MaxCapacity).HasColumnName("max_capacity").IsRequired();
        b.Property(q => q.ActiveCount).HasColumnName("active_count").HasDefaultValue(0).IsRequired();
        b.Property(q => q.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        b.Property(q => q.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone").IsRequired();

        b.HasOne(q => q.Event)
            .WithOne()
            .HasForeignKey<EventRegistrationQuota>(q => q.EventId)
            .HasConstraintName("fk_event_registration_quotas_events_event_id")
            .OnDelete(DeleteBehavior.Cascade);
    }
}
