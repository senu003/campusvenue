using CampusVenue.Api.Modules.Events.Domain;
using CampusVenue.Api.Modules.Events.Services;
using CampusVenue.Api.Modules.Reservations.Domain;
using CampusVenue.Api.Modules.Reservations.Services;
using FluentAssertions;
using Xunit;

namespace CampusVenue.Tests;

public class EventValidationTests
{
    private static ConfirmedReservationDescriptor CreateReservation(
        DateTime? startUtc = null,
        DateTime? endUtc = null)
    {
        var start = startUtc ?? new DateTime(2026, 12, 20, 4, 0, 0, DateTimeKind.Utc);
        var end = endUtc ?? new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);

        return new ConfirmedReservationDescriptor(
            ConfirmedReservationId: Guid.NewGuid(),
            BookingRequestId: Guid.NewGuid(),
            ReservationReference: "RES-20261220-TEST01",
            VenueId: Guid.NewGuid(),
            VenueName: "Civil Auditorium",
            VenueCode: "JG-HALL",
            VenueIsActive: true,
            VenueCapacity: 600,
            BuildingId: null,
            BuildingName: null,
            BuildingCode: null,
            RequesterId: Guid.NewGuid(),
            RequesterEmail: "coord@campus.internal",
            RequesterName: "coord@campus.internal",
            EventTitle: "Annual Robotics Symposium",
            Description: null,
            ExpectedAttendance: 200,
            EventStartUtc: start,
            EventEndUtc: end,
            SetupMinutes: 45,
            CleanupMinutes: 30,
            BookingStatus: BookingRequestStatus.Confirmed,
            ConfirmedAtUtc: DateTime.UtcNow
        );
    }

    [Fact]
    public void ValidateEventFields_NormalizesEmptyCategoryToGeneral_AndRejectsInvalidValues()
    {
        var (valid, err1) = EventValidationHelper.ValidateEventFields(
            "  AI & Robotics Summit  ",
            "  Full day conference  ",
            null,
            "  Engineering Faculty  ");

        err1.Should().BeNull();
        valid.Should().NotBeNull();
        valid!.Title.Should().Be("AI & Robotics Summit");
        valid.Description.Should().Be("Full day conference");
        valid.Category.Should().Be(EventCategory.General);
        valid.OrganizingUnit.Should().Be("Engineering Faculty");

        var (missingTitle, err2) = EventValidationHelper.ValidateEventFields("   ", null, "Conference", null);
        missingTitle.Should().BeNull();
        err2.Should().Contain("title is required");

        var (badCategory, err3) = EventValidationHelper.ValidateEventFields("Summit", null, "InvalidCat", null);
        badCategory.Should().BeNull();
        err3.Should().Contain("Invalid event category");
    }

    [Fact]
    public void ValidateSessionAgainstReservation_RejectsSetupOrCleanupBufferSpillover()
    {
        var reservation = CreateReservation(
            new DateTime(2026, 12, 20, 4, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 20, 8, 0, 0, DateTimeKind.Utc));

        // Starts 15 minutes early (inside the 45-minute setup buffer!)
        var (earlyVal, earlyErr, earlyConflict) = EventValidationHelper.ValidateSessionAgainstReservation(
            "Early Setup Keynote",
            null,
            new DateTime(2026, 12, 20, 3, 45, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 20, 5, 0, 0, DateTimeKind.Utc),
            reservation,
            []);

        earlyVal.Should().BeNull();
        earlyConflict.Should().BeFalse();
        earlyErr.Should().Contain("outside confirmed reservation");

        // Ends 15 minutes late (inside the 30-minute cleanup buffer!)
        var (lateVal, lateErr, lateConflict) = EventValidationHelper.ValidateSessionAgainstReservation(
            "Late Closing",
            null,
            new DateTime(2026, 12, 20, 7, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 20, 8, 15, 0, DateTimeKind.Utc),
            reservation,
            []);

        lateVal.Should().BeNull();
        lateConflict.Should().BeFalse();
        lateErr.Should().Contain("outside confirmed reservation");
    }

    [Fact]
    public void ValidateSessionAgainstReservation_AllowsAdjacentSessions_AndRejectsOverlap()
    {
        var reservation = CreateReservation(
            new DateTime(2026, 12, 20, 4, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc));

        var session1Id = Guid.NewGuid();
        var existing = new List<(Guid, string, DateTime, DateTime)>
        {
            (session1Id, "Morning Keynote", new DateTime(2026, 12, 20, 4, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 20, 6, 0, 0, DateTimeKind.Utc))
        };

        // Adjacent session starting exactly at 06:00 UTC succeeds
        var (adjVal, adjErr, adjConflict) = EventValidationHelper.ValidateSessionAgainstReservation(
            "Workshop",
            null,
            new DateTime(2026, 12, 20, 6, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 20, 8, 0, 0, DateTimeKind.Utc),
            reservation,
            existing);

        adjErr.Should().BeNull();
        adjConflict.Should().BeFalse();
        adjVal.Should().NotBeNull();

        // Overlapping session (05:30 - 07:00 UTC) triggers conflict
        var (ovVal, ovErr, ovConflict) = EventValidationHelper.ValidateSessionAgainstReservation(
            "Overlapping Panel",
            null,
            new DateTime(2026, 12, 20, 5, 30, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 20, 7, 0, 0, DateTimeKind.Utc),
            reservation,
            existing);

        ovVal.Should().BeNull();
        ovConflict.Should().BeTrue();
        ovErr.Should().Contain("overlaps existing session");

        // Updating session1 in place (excluding session1Id) succeeds
        var (updVal, updErr, updConflict) = EventValidationHelper.ValidateSessionAgainstReservation(
            "Extended Keynote",
            null,
            new DateTime(2026, 12, 20, 4, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 20, 6, 30, 0, DateTimeKind.Utc),
            reservation,
            existing,
            excludeSessionId: session1Id);

        updErr.Should().BeNull();
        updConflict.Should().BeFalse();
        updVal.Should().NotBeNull();
    }
}
