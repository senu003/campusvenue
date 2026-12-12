using CampusVenue.Api.Modules.Events.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CampusVenue.Api.Modules.Events.Configurations;

public sealed class EventReservationConfiguration : IEntityTypeConfiguration<EventReservation>
{
    public void Configure(EntityTypeBuilder<EventReservation> b)
    {
        b.ToTable("event_reservations");

        b.HasKey(er => er.Id).HasName("pk_event_reservations");
        b.Property(er => er.Id).HasColumnName("id");
        b.Property(er => er.EventId).HasColumnName("event_id").IsRequired();
        b.Property(er => er.ConfirmedReservationId).HasColumnName("confirmed_reservation_id").IsRequired();
        b.Property(er => er.AttachedAtUtc).HasColumnName("attached_at_utc").HasColumnType("timestamp with time zone").IsRequired();

        b.HasAlternateKey(er => new { er.EventId, er.ConfirmedReservationId })
            .HasName("ux_event_reservations_event_reservation");

        b.HasOne(er => er.Event)
            .WithMany(e => e.Reservations)
            .HasForeignKey(er => er.EventId)
            .HasConstraintName("fk_event_reservations_events_event_id")
            .OnDelete(DeleteBehavior.Cascade);

        b.HasOne(er => er.ConfirmedReservation)
            .WithMany()
            .HasForeignKey(er => er.ConfirmedReservationId)
            .HasConstraintName("fk_event_reservations_confirmed_reservations_confirmed_reservation_id")
            .OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(er => er.ConfirmedReservationId)
            .IsUnique()
            .HasDatabaseName("ux_event_reservations_confirmed_reservation_id");
    }
}
