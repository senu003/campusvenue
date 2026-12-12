using CampusVenue.Api.Modules.Facilities.Domain;
using CampusVenue.Api.Modules.Facilities.Features.Availability;
using CampusVenue.Api.Modules.Facilities.Features.Recommendations;
using FluentAssertions;
using Xunit;

namespace CampusVenue.Tests;

public class VenueRecommendationScorerTests
{
    private static readonly DateTime BaseStartUtc = new(2026, 12, 20, 4, 30, 0, DateTimeKind.Utc); // 10:00 SLT
    private static readonly DateTime BaseEndUtc = new(2026, 12, 20, 6, 30, 0, DateTimeKind.Utc);   // 12:00 SLT

    private static Venue CreateVenue(
        string code,
        string name,
        int capacity,
        string type = "Departmental",
        bool hasManager = true,
        bool requiresApproval = false,
        int setupMinutes = 15,
        int cleanupMinutes = 15,
        Building? building = null)
    {
        var venueId = Guid.NewGuid();
        var venue = new Venue
        {
            Id = venueId,
            Name = name,
            Code = code,
            Type = type,
            ManagingUnit = "Test Unit",
            Capacity = capacity,
            OperatingHoursStart = new TimeOnly(8, 0),
            OperatingHoursEnd = new TimeOnly(20, 0),
            MinNoticeHours = 24,
            DefaultSetupMinutes = setupMinutes,
            DefaultCleanupMinutes = cleanupMinutes,
            MaxBookingHours = 8,
            RequiresEventApproval = requiresApproval,
            IsActive = true,
            BuildingId = building?.Id,
            Building = building
        };

        if (hasManager)
        {
            venue.Managers.Add(new VenueManager
            {
                VenueId = venueId,
                UserId = Guid.NewGuid(),
                AssignedAtUtc = DateTime.UtcNow
            });
        }

        return venue;
    }

    private static CheckAvailabilityResponse CreateAvailableResult(Venue venue, int? setupOverride = null, int? cleanupOverride = null)
    {
        var setup = setupOverride ?? venue.DefaultSetupMinutes;
        var cleanup = cleanupOverride ?? venue.DefaultCleanupMinutes;
        return new CheckAvailabilityResponse(
            venue.Id,
            venue.Name,
            venue.Code,
            AvailabilityStatus.Available,
            "Venue is available for the requested event window and required setup/cleanup buffers.",
            true,
            BaseStartUtc,
            BaseEndUtc,
            BaseStartUtc.AddMinutes(-setup),
            BaseEndUtc.AddMinutes(cleanup),
            setup,
            cleanup,
            null,
            new CoverageDetailsDto("Test Timetable", "Ref-1", BaseStartUtc.AddDays(-5), BaseStartUtc.AddDays(30), "admin@campus.internal", DateTime.UtcNow)
        );
    }

    private static RecommendationCriteria CreateCriteria(
        int expectedAttendance = 60,
        IReadOnlyList<ResolvedEquipmentRequirement>? requiredEquipment = null,
        IReadOnlyList<ResolvedAccessibilityRequirement>? requiredAccessibility = null,
        Guid? preferredBuildingId = null,
        string? preferredVenueType = null,
        bool includeRejected = true,
        int? maxResults = null)
    {
        return new RecommendationCriteria(
            BaseStartUtc,
            BaseEndUtc,
            expectedAttendance,
            null,
            null,
            requiredEquipment ?? [],
            requiredAccessibility ?? [],
            preferredBuildingId,
            preferredVenueType,
            includeRejected,
            maxResults
        );
    }

