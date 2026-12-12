using CampusVenue.Api.Modules.Events.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CampusVenue.Api.Modules.Events.Configurations;

public sealed class EventSessionConfiguration : IEntityTypeConfiguration<EventSession>
{
    public void Configure(EntityTypeBuilder<EventSession> b)
    {
        b.ToTable("event_sessions", t =>
        {
            t.HasCheckConstraint(
                "ck_event_sessions_dates",
                "end_utc > start_utc");
            t.HasCheckConstraint(
                "ck_event_sessions_range_bounds",
                "lower(session_range) = start_utc AND upper(session_range) = end_utc AND lower_inc(session_range) AND NOT upper_inc(session_range)");
        });

        b.HasKey(s => s.Id).HasName("pk_event_sessions");
        b.Property(s => s.Id).HasColumnName("id");
        b.Property(s => s.EventId).HasColumnName("event_id").IsRequired();
        b.Property(s => s.ConfirmedReservationId).HasColumnName("confirmed_reservation_id").IsRequired();
        b.Property(s => s.Title).HasColumnName("title").HasMaxLength(200).IsRequired();
        b.Property(s => s.Description).HasColumnName("description").HasMaxLength(2000);
        b.Property(s => s.StartUtc).HasColumnName("start_utc").HasColumnType("timestamp with time zone").IsRequired();
        b.Property(s => s.EndUtc).HasColumnName("end_utc").HasColumnType("timestamp with time zone").IsRequired();
        b.Property(s => s.SessionRange).HasColumnName("session_range").HasColumnType("tstzrange").IsRequired();
        b.Property(s => s.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        b.Property(s => s.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone").IsRequired();

        b.HasOne(s => s.Event)
            .WithMany(e => e.Sessions)
            .HasForeignKey(s => s.EventId)
            .HasConstraintName("fk_event_sessions_events_event_id")
            .OnDelete(DeleteBehavior.NoAction);

        b.HasOne(s => s.ConfirmedReservation)
            .WithMany()
            .HasForeignKey(s => s.ConfirmedReservationId)
            .HasConstraintName("fk_event_sessions_confirmed_reservations_confirmed_reservation_id")
            .OnDelete(DeleteBehavior.Restrict);

        b.HasOne(s => s.EventReservation)
            .WithMany(er => er.Sessions)
            .HasForeignKey(s => new { s.EventId, s.ConfirmedReservationId })
            .HasPrincipalKey(er => new { er.EventId, er.ConfirmedReservationId })
            .HasConstraintName("fk_event_sessions_event_reservations_event_id_confirmed_reservation_id")
            .OnDelete(DeleteBehavior.Cascade);

        b.HasIndex(s => new { s.EventId, s.ConfirmedReservationId })
            .HasDatabaseName("ix_event_sessions_event_id_confirmed_reservation_id");
        b.HasIndex(s => new { s.EventId, s.StartUtc, s.EndUtc })
            .HasDatabaseName("ix_event_sessions_event_id_start_utc");
        b.HasIndex(s => s.ConfirmedReservationId)
            .HasDatabaseName("ix_event_sessions_confirmed_reservation_id");
        b.HasIndex(s => new { s.StartUtc, s.EndUtc })
            .HasDatabaseName("ix_event_sessions_start_utc_end_utc");
    }
}
