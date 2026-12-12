using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Infrastructure.Storage;
using CampusVenue.Api.Modules.Identity.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CampusVenue.Api.Infrastructure.Development;

internal static class DemoDataCleaner
{
    public static async Task<int> ExecuteAsync(
        IServiceProvider services,
        string manifestPath,
        bool dryRun,
        ILogger logger,
        CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var sp = scope.ServiceProvider;
        var dbContext = sp.GetRequiredService<CampusVenueDbContext>();

        await DemoDatabaseGuard.VerifyLiveDatabaseAsync(dbContext, cancellationToken);

        var manifest = await DemoDataManifest.LoadAsync(manifestPath, cancellationToken);
        if (manifest == null)
        {
            Console.Error.WriteLine(
                $"Refusing to clean demo data: manifest file '{manifestPath}' was not found. " +
                "Cleanup only removes IDs explicitly tracked in the local manifest so genuine user data is never touched.");
            return 1;
        }

        if (!string.Equals(manifest.TargetDatabase, DemoDatabaseGuard.RequiredDatabaseName, StringComparison.Ordinal))
        {
            Console.Error.WriteLine(
                $"Refusing to clean demo data: manifest targets '{manifest.TargetDatabase}', expected '{DemoDatabaseGuard.RequiredDatabaseName}'.");
            return 1;
        }

        var plan = await BuildCleanupPlanAsync(dbContext, manifest, cancellationToken);
        PrintPlanSummary(plan, dryRun);

        if (dryRun)
        {
            Console.WriteLine("[DRY RUN] No database records or media files were modified.");
            return 0;
        }

        var storageKeysToDelete = new HashSet<string>(StringComparer.Ordinal);
        foreach (var k in plan.StorageKeysToDelete)
        {
            storageKeysToDelete.Add(k);
        }

        var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var mediaStorage = sp.GetRequiredService<IMediaStorage>();

        var strategy = dbContext.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            dbContext.ChangeTracker.Clear();
            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

            // 1. EventTickets (must precede EventRegistrations and Events)
            if (plan.EventTicketIds.Count > 0)
            {
                await dbContext.EventTickets
                    .Where(t => plan.EventTicketIds.Contains(t.Id))
                    .ExecuteDeleteAsync(cancellationToken);
            }

            // 2. EventRegistrations (must precede Events and Users)
            if (plan.EventRegistrationIds.Count > 0)
            {
                await dbContext.EventRegistrations
                    .Where(r => plan.EventRegistrationIds.Contains(r.Id))
                    .ExecuteDeleteAsync(cancellationToken);
            }

            // 3. EventRegistrationQuotas
            if (plan.EventRegistrationQuotaIds.Count > 0)
            {
                await dbContext.EventRegistrationQuotas
                    .Where(q => plan.EventRegistrationQuotaIds.Contains(q.EventId))
                    .ExecuteDeleteAsync(cancellationToken);
            }

            // 4. EventSessions
            if (plan.EventSessionIds.Count > 0)
            {
                await dbContext.EventSessions
                    .Where(s => plan.EventSessionIds.Contains(s.Id))
                    .ExecuteDeleteAsync(cancellationToken);
            }

            // 2. EventReservations
            if (plan.EventReservationIds.Count > 0)
            {
                await dbContext.EventReservations
                    .Where(er => plan.EventReservationIds.Contains(er.Id))
                    .ExecuteDeleteAsync(cancellationToken);
            }

            // 3. Events
            if (plan.EventIds.Count > 0)
            {
                await dbContext.Events
                    .Where(e => plan.EventIds.Contains(e.Id))
                    .ExecuteDeleteAsync(cancellationToken);
            }

            // 4. ConfirmedReservations
            if (plan.ConfirmedReservationIds.Count > 0)
            {
                await dbContext.ConfirmedReservations
                    .Where(cr => plan.ConfirmedReservationIds.Contains(cr.Id))
                    .ExecuteDeleteAsync(cancellationToken);
            }

            // 5. BookingNotifications
            if (plan.BookingNotificationIds.Count > 0)
            {
                await dbContext.BookingNotifications
                    .Where(n => plan.BookingNotificationIds.Contains(n.Id))
                    .ExecuteDeleteAsync(cancellationToken);
            }

            // 6. VenueBookingRequests
            if (plan.BookingRequestIds.Count > 0)
            {
                await dbContext.VenueBookingRequests
                    .Where(br => plan.BookingRequestIds.Contains(br.Id))
                    .ExecuteDeleteAsync(cancellationToken);
            }

            // 7. VenueCalendarBlocks
            if (plan.VenueCalendarBlockIds.Count > 0)
            {
                await dbContext.VenueCalendarBlocks
                    .Where(b => plan.VenueCalendarBlockIds.Contains(b.Id))
                    .ExecuteDeleteAsync(cancellationToken);
            }

            // 8. VenueCalendarCoverages
            if (plan.VenueCalendarCoverageIds.Count > 0)
            {
                await dbContext.VenueCalendarCoverages
                    .Where(c => plan.VenueCalendarCoverageIds.Contains(c.Id))
                    .ExecuteDeleteAsync(cancellationToken);
            }

            // 9. VenueMedia
            if (plan.VenueMediaIds.Count > 0)
            {
                await dbContext.VenueMedia
                    .Where(m => plan.VenueMediaIds.Contains(m.Id))
                    .ExecuteDeleteAsync(cancellationToken);
            }

            // 10. VenueEquipment
            if (plan.VenueEquipmentIds.Count > 0)
            {
                await dbContext.VenueEquipments
                    .Where(ve => plan.VenueEquipmentIds.Contains(ve.Id))
                    .ExecuteDeleteAsync(cancellationToken);
            }

            // 11. VenueAccessibilityFeatures
            if (plan.VenueAccessibilityFeatureIds.Count > 0)
            {
                await dbContext.VenueAccessibilityFeatures
                    .Where(va => plan.VenueAccessibilityFeatureIds.Contains(va.Id))
                    .ExecuteDeleteAsync(cancellationToken);
            }

            // 12. VenueManagers
            foreach (var vm in plan.VenueManagers)
            {
                await dbContext.VenueManagers
                    .Where(x => x.VenueId == vm.VenueId && x.UserId == vm.UserId)
                    .ExecuteDeleteAsync(cancellationToken);
            }

            // 13. Venues
            if (plan.VenueIds.Count > 0)
            {
                await dbContext.Venues
                    .Where(v => plan.VenueIds.Contains(v.Id))
                    .ExecuteDeleteAsync(cancellationToken);
            }

            // 14. Buildings
            if (plan.BuildingIds.Count > 0)
            {
                await dbContext.Buildings
                    .Where(b => plan.BuildingIds.Contains(b.Id))
                    .ExecuteDeleteAsync(cancellationToken);
            }

            // 15. EquipmentTypes
            if (plan.EquipmentTypeIds.Count > 0)
            {
                await dbContext.EquipmentTypes
                    .Where(et => plan.EquipmentTypeIds.Contains(et.Id))
                    .ExecuteDeleteAsync(cancellationToken);
            }

            // 16. AccessibilityFeatures
            if (plan.AccessibilityFeatureIds.Count > 0)
            {
                await dbContext.AccessibilityFeatures
                    .Where(af => plan.AccessibilityFeatureIds.Contains(af.Id))
                    .ExecuteDeleteAsync(cancellationToken);
            }

            // 17. PendingMediaDeletions matching manifest storage keys
            if (storageKeysToDelete.Count > 0)
            {
                var keysList = storageKeysToDelete.ToList();
                await dbContext.PendingMediaDeletions
                    .Where(p => keysList.Contains(p.StorageKey))
                    .ExecuteDeleteAsync(cancellationToken);
            }

            // 18. Users (via UserManager to preserve Identity lifecycle semantics)
            foreach (var userId in plan.UserIds)
            {
                var user = await userManager.FindByIdAsync(userId.ToString());
                if (user != null)
                {
                    var deleteRes = await userManager.DeleteAsync(user);
                    if (!deleteRes.Succeeded)
                    {
                        var errors = string.Join("; ", deleteRes.Errors.Select(e => e.Description));
                        throw new InvalidOperationException($"Failed to delete demo user '{user.Email}' ({user.Id}): {errors}");
                    }
                }
            }

            await transaction.CommitAsync(cancellationToken);
        });

        // Remove only manifest-tracked media files after DB commit
        var deletedFiles = 0;
        foreach (var storageKey in storageKeysToDelete)
        {
            try
            {
                await mediaStorage.DeleteAsync(storageKey, cancellationToken);
                deletedFiles++;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not delete local media file for storage key '{StorageKey}'.", storageKey);
            }
        }

        // Update or remove manifest depending on whether anything was preserved due to user-created dependents
        if (plan.HasPreservedRecords)
        {
            PruneDeletedFromManifest(manifest, plan);
            await manifest.SaveAsync(manifestPath, cancellationToken);
            Console.WriteLine($"Cleanup completed with {plan.SkippedReasons.Count} preserved record(s) referenced by non-manifest data. Updated manifest at '{manifestPath}'.");
        }
        else
        {
            if (File.Exists(manifestPath))
            {
                File.Delete(manifestPath);
            }
            Console.WriteLine($"Cleanup complete: removed all manifest-tracked demo records and {deletedFiles} storage key check(s). Manifest deleted.");
        }

        return 0;
    }

    private sealed class CleanupPlan
    {
        public List<Guid> EventTicketIds { get; } = [];
        public List<Guid> EventRegistrationIds { get; } = [];
        public List<Guid> EventRegistrationQuotaIds { get; } = [];
        public List<Guid> EventSessionIds { get; } = [];
        public List<Guid> EventReservationIds { get; } = [];
        public List<Guid> EventIds { get; } = [];
        public List<Guid> ConfirmedReservationIds { get; } = [];
        public List<Guid> BookingNotificationIds { get; } = [];
        public List<Guid> BookingRequestIds { get; } = [];
        public List<Guid> VenueCalendarBlockIds { get; } = [];
        public List<Guid> VenueCalendarCoverageIds { get; } = [];
        public List<Guid> VenueMediaIds { get; } = [];
        public List<Guid> VenueEquipmentIds { get; } = [];
        public List<Guid> VenueAccessibilityFeatureIds { get; } = [];
        public List<ManifestVenueManagerRecord> VenueManagers { get; } = [];
        public List<Guid> VenueIds { get; } = [];
        public List<Guid> BuildingIds { get; } = [];
        public List<Guid> EquipmentTypeIds { get; } = [];
        public List<Guid> AccessibilityFeatureIds { get; } = [];
        public List<Guid> UserIds { get; } = [];
        public HashSet<string> StorageKeysToDelete { get; } = new(StringComparer.Ordinal);
        public List<string> SkippedReasons { get; } = [];

        public bool HasPreservedRecords => SkippedReasons.Count > 0;
    }

    private static async Task<CleanupPlan> BuildCleanupPlanAsync(
        CampusVenueDbContext dbContext,
        DemoDataManifest manifest,
        CancellationToken cancellationToken)
    {
        var plan = new CleanupPlan();
        foreach (var k in manifest.StorageKeys)
        {
            plan.StorageKeysToDelete.Add(k);
        }

        // Load existing manifest-scoped IDs and verify against non-manifest dependents
        var mTicketIds = manifest.EventTicketIds.ToHashSet();
        var mRegIds = manifest.EventRegistrationIds.ToHashSet();
        var mQuotaIds = manifest.EventRegistrationQuotaIds.ToHashSet();
        var mSessionIds = manifest.EventSessionIds.ToHashSet();
        var mEventResIds = manifest.EventReservationIds.ToHashSet();
        var mEventIds = manifest.EventIds.ToHashSet();
        var mConfResIds = manifest.ConfirmedReservationIds.ToHashSet();
        var mNotifIds = manifest.BookingNotificationIds.ToHashSet();
        var mBookingReqIds = manifest.BookingRequestIds.ToHashSet();
        var mBlockIds = manifest.VenueCalendarBlockIds.ToHashSet();
        var mCoverageIds = manifest.VenueCalendarCoverageIds.ToHashSet();
        var mMediaIds = manifest.VenueMediaIds.ToHashSet();
        var mVenueEqIds = manifest.VenueEquipmentIds.ToHashSet();
        var mVenueAccIds = manifest.VenueAccessibilityFeatureIds.ToHashSet();
        var mVenueIds = manifest.VenueIds.ToHashSet();
        var mBuildingIds = manifest.BuildingIds.ToHashSet();
        var mEquipTypeIds = manifest.EquipmentTypeIds.ToHashSet();
        var mAccFeatIds = manifest.AccessibilityFeatureIds.ToHashSet();
        var mUserIds = manifest.UserIds.ToHashSet();

        // 0a. EventTickets
        var existingTickets = await dbContext.EventTickets
            .AsNoTracking()
            .Where(t => mTicketIds.Contains(t.Id))
            .Select(t => t.Id)
            .ToListAsync(cancellationToken);
        plan.EventTicketIds.AddRange(existingTickets);
        var deletingTicketSet = existingTickets.ToHashSet();

        // 0b. EventRegistrations (only if no remaining non-manifest tickets reference them)
        var existingRegs = await dbContext.EventRegistrations
            .AsNoTracking()
            .Where(r => mRegIds.Contains(r.Id))
            .Select(r => new { r.Id, r.EventId })
            .ToListAsync(cancellationToken);

        var blockedRegsByTicket = await dbContext.EventTickets
            .AsNoTracking()
            .Where(t => mRegIds.Contains(t.RegistrationId) && !deletingTicketSet.Contains(t.Id))
            .Select(t => t.RegistrationId)
            .ToHashSetAsync(cancellationToken);

        foreach (var reg in existingRegs)
        {
            if (blockedRegsByTicket.Contains(reg.Id))
            {
                plan.SkippedReasons.Add($"EventRegistration {reg.Id} preserved because non-manifest tickets depend on it.");
            }
            else
            {
                plan.EventRegistrationIds.Add(reg.Id);
            }
        }
        var deletingRegSet = plan.EventRegistrationIds.ToHashSet();

        // 1. EventSessions
        var existingSessions = await dbContext.EventSessions
            .AsNoTracking()
            .Where(s => mSessionIds.Contains(s.Id))
            .Select(s => s.Id)
            .ToListAsync(cancellationToken);
        plan.EventSessionIds.AddRange(existingSessions);
        var deletingSessionSet = existingSessions.ToHashSet();

        // 2. EventReservations (only if no non-deleted EventSession references the composite key)
        var existingEventRes = await dbContext.EventReservations
            .AsNoTracking()
            .Where(er => mEventResIds.Contains(er.Id))
            .Select(er => new { er.Id, er.EventId, er.ConfirmedReservationId })
            .ToListAsync(cancellationToken);

        var remainingSessionsForEventRes = await dbContext.EventSessions
            .AsNoTracking()
            .Where(s => !deletingSessionSet.Contains(s.Id) && mEventIds.Contains(s.EventId))
            .Select(s => new { s.EventId, s.ConfirmedReservationId })
            .ToListAsync(cancellationToken);
        var blockedEventResPairs = remainingSessionsForEventRes.Select(x => (x.EventId, x.ConfirmedReservationId)).ToHashSet();

        foreach (var er in existingEventRes)
        {
            if (blockedEventResPairs.Contains((er.EventId, er.ConfirmedReservationId)))
            {
                plan.SkippedReasons.Add($"EventReservation {er.Id} preserved because non-manifest sessions depend on it.");
            }
            else
            {
                plan.EventReservationIds.Add(er.Id);
            }
        }
        var deletingEventResSet = plan.EventReservationIds.ToHashSet();

        // 3. Events (only if no remaining EventReservations, EventSessions, EventRegistrations, or EventTickets reference them)
        var existingEvents = await dbContext.Events
            .AsNoTracking()
            .Where(e => mEventIds.Contains(e.Id))
            .Select(e => new { e.Id, e.Title, e.BannerStorageKey })
            .ToListAsync(cancellationToken);

        var remainingEventResByEvent = await dbContext.EventReservations
            .AsNoTracking()
            .Where(er => mEventIds.Contains(er.EventId) && !deletingEventResSet.Contains(er.Id))
            .Select(er => er.EventId)
            .ToHashSetAsync(cancellationToken);

        var remainingRegsByEvent = await dbContext.EventRegistrations
            .AsNoTracking()
            .Where(r => mEventIds.Contains(r.EventId) && !deletingRegSet.Contains(r.Id))
            .Select(r => r.EventId)
            .ToHashSetAsync(cancellationToken);

        var remainingTicketsByEvent = await dbContext.EventTickets
            .AsNoTracking()
            .Where(t => mEventIds.Contains(t.EventId) && !deletingTicketSet.Contains(t.Id))
            .Select(t => t.EventId)
            .ToHashSetAsync(cancellationToken);

        foreach (var ev in existingEvents)
        {
            if (remainingEventResByEvent.Contains(ev.Id)
                || remainingSessionsForEventRes.Any(s => s.EventId == ev.Id)
                || remainingRegsByEvent.Contains(ev.Id)
                || remainingTicketsByEvent.Contains(ev.Id))
            {
                plan.SkippedReasons.Add($"Event '{ev.Title}' ({ev.Id}) preserved because non-manifest links, sessions, registrations, or tickets depend on it.");
            }
            else
            {
                plan.EventIds.Add(ev.Id);
                if (!string.IsNullOrWhiteSpace(ev.BannerStorageKey))
                {
                    plan.StorageKeysToDelete.Add(ev.BannerStorageKey);
                }
            }
        }
        var deletingEventSet = plan.EventIds.ToHashSet();

        // 3b. EventRegistrationQuotas (delete only when the backing demo event is also being deleted)
        var existingQuotas = await dbContext.EventRegistrationQuotas
            .AsNoTracking()
            .Where(q => mQuotaIds.Contains(q.EventId))
            .Select(q => q.EventId)
            .ToListAsync(cancellationToken);

        foreach (var quotaEventId in existingQuotas)
        {
            if (deletingEventSet.Contains(quotaEventId)
                && !remainingRegsByEvent.Contains(quotaEventId)
                && !remainingTicketsByEvent.Contains(quotaEventId))
            {
                plan.EventRegistrationQuotaIds.Add(quotaEventId);
            }
            else
            {
                plan.SkippedReasons.Add($"EventRegistrationQuota ({quotaEventId}) preserved because the event or non-manifest registrations still depend on it.");
            }
        }

        // 4. ConfirmedReservations (only if no remaining EventReservations or EventSessions reference them)
        var existingConfRes = await dbContext.ConfirmedReservations
            .AsNoTracking()
            .Where(cr => mConfResIds.Contains(cr.Id))
            .Select(cr => new { cr.Id, cr.ReservationReference })
            .ToListAsync(cancellationToken);

        var blockedConfResFromER = await dbContext.EventReservations
            .AsNoTracking()
            .Where(er => mConfResIds.Contains(er.ConfirmedReservationId) && !deletingEventResSet.Contains(er.Id))
            .Select(er => er.ConfirmedReservationId)
            .ToHashSetAsync(cancellationToken);

        var blockedConfResFromSess = await dbContext.EventSessions
            .AsNoTracking()
            .Where(s => mConfResIds.Contains(s.ConfirmedReservationId) && !deletingSessionSet.Contains(s.Id))
            .Select(s => s.ConfirmedReservationId)
            .ToHashSetAsync(cancellationToken);

        foreach (var cr in existingConfRes)
        {
            if (blockedConfResFromER.Contains(cr.Id) || blockedConfResFromSess.Contains(cr.Id))
            {
                plan.SkippedReasons.Add($"ConfirmedReservation {cr.ReservationReference} ({cr.Id}) preserved because a non-manifest event/session uses it.");
            }
            else
            {
                plan.ConfirmedReservationIds.Add(cr.Id);
            }
        }
        var deletingConfResSet = plan.ConfirmedReservationIds.ToHashSet();

        // 5. BookingNotifications (also include any notifications created on manifest booking requests that are being deleted)
        var existingNotifs = await dbContext.BookingNotifications
            .AsNoTracking()
            .Where(n => mNotifIds.Contains(n.Id))
            .Select(n => n.Id)
            .ToListAsync(cancellationToken);
        plan.BookingNotificationIds.AddRange(existingNotifs);
        var deletingNotifSet = existingNotifs.ToHashSet();

        // 6. VenueBookingRequests
        var existingBookings = await dbContext.VenueBookingRequests
            .AsNoTracking()
            .Where(br => mBookingReqIds.Contains(br.Id))
            .Select(br => new { br.Id, br.EventTitle })
            .ToListAsync(cancellationToken);

        var blockedBookingsByConfRes = await dbContext.ConfirmedReservations
            .AsNoTracking()
            .Where(cr => mBookingReqIds.Contains(cr.BookingRequestId) && !deletingConfResSet.Contains(cr.Id))
            .Select(cr => cr.BookingRequestId)
            .ToHashSetAsync(cancellationToken);

        foreach (var br in existingBookings)
        {
            if (blockedBookingsByConfRes.Contains(br.Id))
            {
                plan.SkippedReasons.Add($"BookingRequest '{br.EventTitle}' ({br.Id}) preserved because its ConfirmedReservation is still in use.");
            }
            else
            {
                plan.BookingRequestIds.Add(br.Id);
            }
        }
        var deletingBookingSet = plan.BookingRequestIds.ToHashSet();

        // 7-11. Venue child entities
        plan.VenueCalendarBlockIds.AddRange(await dbContext.VenueCalendarBlocks
            .AsNoTracking().Where(b => mBlockIds.Contains(b.Id)).Select(b => b.Id).ToListAsync(cancellationToken));

        plan.VenueCalendarCoverageIds.AddRange(await dbContext.VenueCalendarCoverages
            .AsNoTracking().Where(c => mCoverageIds.Contains(c.Id)).Select(c => c.Id).ToListAsync(cancellationToken));

        var existingMedia = await dbContext.VenueMedia
            .AsNoTracking().Where(m => mMediaIds.Contains(m.Id))
            .Select(m => new { m.Id, m.StorageKey }).ToListAsync(cancellationToken);
        foreach (var m in existingMedia)
        {
            plan.VenueMediaIds.Add(m.Id);
            plan.StorageKeysToDelete.Add(m.StorageKey);
        }

        plan.VenueEquipmentIds.AddRange(await dbContext.VenueEquipments
            .AsNoTracking().Where(ve => mVenueEqIds.Contains(ve.Id)).Select(ve => ve.Id).ToListAsync(cancellationToken));

        plan.VenueAccessibilityFeatureIds.AddRange(await dbContext.VenueAccessibilityFeatures
            .AsNoTracking().Where(va => mVenueAccIds.Contains(va.Id)).Select(va => va.Id).ToListAsync(cancellationToken));

        // 12. VenueManagers
        var existingManagers = await dbContext.VenueManagers
            .AsNoTracking()
            .Where(vm => mVenueIds.Contains(vm.VenueId) || mUserIds.Contains(vm.UserId))
            .Select(vm => new { vm.VenueId, vm.UserId })
            .ToListAsync(cancellationToken);
        var manifestManagerSet = manifest.VenueManagers.Select(x => (x.VenueId, x.UserId)).ToHashSet();
        foreach (var vm in existingManagers)
        {
            if (manifestManagerSet.Contains((vm.VenueId, vm.UserId)))
            {
                plan.VenueManagers.Add(new ManifestVenueManagerRecord(vm.VenueId, vm.UserId));
            }
        }
        var deletingManagerSet = plan.VenueManagers.Select(x => (x.VenueId, x.UserId)).ToHashSet();

        var deletingBlockSet = plan.VenueCalendarBlockIds.ToHashSet();
        var deletingCovSet = plan.VenueCalendarCoverageIds.ToHashSet();
        var deletingMediaSet = plan.VenueMediaIds.ToHashSet();
        var deletingVenueEqSet = plan.VenueEquipmentIds.ToHashSet();
        var deletingVenueAccSet = plan.VenueAccessibilityFeatureIds.ToHashSet();

        // 13. Venues (preserve if any non-manifest child records reference them)
        var existingVenues = await dbContext.Venues
            .AsNoTracking()
            .Where(v => mVenueIds.Contains(v.Id))
            .Select(v => new { v.Id, v.Code })
            .ToListAsync(cancellationToken);

        foreach (var v in existingVenues)
        {
            var hasRemainingDependents =
                await dbContext.ConfirmedReservations.AnyAsync(x => x.VenueId == v.Id && !deletingConfResSet.Contains(x.Id), cancellationToken) ||
                await dbContext.VenueBookingRequests.AnyAsync(x => x.VenueId == v.Id && !deletingBookingSet.Contains(x.Id), cancellationToken) ||
                await dbContext.VenueCalendarBlocks.AnyAsync(x => x.VenueId == v.Id && !deletingBlockSet.Contains(x.Id), cancellationToken) ||
                await dbContext.VenueCalendarCoverages.AnyAsync(x => x.VenueId == v.Id && !deletingCovSet.Contains(x.Id), cancellationToken) ||
                await dbContext.VenueMedia.AnyAsync(x => x.VenueId == v.Id && !deletingMediaSet.Contains(x.Id), cancellationToken) ||
                await dbContext.VenueEquipments.AnyAsync(x => x.VenueId == v.Id && !deletingVenueEqSet.Contains(x.Id), cancellationToken) ||
                await dbContext.VenueAccessibilityFeatures.AnyAsync(x => x.VenueId == v.Id && !deletingVenueAccSet.Contains(x.Id), cancellationToken);

            if (hasRemainingDependents)
            {
                plan.SkippedReasons.Add($"Venue '{v.Code}' ({v.Id}) preserved because non-manifest bookings, blocks, coverages, media, or capabilities reference it.");
            }
            else
            {
                plan.VenueIds.Add(v.Id);
            }
        }
        var deletingVenueSet = plan.VenueIds.ToHashSet();

        // 14. Buildings (preserve if any remaining venue references them)
        var existingBuildings = await dbContext.Buildings
            .AsNoTracking()
            .Where(b => mBuildingIds.Contains(b.Id))
            .Select(b => new { b.Id, b.Code })
            .ToListAsync(cancellationToken);

        foreach (var b in existingBuildings)
        {
            var hasRemainingVenues = await dbContext.Venues
                .AnyAsync(v => v.BuildingId == b.Id && !deletingVenueSet.Contains(v.Id), cancellationToken);
            if (hasRemainingVenues)
            {
                plan.SkippedReasons.Add($"Building '{b.Code}' ({b.Id}) preserved because non-manifest venues are assigned to it.");
            }
            else
            {
                plan.BuildingIds.Add(b.Id);
            }
        }

        // 15. EquipmentTypes
        var existingEqTypes = await dbContext.EquipmentTypes
            .AsNoTracking()
            .Where(et => mEquipTypeIds.Contains(et.Id))
            .Select(et => new { et.Id, et.Code })
            .ToListAsync(cancellationToken);
        foreach (var et in existingEqTypes)
        {
            var inUse = await dbContext.VenueEquipments
                .AnyAsync(ve => ve.EquipmentTypeId == et.Id && !deletingVenueEqSet.Contains(ve.Id), cancellationToken);
            if (inUse)
            {
                plan.SkippedReasons.Add($"EquipmentType '{et.Code}' ({et.Id}) preserved because non-manifest venue equipment uses it.");
            }
            else
            {
                plan.EquipmentTypeIds.Add(et.Id);
            }
        }

        // 16. AccessibilityFeatures
        var existingAccFeatures = await dbContext.AccessibilityFeatures
            .AsNoTracking()
            .Where(af => mAccFeatIds.Contains(af.Id))
            .Select(af => new { af.Id, af.Code })
            .ToListAsync(cancellationToken);
        foreach (var af in existingAccFeatures)
        {
            var inUse = await dbContext.VenueAccessibilityFeatures
                .AnyAsync(va => va.AccessibilityFeatureId == af.Id && !deletingVenueAccSet.Contains(va.Id), cancellationToken);
            if (inUse)
            {
                plan.SkippedReasons.Add($"AccessibilityFeature '{af.Code}' ({af.Id}) preserved because non-manifest venue capabilities use it.");
            }
            else
            {
                plan.AccessibilityFeatureIds.Add(af.Id);
            }
        }

        // 17. Users (check ALL RESTRICT FKs across every module so genuine/manual records are never broken)
        var existingUsers = await dbContext.Users
            .AsNoTracking()
            .Where(u => mUserIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Email })
            .ToListAsync(cancellationToken);

        foreach (var u in existingUsers)
        {
            var hasRemainingDependents =
                await dbContext.EventTickets.AnyAsync(x => x.OwnerUserId == u.Id && !deletingTicketSet.Contains(x.Id), cancellationToken) ||
                await dbContext.EventRegistrations.AnyAsync(x => x.ParticipantUserId == u.Id && !deletingRegSet.Contains(x.Id), cancellationToken) ||
                await dbContext.Events.AnyAsync(x => (x.CoordinatorId == u.Id || x.CreatedByUserId == u.Id) && !deletingEventSet.Contains(x.Id), cancellationToken) ||
                await dbContext.ConfirmedReservations.AnyAsync(x => x.ConfirmedByUserId == u.Id && !deletingConfResSet.Contains(x.Id), cancellationToken) ||
                await dbContext.BookingNotifications.AnyAsync(x => x.RecipientUserId == u.Id && !deletingNotifSet.Contains(x.Id) && !deletingBookingSet.Contains(x.BookingRequestId), cancellationToken) ||
                await dbContext.VenueBookingRequests.AnyAsync(x => (x.RequesterId == u.Id || x.ReviewedByUserId == u.Id) && !deletingBookingSet.Contains(x.Id), cancellationToken) ||
                await dbContext.VenueCalendarBlocks.AnyAsync(x => x.CreatedByUserId == u.Id && !deletingBlockSet.Contains(x.Id), cancellationToken) ||
                await dbContext.VenueCalendarCoverages.AnyAsync(x => x.VerifiedByUserId == u.Id && !deletingCovSet.Contains(x.Id), cancellationToken) ||
                await dbContext.VenueMedia.AnyAsync(x => x.UploadedByUserId == u.Id && !deletingMediaSet.Contains(x.Id), cancellationToken) ||
                await dbContext.RoleAssignmentAudits.AnyAsync(x => x.ActorId == u.Id || x.TargetUserId == u.Id, cancellationToken);

            if (hasRemainingDependents)
            {
                plan.SkippedReasons.Add($"User '{u.Email}' ({u.Id}) preserved because non-manifest audit logs, bookings, events, media, or calendar records reference this account.");
            }
            else
            {
                plan.UserIds.Add(u.Id);
            }
        }

        return plan;
    }

    private static void PrintPlanSummary(CleanupPlan plan, bool dryRun)
    {
        var prefix = dryRun ? "[DRY RUN] " : string.Empty;
        Console.WriteLine($"{prefix}Manifest-scoped cleanup plan for '{DemoDatabaseGuard.RequiredDatabaseName}':");
        Console.WriteLine($"  event_tickets:               {plan.EventTicketIds.Count}");
        Console.WriteLine($"  event_registrations:         {plan.EventRegistrationIds.Count}");
        Console.WriteLine($"  event_registration_quotas:   {plan.EventRegistrationQuotaIds.Count}");
        Console.WriteLine($"  event_sessions:              {plan.EventSessionIds.Count}");
        Console.WriteLine($"  event_reservations:          {plan.EventReservationIds.Count}");
        Console.WriteLine($"  events:                      {plan.EventIds.Count}");
        Console.WriteLine($"  confirmed_reservations:      {plan.ConfirmedReservationIds.Count}");
        Console.WriteLine($"  booking_notifications:       {plan.BookingNotificationIds.Count}");
        Console.WriteLine($"  venue_booking_requests:      {plan.BookingRequestIds.Count}");
        Console.WriteLine($"  venue_calendar_blocks:       {plan.VenueCalendarBlockIds.Count}");
        Console.WriteLine($"  venue_calendar_coverages:    {plan.VenueCalendarCoverageIds.Count}");
        Console.WriteLine($"  venue_media:                 {plan.VenueMediaIds.Count}");
        Console.WriteLine($"  venue_equipment:             {plan.VenueEquipmentIds.Count}");
        Console.WriteLine($"  venue_accessibility_features:{plan.VenueAccessibilityFeatureIds.Count}");
        Console.WriteLine($"  venue_managers:              {plan.VenueManagers.Count}");
        Console.WriteLine($"  venues:                      {plan.VenueIds.Count}");
        Console.WriteLine($"  buildings:                   {plan.BuildingIds.Count}");
        Console.WriteLine($"  equipment_types:             {plan.EquipmentTypeIds.Count}");
        Console.WriteLine($"  accessibility_features:      {plan.AccessibilityFeatureIds.Count}");
        Console.WriteLine($"  users:                       {plan.UserIds.Count}");
        Console.WriteLine($"  media storage keys:          {plan.StorageKeysToDelete.Count}");

        if (plan.SkippedReasons.Count > 0)
        {
            Console.WriteLine($"{prefix}Preserved records (non-manifest dependents exist):");
            foreach (var reason in plan.SkippedReasons)
            {
                Console.WriteLine($"  - {reason}");
            }
        }
    }

    private static void PruneDeletedFromManifest(DemoDataManifest manifest, CleanupPlan plan)
    {
        manifest.EventTicketIds.RemoveAll(id => plan.EventTicketIds.Contains(id));
        manifest.EventRegistrationIds.RemoveAll(id => plan.EventRegistrationIds.Contains(id));
        manifest.EventRegistrationQuotaIds.RemoveAll(id => plan.EventRegistrationQuotaIds.Contains(id));
        manifest.EventSessionIds.RemoveAll(id => plan.EventSessionIds.Contains(id));
        manifest.EventReservationIds.RemoveAll(id => plan.EventReservationIds.Contains(id));
        manifest.EventIds.RemoveAll(id => plan.EventIds.Contains(id));
        manifest.ConfirmedReservationIds.RemoveAll(id => plan.ConfirmedReservationIds.Contains(id));
        manifest.BookingNotificationIds.RemoveAll(id => plan.BookingNotificationIds.Contains(id));
        manifest.BookingRequestIds.RemoveAll(id => plan.BookingRequestIds.Contains(id));
        manifest.VenueCalendarBlockIds.RemoveAll(id => plan.VenueCalendarBlockIds.Contains(id));
        manifest.VenueCalendarCoverageIds.RemoveAll(id => plan.VenueCalendarCoverageIds.Contains(id));
        manifest.VenueMediaIds.RemoveAll(id => plan.VenueMediaIds.Contains(id));
        manifest.VenueEquipmentIds.RemoveAll(id => plan.VenueEquipmentIds.Contains(id));
        manifest.VenueAccessibilityFeatureIds.RemoveAll(id => plan.VenueAccessibilityFeatureIds.Contains(id));
        manifest.VenueManagers.RemoveAll(m => plan.VenueManagers.Contains(m));
        manifest.VenueIds.RemoveAll(id => plan.VenueIds.Contains(id));
        manifest.BuildingIds.RemoveAll(id => plan.BuildingIds.Contains(id));
        manifest.EquipmentTypeIds.RemoveAll(id => plan.EquipmentTypeIds.Contains(id));
        manifest.AccessibilityFeatureIds.RemoveAll(id => plan.AccessibilityFeatureIds.Contains(id));
        manifest.UserIds.RemoveAll(id => plan.UserIds.Contains(id));
        manifest.Users.RemoveAll(u => plan.UserIds.Contains(u.Id));
        manifest.StorageKeys.RemoveAll(k => plan.StorageKeysToDelete.Contains(k));
    }
}