    [Fact]
    public void Recommend_RanksRightSizedVenueHigherThanOversizedVenue_WithConsistentScoreBreakdown()
    {
        var smallHall = CreateVenue("FOB-101", "Business Room 101", capacity: 80);
        var largeHall = CreateVenue("JG-HALL", "Main Auditorium", capacity: 600, type: "Central", requiresApproval: true, setupMinutes: 45, cleanupMinutes: 30);

        var candidates = new List<RecommendationCandidate>
        {
            new(largeHall, CreateAvailableResult(largeHall)),
            new(smallHall, CreateAvailableResult(smallHall))
        };

        var result = VenueRecommendationScorer.Recommend(candidates, CreateCriteria(expectedAttendance: 60));

        result.TotalEvaluatedVenues.Should().Be(2);
        result.EligibleCount.Should().Be(2);
        result.RejectedCount.Should().Be(0);
        result.RecommendedVenues.Should().HaveCount(2);

        var top = result.RecommendedVenues[0];
        var second = result.RecommendedVenues[1];

        top.Rank.Should().Be(1);
        top.Venue.Code.Should().Be("FOB-101");
        top.CapacityUtilizationPercent.Should().Be(75.0m);
        top.ScoreBreakdown.Sum(c => c.Score).Should().Be(top.TotalScore);
        top.TotalScore.Should().BeGreaterThan(second.TotalScore);

        second.Rank.Should().Be(2);
        second.Venue.Code.Should().Be("JG-HALL");
        second.CapacityUtilizationPercent.Should().Be(10.0m);
        second.Warnings.Should().Contain(w => w.Contains("Student Welfare", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Recommend_FiltersOutIneligibleVenues_WithExplicitMultiCategoryRejectionReasons()
    {
        var projId = Guid.NewGuid();
        var accId = Guid.NewGuid();
        var projType = new EquipmentType { Id = projId, Name = "4K Projector", Code = "PROJ-4K", IsActive = true };
        var accFeature = new AccessibilityFeature { Id = accId, Name = "Wheelchair Ramp", Code = "ACC-RAMP", IsActive = true };

        var ideal = CreateVenue("IDEAL", "Ideal Seminar Hall", capacity: 100);
        ideal.Equipments.Add(new VenueEquipment { Id = Guid.NewGuid(), VenueId = ideal.Id, EquipmentTypeId = projId, EquipmentType = projType, Quantity = 2 });
        ideal.AccessibilityFeatures.Add(new VenueAccessibilityFeature { Id = Guid.NewGuid(), VenueId = ideal.Id, AccessibilityFeatureId = accId, AccessibilityFeature = accFeature });

        var tooSmallAndMissingAcc = CreateVenue("SMALL", "Tiny Lab", capacity: 30);
        tooSmallAndMissingAcc.Equipments.Add(new VenueEquipment { Id = Guid.NewGuid(), VenueId = tooSmallAndMissingAcc.Id, EquipmentTypeId = projId, EquipmentType = projType, Quantity = 1 });

        var bufferConflictVenue = CreateVenue("BUF", "Buffer Conflict Hall", capacity: 120);
        bufferConflictVenue.Equipments.Add(new VenueEquipment { Id = Guid.NewGuid(), VenueId = bufferConflictVenue.Id, EquipmentTypeId = projId, EquipmentType = projType, Quantity = 2 });
        bufferConflictVenue.AccessibilityFeatures.Add(new VenueAccessibilityFeature { Id = Guid.NewGuid(), VenueId = bufferConflictVenue.Id, AccessibilityFeatureId = accId, AccessibilityFeature = accFeature });

        var bufferConflictAvail = new CheckAvailabilityResponse(
            bufferConflictVenue.Id,
            bufferConflictVenue.Name,
            bufferConflictVenue.Code,
            AvailabilityStatus.Unavailable,
            "Conflict detected with setup buffer: Existing block 'Morning Class' overlaps setup.",
            false,
            BaseStartUtc,
            BaseEndUtc,
            BaseStartUtc.AddMinutes(-30),
            BaseEndUtc.AddMinutes(15),
            30,
            15,
            new ConflictDetailsDto(Guid.NewGuid(), "Morning Class", "Class", BaseStartUtc.AddHours(-2), BaseStartUtc.AddMinutes(-15), true, "SetupBuffer"),
            null
        );

        var unverifiedVenue = CreateVenue("UNVER", "Unverified Hall", capacity: 120);
        unverifiedVenue.Equipments.Add(new VenueEquipment { Id = Guid.NewGuid(), VenueId = unverifiedVenue.Id, EquipmentTypeId = projId, EquipmentType = projType, Quantity = 2 });
        unverifiedVenue.AccessibilityFeatures.Add(new VenueAccessibilityFeature { Id = Guid.NewGuid(), VenueId = unverifiedVenue.Id, AccessibilityFeatureId = accId, AccessibilityFeature = accFeature });

        var unverifiedAvail = new CheckAvailabilityResponse(
            unverifiedVenue.Id,
            unverifiedVenue.Name,
            unverifiedVenue.Code,
            AvailabilityStatus.Unverified,
            "Availability unverified: No verified calendar coverage exists.",
            false,
            BaseStartUtc,
            BaseEndUtc,
            BaseStartUtc.AddMinutes(-15),
            BaseEndUtc.AddMinutes(15),
            15,
            15,
            null,
            null
        );

        var criteria = CreateCriteria(
            expectedAttendance: 80,
            requiredEquipment: [new ResolvedEquipmentRequirement(projId, "4K Projector", "PROJ-4K", MinQuantity: 2)],
            requiredAccessibility: [new ResolvedAccessibilityRequirement(accId, "Wheelchair Ramp", "ACC-RAMP")]
        );

        var result = VenueRecommendationScorer.Recommend(
            [
                new(ideal, CreateAvailableResult(ideal)),
                new(tooSmallAndMissingAcc, CreateAvailableResult(tooSmallAndMissingAcc)),
                new(bufferConflictVenue, bufferConflictAvail),
                new(unverifiedVenue, unverifiedAvail)
            ],
            criteria
        );

        result.EligibleCount.Should().Be(1);
        result.RejectedCount.Should().Be(3);
        result.RecommendedVenues.Should().ContainSingle(r => r.Venue.Code == "IDEAL");

        var smallRejected = result.RejectedVenues.Single(r => r.Venue.Code == "SMALL");
        smallRejected.RejectionReasons.Should().Contain(r => r.Category == RecommendationRejectionCategories.InsufficientCapacity && r.Detail.Contains("short by 50 seats"));
        smallRejected.RejectionReasons.Should().Contain(r => r.Category == RecommendationRejectionCategories.InsufficientEquipmentQuantity && r.Detail.Contains("requires 2, venue has 1"));
        smallRejected.RejectionReasons.Should().Contain(r => r.Category == RecommendationRejectionCategories.MissingAccessibilityFeature && r.Detail.Contains("ACC-RAMP"));

        var bufRejected = result.RejectedVenues.Single(r => r.Venue.Code == "BUF");
        bufRejected.RejectionReasons.Should().ContainSingle(r => r.Category == RecommendationRejectionCategories.BufferConflict);

        var unverRejected = result.RejectedVenues.Single(r => r.Venue.Code == "UNVER");
        unverRejected.RejectionReasons.Should().ContainSingle(r => r.Category == RecommendationRejectionCategories.AvailabilityUnverified);
    }

    [Fact]
    public void Recommend_IgnoresInactiveEquipmentAndAccessibilityAssignments()
    {
        var eqId = Guid.NewGuid();
        var accId = Guid.NewGuid();
        var inactiveEq = new EquipmentType { Id = eqId, Name = "Old Projector", Code = "PROJ-OLD", IsActive = false };
        var inactiveAcc = new AccessibilityFeature { Id = accId, Name = "Old Ramp", Code = "ACC-OLD", IsActive = false };

        var venue = CreateVenue("HALL-1", "Hall One", capacity: 100);
        venue.Equipments.Add(new VenueEquipment { Id = Guid.NewGuid(), VenueId = venue.Id, EquipmentTypeId = eqId, EquipmentType = inactiveEq, Quantity = 3 });
        venue.AccessibilityFeatures.Add(new VenueAccessibilityFeature { Id = Guid.NewGuid(), VenueId = venue.Id, AccessibilityFeatureId = accId, AccessibilityFeature = inactiveAcc });

        var criteria = CreateCriteria(
            expectedAttendance: 50,
            requiredEquipment: [new ResolvedEquipmentRequirement(eqId, "Old Projector", "PROJ-OLD", 1)],
            requiredAccessibility: [new ResolvedAccessibilityRequirement(accId, "Old Ramp", "ACC-OLD")]
        );

        var result = VenueRecommendationScorer.Recommend([new(venue, CreateAvailableResult(venue))], criteria);

        result.EligibleCount.Should().Be(0);
        result.RejectedCount.Should().Be(1);
        result.RejectedVenues[0].RejectionReasons.Should().Contain(r => r.Category == RecommendationRejectionCategories.MissingEquipment);
        result.RejectedVenues[0].RejectionReasons.Should().Contain(r => r.Category == RecommendationRejectionCategories.MissingAccessibilityFeature);
    }

    [Fact]
    public void Recommend_AppliesSurplusEquipmentBonusAndPreferenceMatchingDeterministically()
    {
        var bldPreferred = new Building { Id = Guid.NewGuid(), Name = "Engineering Block", Code = "ENG" };
        var bldOther = new Building { Id = Guid.NewGuid(), Name = "Arts Block", Code = "ART" };

        var micId = Guid.NewGuid();
        var mixerId = Guid.NewGuid();
        var micType = new EquipmentType { Id = micId, Name = "Wireless Mic", Code = "MIC-WL", IsActive = true };
        var mixerType = new EquipmentType { Id = mixerId, Name = "Audio Mixer", Code = "MIX-8", IsActive = true };

        var venuePreferredAndSurplus = CreateVenue("ENG-1", "Engineering Room 1", capacity: 100, building: bldPreferred);
        venuePreferredAndSurplus.Equipments.Add(new VenueEquipment { Id = Guid.NewGuid(), VenueId = venuePreferredAndSurplus.Id, EquipmentTypeId = micId, EquipmentType = micType, Quantity = 4 });
        venuePreferredAndSurplus.Equipments.Add(new VenueEquipment { Id = Guid.NewGuid(), VenueId = venuePreferredAndSurplus.Id, EquipmentTypeId = mixerId, EquipmentType = mixerType, Quantity = 1 });

        var venueExactNoPref = CreateVenue("ART-1", "Arts Room 1", capacity: 100, building: bldOther);
        venueExactNoPref.Equipments.Add(new VenueEquipment { Id = Guid.NewGuid(), VenueId = venueExactNoPref.Id, EquipmentTypeId = micId, EquipmentType = micType, Quantity = 2 });

        var criteria = CreateCriteria(
            expectedAttendance: 80,
            requiredEquipment: [new ResolvedEquipmentRequirement(micId, "Wireless Mic", "MIC-WL", MinQuantity: 2)],
            preferredBuildingId: bldPreferred.Id
        );

        var result = VenueRecommendationScorer.Recommend(
            [
                new(venueExactNoPref, CreateAvailableResult(venueExactNoPref)),
                new(venuePreferredAndSurplus, CreateAvailableResult(venuePreferredAndSurplus))
            ],
            criteria
        );

        result.EligibleCount.Should().Be(2);
        result.RecommendedVenues[0].Venue.Code.Should().Be("ENG-1");
        result.RecommendedVenues[0].PreferredBuildingMatched.Should().BeTrue();
        result.RecommendedVenues[0].TotalScore.Should().BeGreaterThan(result.RecommendedVenues[1].TotalScore);

        // Equipment component must be higher on surplus venue (21.25 vs 15.0)
        var engEquip = result.RecommendedVenues[0].ScoreBreakdown.Single(c => c.Key == "equipment");
        var artEquip = result.RecommendedVenues[1].ScoreBreakdown.Single(c => c.Key == "equipment");
        engEquip.Score.Should().BeGreaterThan(artEquip.Score);
    }

    [Fact]
    public void Recommend_BreaksTiesDeterministicallyAcrossRepeatedExecutions()
    {
        var venueB = CreateVenue("ROOM-B", "Beta Seminar Room", capacity: 100, hasManager: true);
        var venueA = CreateVenue("ROOM-A", "Alpha Seminar Room", capacity: 100, hasManager: true);
        var venueNoMgr = CreateVenue("ROOM-0", "Aardvark Unmanaged Room", capacity: 100, hasManager: false);

        var criteria = CreateCriteria(expectedAttendance: 50);

        var run1 = VenueRecommendationScorer.Recommend(
            [
                new(venueB, CreateAvailableResult(venueB)),
                new(venueNoMgr, CreateAvailableResult(venueNoMgr)),
                new(venueA, CreateAvailableResult(venueA))
            ],
            criteria
        );

        var run2 = VenueRecommendationScorer.Recommend(
            [
                new(venueA, CreateAvailableResult(venueA)),
                new(venueB, CreateAvailableResult(venueB)),
                new(venueNoMgr, CreateAvailableResult(venueNoMgr))
            ],
            criteria
        );

        run1.RecommendedVenues.Select(r => r.Venue.Code).Should().Equal("ROOM-A", "ROOM-B", "ROOM-0");
        run2.RecommendedVenues.Select(r => r.Venue.Code).Should().Equal("ROOM-A", "ROOM-B", "ROOM-0");
        run1.RecommendedVenues[2].Warnings.Should().Contain(w => w.Contains("No venue manager is assigned"));
        run1.RecommendedVenues[2].CanRequestBooking.Should().BeFalse();
    }

    [Fact]
    public void Recommend_RespectsMaxResultsAndIncludeRejectedFlag()
    {
        var v1 = CreateVenue("V1", "Room 1", capacity: 100);
        var v2 = CreateVenue("V2", "Room 2", capacity: 150);
        var v3 = CreateVenue("V3", "Too Small", capacity: 20);

        var criteria = CreateCriteria(expectedAttendance: 80, includeRejected: false, maxResults: 1);

        var result = VenueRecommendationScorer.Recommend(
            [
                new(v2, CreateAvailableResult(v2)),
                new(v3, CreateAvailableResult(v3)),
                new(v1, CreateAvailableResult(v1))
            ],
            criteria
        );

        result.TotalEvaluatedVenues.Should().Be(3);
        result.EligibleCount.Should().Be(2);
        result.RejectedCount.Should().Be(1);
        result.RecommendedVenues.Should().ContainSingle(r => r.Venue.Code == "V1" && r.Rank == 1);
        result.RejectedVenues.Should().BeEmpty();
    }
}
