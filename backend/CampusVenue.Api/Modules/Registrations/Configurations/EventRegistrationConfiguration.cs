using CampusVenue.Api.Modules.Registrations.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CampusVenue.Api.Modules.Registrations.Configurations;

public sealed class EventRegistrationConfiguration : IEntityTypeConfiguration<EventRegistration>
{
    public void Configure(EntityTypeBuilder<EventRegistration> b)
    {
        b.ToTable("event_registrations", t =>
        {
            t.HasCheckConstraint(
                "ck_event_registrations_status",
                "status IN ('Confirmed', 'AwaitingSeatSelection', 'Cancelled')");
            t.HasCheckConstraint(
                "ck_event_registrations_admission_mode",
                "admission_mode_snapshot IN ('GeneralAdmission', 'AssignedSeating')");
            t.HasCheckConstraint(
                "ck_event_registrations_cancellation_consistency",
                "(status = 'Cancelled' AND cancelled_at_utc IS NOT NULL) OR (status <> 'Cancelled' AND cancelled_at_utc IS NULL)");
        });

        b.HasKey(r => r.Id).HasName("pk_event_registrations");
        b.Property(r => r.Id).HasColumnName("id");
        b.Property(r => r.EventId).HasColumnName("event_id").IsRequired();
        b.Property(r => r.ParticipantUserId).HasColumnName("participant_user_id").IsRequired();
        b.Property(r => r.AdmissionModeSnapshot).HasColumnName("admission_mode_snapshot").HasMaxLength(30).IsRequired();
        b.Property(r => r.Status).HasColumnName("status").HasMaxLength(40).IsRequired();
        b.Property(r => r.RegisteredAtUtc).HasColumnName("registered_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        b.Property(r => r.CancelledAtUtc).HasColumnName("cancelled_at_utc").HasColumnType("timestamp with time zone");
        b.Property(r => r.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        b.Property(r => r.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone").IsRequired();

        b.HasOne(r => r.Event)
            .WithMany()
            .HasForeignKey(r => r.EventId)
            .HasConstraintName("fk_event_registrations_events_event_id")
            .OnDelete(DeleteBehavior.Restrict);

        b.HasOne(r => r.ParticipantUser)
            .WithMany()
            .HasForeignKey(r => r.ParticipantUserId)
            .HasConstraintName("fk_event_registrations_users_participant_user_id")
            .OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(r => new { r.EventId, r.ParticipantUserId })
            .IsUnique()
            .HasFilter("status <> 'Cancelled'")
            .HasDatabaseName("ux_event_registrations_event_participant_active");

        b.HasIndex(r => r.ParticipantUserId)
            .HasDatabaseName("ix_event_registrations_participant_user_id");

        b.HasIndex(r => new { r.EventId, r.Status })
            .HasDatabaseName("ix_event_registrations_event_id_status");
    }
}
