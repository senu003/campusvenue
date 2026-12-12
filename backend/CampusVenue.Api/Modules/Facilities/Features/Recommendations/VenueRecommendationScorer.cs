using CampusVenue.Api.Modules.Facilities.Domain;
using CampusVenue.Api.Modules.Facilities.Features.Availability;
using CampusVenue.Api.Modules.Facilities.Features.Venues;

namespace CampusVenue.Api.Modules.Facilities.Features.Recommendations;

public sealed record ResolvedEquipmentRequirement(
    Guid EquipmentTypeId,
    string Name,
    string Code,
    int MinQuantity
);

public sealed record ResolvedAccessibilityRequirement(
    Guid AccessibilityFeatureId,
    string Name,
    string Code
);

public sealed record RecommendationCriteria(
    DateTime EventStartUtc,
    DateTime EventEndUtc,
    int ExpectedAttendance,
    int? RequestedSetupMinutes,
    int? RequestedCleanupMinutes,
    IReadOnlyList<ResolvedEquipmentRequirement> RequiredEquipment,
    IReadOnlyList<ResolvedAccessibilityRequirement> RequiredAccessibilityFeatures,
    Guid? PreferredBuildingId,
    string? PreferredVenueType,
    bool IncludeRejected = true,
    int? MaxResults = null
);

public sealed record RecommendationCandidate(
    Venue Venue,
    CheckAvailabilityResponse Availability,
    VenueDto? VenueDto = null,
    bool CanRequestBooking = true
);

/// <summary>
/// Pure deterministic, rule-based venue filtering, scoring, explanation, and ranking engine.
/// Produces repeatable 0-100 scores and structured rationales without AI or invented geographic proximity.
/// </summary>
public static class VenueRecommendationScorer
{
    public const decimal MaxCapacityScore = 40m;
    public const decimal MaxEquipmentScore = 25m;
    public const decimal MaxAccessibilityScore = 15m;
    public const decimal MaxScheduleScore = 10m;
    public const decimal MaxReadinessAndPreferenceScore = 10m;
    public const decimal MaxTotalScore = 100m;

    private static readonly TimeSpan SriLankaOffset = TimeSpan.FromHours(5.5);

