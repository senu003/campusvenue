using CampusVenue.Api.Modules.Registrations.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CampusVenue.Api.Modules.Registrations.Configurations;

public sealed class EventTicketConfiguration : IEntityTypeConfiguration<EventTicket>
{
    public void Configure(EntityTypeBuilder<EventTicket> b)
    {
        b.ToTable("event_tickets", t =>
        {
            t.HasCheckConstraint(
                "ck_event_tickets_status",
                "status IN ('Valid', 'Revoked')");
            t.HasCheckConstraint(
                "ck_event_tickets_revocation_consistency",
                "(status = 'Revoked' AND revoked_at_utc IS NOT NULL) OR (status = 'Valid' AND revoked_at_utc IS NULL)");
        });

        b.HasKey(t => t.Id).HasName("pk_event_tickets");
        b.Property(t => t.Id).HasColumnName("id");
        b.Property(t => t.RegistrationId).HasColumnName("registration_id").IsRequired();
        b.Property(t => t.EventId).HasColumnName("event_id").IsRequired();
        b.Property(t => t.OwnerUserId).HasColumnName("owner_user_id").IsRequired();
        b.Property(t => t.TicketReference).HasColumnName("ticket_reference").HasMaxLength(40).IsRequired();
        b.Property(t => t.QrNonce).HasColumnName("qr_nonce").HasMaxLength(64).IsRequired();
        b.Property(t => t.Status).HasColumnName("status").HasMaxLength(30).HasDefaultValue(TicketStatus.Valid).IsRequired();
        b.Property(t => t.IssuedAtUtc).HasColumnName("issued_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        b.Property(t => t.RevokedAtUtc).HasColumnName("revoked_at_utc").HasColumnType("timestamp with time zone");
        b.Property(t => t.RevocationReason).HasColumnName("revocation_reason").HasMaxLength(200);
        b.Property(t => t.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        b.Property(t => t.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone").IsRequired();

        b.HasOne(t => t.Registration)
            .WithOne(r => r.Ticket)
            .HasForeignKey<EventTicket>(t => t.RegistrationId)
            .HasConstraintName("fk_event_tickets_event_registrations_registration_id")
            .OnDelete(DeleteBehavior.Cascade);

        b.HasOne(t => t.Event)
            .WithMany()
            .HasForeignKey(t => t.EventId)
            .HasConstraintName("fk_event_tickets_events_event_id")
            .OnDelete(DeleteBehavior.Restrict);

        b.HasOne(t => t.OwnerUser)
            .WithMany()
            .HasForeignKey(t => t.OwnerUserId)
            .HasConstraintName("fk_event_tickets_users_owner_user_id")
            .OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(t => t.RegistrationId)
            .IsUnique()
            .HasDatabaseName("ux_event_tickets_registration_id");

        b.HasIndex(t => t.TicketReference)
            .IsUnique()
            .HasDatabaseName("ux_event_tickets_ticket_reference");

        b.HasIndex(t => t.OwnerUserId)
            .HasDatabaseName("ix_event_tickets_owner_user_id");

        b.HasIndex(t => new { t.EventId, t.Status })
            .HasDatabaseName("ix_event_tickets_event_id_status");
    }
}