    public static RecommendVenuesResponse Recommend(
        IReadOnlyList<RecommendationCandidate> candidates,
        RecommendationCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(criteria);

        if (criteria.ExpectedAttendance <= 0)
        {
            throw new ArgumentException("Expected attendance must be greater than zero.", nameof(criteria));
        }

        if (criteria.EventEndUtc <= criteria.EventStartUtc)
        {
            throw new ArgumentException("Event end time must be strictly after event start time.", nameof(criteria));
        }

        if (criteria.MaxResults is <= 0)
        {
            throw new ArgumentException("MaxResults must be greater than zero when specified.", nameof(criteria));
        }

        var eligibleResults = new List<RecommendedVenueDto>();
        var rejectedResults = new List<RejectedVenueDto>();

        foreach (var candidate in candidates)
        {
            var venue = candidate.Venue;
            var availability = candidate.Availability;
            var venueDto = candidate.VenueDto ?? VenueMappingHelpers.MapToVenueDto(venue);

            var rejectionReasons = new List<VenueRejectionReasonDto>();

            // 1. Capacity Check
            if (venue.Capacity < criteria.ExpectedAttendance)
            {
                var deficit = criteria.ExpectedAttendance - venue.Capacity;
                rejectionReasons.Add(new VenueRejectionReasonDto(
                    RecommendationRejectionCategories.InsufficientCapacity,
                    "Insufficient Capacity",
                    $"Venue capacity ({venue.Capacity}) is below expected attendance ({criteria.ExpectedAttendance}; short by {deficit} seat{(deficit == 1 ? "" : "s")})."
                ));
            }

            // 2. Availability Check (directly reusing AvailabilityService outcome)
            if (!availability.IsAvailable || !string.Equals(availability.Status, AvailabilityStatus.Available, StringComparison.Ordinal))
            {
                if (string.Equals(availability.Status, AvailabilityStatus.Unverified, StringComparison.Ordinal))
                {
                    rejectionReasons.Add(new VenueRejectionReasonDto(
                        RecommendationRejectionCategories.AvailabilityUnverified,
                        "Availability Unverified",
                        availability.Reason
                    ));
                }
                else if (availability.ConflictDetails?.IsBufferConflictOnly == true)
                {
                    rejectionReasons.Add(new VenueRejectionReasonDto(
                        RecommendationRejectionCategories.BufferConflict,
                        "Setup / Cleanup Buffer Conflict",
                        availability.Reason
                    ));
                }
                else
                {
                    rejectionReasons.Add(new VenueRejectionReasonDto(
                        RecommendationRejectionCategories.SlotUnavailable,
                        "Schedule Unavailable",
                        availability.Reason
                    ));
                }
            }

            // 3. Equipment Matching
            var activeEquipments = (venue.Equipments ?? [])
                .Where(e => e.Quantity > 0 && (e.EquipmentType?.IsActive ?? true))
                .ToList();

            var equipmentMap = activeEquipments
                .GroupBy(e => e.EquipmentTypeId)
                .ToDictionary(g => g.Key, g => g.First());

            var equipmentMatches = new List<EquipmentMatchDetailDto>(criteria.RequiredEquipment.Count);
            foreach (var req in criteria.RequiredEquipment)
            {
                var availableQty = equipmentMap.TryGetValue(req.EquipmentTypeId, out var assigned)
                    ? assigned.Quantity
                    : 0;
                var satisfied = availableQty >= req.MinQuantity;

                equipmentMatches.Add(new EquipmentMatchDetailDto(
                    req.EquipmentTypeId,
                    req.Name,
                    req.Code,
                    req.MinQuantity,
                    availableQty,
                    satisfied
                ));

                if (!satisfied)
                {
                    if (availableQty == 0)
                    {
                        rejectionReasons.Add(new VenueRejectionReasonDto(
                            RecommendationRejectionCategories.MissingEquipment,
                            $"Missing {req.Name}",
                            $"Missing required equipment '{req.Name}' ({req.Code}); requires quantity {req.MinQuantity}."
                        ));
                    }
                    else
                    {
                        rejectionReasons.Add(new VenueRejectionReasonDto(
                            RecommendationRejectionCategories.InsufficientEquipmentQuantity,
                            $"Insufficient {req.Name}",
                            $"Insufficient '{req.Name}' ({req.Code}): requires {req.MinQuantity}, venue has {availableQty}."
                        ));
                    }
                }
            }

            // 4. Accessibility Matching
            var activeAccessibility = (venue.AccessibilityFeatures ?? [])
                .Where(a => a.AccessibilityFeature?.IsActive ?? true)
                .ToList();

            var accessibilitySet = activeAccessibility
                .Select(a => a.AccessibilityFeatureId)
                .ToHashSet();

            var accessibilityMatches = new List<AccessibilityMatchDetailDto>(criteria.RequiredAccessibilityFeatures.Count);
            foreach (var req in criteria.RequiredAccessibilityFeatures)
            {
                var satisfied = accessibilitySet.Contains(req.AccessibilityFeatureId);

                accessibilityMatches.Add(new AccessibilityMatchDetailDto(
                    req.AccessibilityFeatureId,
                    req.Name,
                    req.Code,
                    satisfied
                ));

                if (!satisfied)
                {
                    rejectionReasons.Add(new VenueRejectionReasonDto(
                        RecommendationRejectionCategories.MissingAccessibilityFeature,
                        $"Missing {req.Name}",
                        $"Missing required accessibility feature '{req.Name}' ({req.Code})."
                    ));
                }
            }

            if (rejectionReasons.Count > 0)
            {
                rejectedResults.Add(new RejectedVenueDto(
                    venueDto,
                    availability,
                    rejectionReasons,
                    equipmentMatches,
                    accessibilityMatches
                ));
                continue;
            }

            eligibleResults.Add(ScoreEligibleVenue(
                venue,
                venueDto,
                availability,
                candidate.CanRequestBooking,
                criteria,
                activeEquipments,
                activeAccessibility,
                equipmentMatches,
                accessibilityMatches
            ));
        }

        // Deterministic total ordering with multi-level tie-breaking
        var orderedEligible = eligibleResults
            .OrderByDescending(r => r.TotalScore)
            .ThenByDescending(r => r.HasAssignedManagers)
            .ThenBy(r => r.Venue.Capacity - criteria.ExpectedAttendance)
            .ThenByDescending(r =>
                (r.Venue.Equipment?.Count(e => e.IsActive) ?? 0) +
                (r.Venue.AccessibilityFeatures?.Count(a => a.IsActive) ?? 0))
            .ThenBy(r => r.Venue.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Venue.Code, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Venue.Id)
            .Select((item, idx) => item with { Rank = idx + 1 })
            .ToList();

        var totalEligibleCount = orderedEligible.Count;
        if (criteria.MaxResults.HasValue && orderedEligible.Count > criteria.MaxResults.Value)
        {
            orderedEligible = orderedEligible.Take(criteria.MaxResults.Value).ToList();
        }

        var orderedRejected = criteria.IncludeRejected
            ? rejectedResults
                .OrderBy(r => r.RejectionReasons.Count)
                .ThenBy(r => r.Venue.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.Venue.Code, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.Venue.Id)
                .ToList()
            : [];

        return new RecommendVenuesResponse(
            criteria.EventStartUtc,
            criteria.EventEndUtc,
            criteria.ExpectedAttendance,
            criteria.RequestedSetupMinutes,
            criteria.RequestedCleanupMinutes,
            candidates.Count,
            totalEligibleCount,
            rejectedResults.Count,
            orderedEligible,
            orderedRejected
        );
    }

    private static RecommendedVenueDto ScoreEligibleVenue(
        Venue venue,
        VenueDto venueDto,
        CheckAvailabilityResponse availability,
        bool canRequestBooking,
        RecommendationCriteria criteria,
        IReadOnlyList<VenueEquipment> activeEquipments,
        IReadOnlyList<VenueAccessibilityFeature> activeAccessibility,
        IReadOnlyList<EquipmentMatchDetailDto> equipmentMatches,
        IReadOnlyList<AccessibilityMatchDetailDto> accessibilityMatches)
    {
        var explanations = new List<string>();
        var warnings = new List<string>();

        // 1. Capacity Fit (40 pts)
        var utilizationRatio = Math.Clamp((decimal)criteria.ExpectedAttendance / venue.Capacity, 0m, 1m);
        var capacityUtilizationPercent = Round2(utilizationRatio * 100m);
        var spareSeats = venue.Capacity - criteria.ExpectedAttendance;
        var capacityScore = Round2(MaxCapacityScore * utilizationRatio);
        var capacitySummary =
            $"Fits {criteria.ExpectedAttendance} attendees in {venue.Capacity}-seat venue ({capacityUtilizationPercent:0.##}% utilization, {spareSeats} spare seat{(spareSeats == 1 ? "" : "s")}).";
        explanations.Add(capacitySummary);

        // 2. Equipment Match (25 pts)
        decimal equipmentScore;
        string equipmentSummary;
        if (criteria.RequiredEquipment.Count > 0)
        {
            var requiredIds = criteria.RequiredEquipment.Select(r => r.EquipmentTypeId).ToHashSet();
            var headroomFraction = equipmentMatches.Average(m =>
                m.AvailableQuantity > m.RequiredQuantity
                    ? Math.Min(1m, (decimal)(m.AvailableQuantity - m.RequiredQuantity) / m.RequiredQuantity)
                    : 0m);
            var headroomPoints = 5m * headroomFraction;
            var extraEquipCount = activeEquipments.Count(e => !requiredIds.Contains(e.EquipmentTypeId));
            var extraPoints = Math.Min(5m, extraEquipCount * 1.25m);

            equipmentScore = Round2(15m + headroomPoints + extraPoints);
            equipmentSummary = extraEquipCount > 0
                ? $"Matched all {criteria.RequiredEquipment.Count} required equipment item(s), plus {extraEquipCount} additional active equipment item(s)."
                : $"Matched all {criteria.RequiredEquipment.Count} required equipment item(s).";
            explanations.Add(equipmentSummary);
        }
        else
        {
            var richnessBonus = Math.Min(10m, activeEquipments.Count * 2.5m);
            equipmentScore = Round2(15m + richnessBonus);
            equipmentSummary = activeEquipments.Count > 0
                ? $"No equipment requested; venue includes {activeEquipments.Count} active equipment item(s)."
                : "No equipment requested; venue has no equipment assigned.";
        }

        // 3. Accessibility Fit (15 pts)
        decimal accessibilityScore;
        string accessibilitySummary;
        if (criteria.RequiredAccessibilityFeatures.Count > 0)
        {
            var requiredAccIds = criteria.RequiredAccessibilityFeatures.Select(r => r.AccessibilityFeatureId).ToHashSet();
            var extraAccCount = activeAccessibility.Count(a => !requiredAccIds.Contains(a.AccessibilityFeatureId));
            var extraAccPoints = Math.Min(5m, extraAccCount * 2.5m);

            accessibilityScore = Round2(10m + extraAccPoints);
            accessibilitySummary = extraAccCount > 0
                ? $"Satisfies all {criteria.RequiredAccessibilityFeatures.Count} required accessibility feature(s), plus {extraAccCount} additional feature(s)."
                : $"Satisfies all {criteria.RequiredAccessibilityFeatures.Count} required accessibility feature(s).";
            explanations.Add(accessibilitySummary);
        }
        else
        {
            var accBonus = Math.Min(6m, activeAccessibility.Count * 2m);
            accessibilityScore = Round2(9m + accBonus);
            accessibilitySummary = activeAccessibility.Count > 0
                ? $"No accessibility features requested; venue provides {activeAccessibility.Count} feature(s)."
                : "No accessibility features requested; none recorded on venue.";
        }

        // 4. Schedule & Buffer Fit (10 pts)
        var localOccupiedStart = new DateTimeOffset(DateTime.SpecifyKind(availability.OccupiedStartUtc, DateTimeKind.Utc), TimeSpan.Zero).ToOffset(SriLankaOffset);
        var localOccupiedEnd = new DateTimeOffset(DateTime.SpecifyKind(availability.OccupiedEndUtc, DateTimeKind.Utc), TimeSpan.Zero).ToOffset(SriLankaOffset);
        var localStartTime = TimeOnly.FromTimeSpan(localOccupiedStart.TimeOfDay);
        var localEndTime = TimeOnly.FromTimeSpan(localOccupiedEnd.TimeOfDay);

        var startMarginMinutes = Math.Max(0m, (decimal)(localStartTime - venue.OperatingHoursStart).TotalMinutes);
        var endMarginMinutes = Math.Max(0m, (decimal)(venue.OperatingHoursEnd - localEndTime).TotalMinutes);
        var minMarginMinutes = Math.Min(startMarginMinutes, endMarginMinutes);
        var operatingMarginPoints = 5m * Math.Min(1m, minMarginMinutes / 120m);

        var totalBuffers = availability.SetupMinutes + availability.CleanupMinutes;
        var bufferEfficiencyPoints = 5m * Math.Max(0m, 1m - (totalBuffers / 180m));
        var scheduleScore = Round2(operatingMarginPoints + bufferEfficiencyPoints);

        var scheduleSummary =
            $"Verified available ({localStartTime:HH:mm}-{localEndTime:HH:mm} SLT incl. +{availability.SetupMinutes}m/+{availability.CleanupMinutes}m buffers within {venue.OperatingHoursStart:HH:mm}-{venue.OperatingHoursEnd:HH:mm}; {Math.Round(minMarginMinutes)}m boundary margin).";
        explanations.Add(scheduleSummary);

        // 5. Booking Readiness & Preferences (10 pts)
        var hasAssignedManagers = (venue.Managers?.Count ?? 0) > 0;
        var managerPoints = hasAssignedManagers ? 3m : 0m;
        var approvalPoints = !venue.RequiresEventApproval ? 2m : 0m;

        var hasBuildingPref = criteria.PreferredBuildingId.HasValue;
        var hasTypePref = !string.IsNullOrWhiteSpace(criteria.PreferredVenueType);
        var buildingMatched = hasBuildingPref && venue.BuildingId == criteria.PreferredBuildingId;
        var typeMatched = hasTypePref && string.Equals(venue.Type, criteria.PreferredVenueType!.Trim(), StringComparison.OrdinalIgnoreCase);

        decimal preferencePoints;
        if (hasBuildingPref && hasTypePref)
        {
            preferencePoints = (buildingMatched ? 3m : 0m) + (typeMatched ? 2m : 0m);
        }
        else if (hasBuildingPref)
        {
            preferencePoints = buildingMatched ? 5m : 0m;
        }
        else if (hasTypePref)
        {
            preferencePoints = typeMatched ? 5m : 0m;
        }
        else
        {
            preferencePoints = 5m;
        }

        var readinessScore = Round2(managerPoints + approvalPoints + preferencePoints);
        var readinessParts = new List<string>();
        readinessParts.Add(hasAssignedManagers
            ? $"{venue.Managers!.Count} manager(s) assigned"
            : "no venue manager assigned");
        readinessParts.Add(venue.RequiresEventApproval
            ? "Student Welfare approval required"
            : "streamlined approval");

        if (hasBuildingPref)
        {
            readinessParts.Add(buildingMatched
                ? $"matches preferred building ({venue.Building?.Name ?? venue.BuildingId.ToString()})"
                : "outside preferred building");
        }

        if (hasTypePref)
        {
            readinessParts.Add(typeMatched
                ? $"matches preferred type ({venue.Type})"
                : $"venue type '{venue.Type}' differs from preferred '{criteria.PreferredVenueType!.Trim()}'");
        }

        var readinessSummary = $"Operational readiness: {string.Join("; ", readinessParts)}.";
        explanations.Add(readinessSummary);

        if (!hasAssignedManagers)
        {
            warnings.Add("No venue manager is assigned to this venue yet. Facility administration must assign a manager before booking requests can be submitted.");
        }

        if (venue.RequiresEventApproval)
        {
            warnings.Add("Student events in this venue require explicit Student Welfare division approval.");
        }

        var scoreBreakdown = new List<RecommendationScoreComponentDto>
        {
            new("capacity", "Capacity Fit", capacityScore, MaxCapacityScore, capacitySummary),
            new("equipment", "Equipment Match", equipmentScore, MaxEquipmentScore, equipmentSummary),
            new("accessibility", "Accessibility Fit", accessibilityScore, MaxAccessibilityScore, accessibilitySummary),
            new("schedule", "Schedule & Buffer Fit", scheduleScore, MaxScheduleScore, scheduleSummary),
            new("readiness_preference", "Readiness & Preferences", readinessScore, MaxReadinessAndPreferenceScore, readinessSummary)
        };

        var totalScore = Round2(scoreBreakdown.Sum(c => c.Score));

        return new RecommendedVenueDto(
            Rank: 0,
            TotalScore: totalScore,
            MaxPossibleScore: MaxTotalScore,
            CapacityUtilizationPercent: capacityUtilizationPercent,
            Venue: venueDto,
            Availability: availability,
            HasAssignedManagers: hasAssignedManagers,
            CanRequestBooking: canRequestBooking && hasAssignedManagers && availability.IsAvailable,
            PreferredBuildingMatched: buildingMatched,
            PreferredVenueTypeMatched: typeMatched,
            ScoreBreakdown: scoreBreakdown,
            EquipmentMatches: equipmentMatches,
            AccessibilityMatches: accessibilityMatches,
            Explanations: explanations,
            Warnings: warnings
        );
    }

    private static decimal Round2(decimal value) =>
        decimal.Round(value, 2, MidpointRounding.AwayFromZero);
}
