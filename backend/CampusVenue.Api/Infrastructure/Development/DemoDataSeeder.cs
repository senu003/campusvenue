using System.Security.Claims;
using System.Text.Json;
using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Infrastructure.Storage;
using CampusVenue.Api.Modules.Events.Domain;
using CampusVenue.Api.Modules.Events.Features.Management;
using CampusVenue.Api.Modules.Events.Features.Sessions;
using CampusVenue.Api.Modules.Facilities.Domain;
using CampusVenue.Api.Modules.Facilities.Features.Availability;
using CampusVenue.Api.Modules.Identity.Domain;
using CampusVenue.Api.Modules.Identity.Services;
using CampusVenue.Api.Modules.Registrations.Domain;
using CampusVenue.Api.Modules.Registrations.Features.Cancel;
using CampusVenue.Api.Modules.Registrations.Features.Register;
using CampusVenue.Api.Modules.Reservations.Domain;
using CampusVenue.Api.Modules.Reservations.Features.BookingRequests;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CampusVenue.Api.Infrastructure.Development;

internal sealed record DemoSeedInputAccount(string Email, string Password, bool ResetIfExists = false);

internal sealed record DemoSeedInput(
    bool ResetPasswords,
    List<DemoSeedInputAccount> Accounts
);

internal static class DemoDataSeeder
{
    private static readonly TimeSpan SriLankaOffset = TimeSpan.FromHours(5.5);

    private static readonly JsonSerializerOptions InputJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private sealed record AccountSpec(
        string Email,
        string? Role,
        string PersonaDescription
    );

    private static readonly IReadOnlyList<AccountSpec> AccountSpecs =
    [
        new("uniadmin@demo.campus.internal", CampusRoles.UniversityAdmin, "University Administrator (MFA enrollment required via normal UI)"),
        new("facility.central@demo.campus.internal", CampusRoles.FacilityAdmin, "Central & Engineering Facility Manager"),
        new("facility.arts@demo.campus.internal", CampusRoles.FacilityAdmin, "Humanities & Student Center Facility Manager"),
        new("coordinator.tech@demo.campus.internal", CampusRoles.EventCoordinator, "Engineering & Tech Event Coordinator"),
        new("coordinator.culture@demo.campus.internal", CampusRoles.EventCoordinator, "Cultural & Academic Event Coordinator"),
        new("requester.student@demo.campus.internal", CampusRoles.EventCoordinator, "Student Society Booking Requester"),
        new("participant@demo.campus.internal", null, "Standard University Participant / Attendee"),
        new("staff.candidate@demo.campus.internal", null, "Standard Participant (candidate for User Management role assignment)")
    ];

    public static async Task<int> ExecuteAsync(
        IServiceProvider services,
        string manifestPath,
        string? inputFilePath,
        bool dryRun,
        ILogger logger,
        CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var sp = scope.ServiceProvider;
        var dbContext = sp.GetRequiredService<CampusVenueDbContext>();

        await DemoDatabaseGuard.VerifyLiveDatabaseAsync(dbContext, cancellationToken);

        var pendingMigrations = (await dbContext.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
        if (pendingMigrations.Count > 0)
        {
            throw new InvalidOperationException(
                $"Database '{DemoDatabaseGuard.RequiredDatabaseName}' has pending migrations ({string.Join(", ", pendingMigrations)}). " +
                "Run 'dotnet ef database update --project backend/CampusVenue.Api' before seeding demo data.");
        }

        DemoSeedInput? input = null;
        if (!string.IsNullOrWhiteSpace(inputFilePath))
        {
            if (!File.Exists(inputFilePath))
            {
                throw new FileNotFoundException($"Seed input file not found: '{inputFilePath}'.", inputFilePath);
            }

            var rawJson = await File.ReadAllTextAsync(inputFilePath, cancellationToken);
            input = JsonSerializer.Deserialize<DemoSeedInput>(rawJson, InputJsonOptions)
                ?? throw new InvalidOperationException("Failed to parse seed input JSON.");
        }

        if (dryRun)
        {
            await RunDryRunAsync(dbContext, manifestPath, cancellationToken);
            return 0;
        }

        if (input == null || input.Accounts == null || input.Accounts.Count == 0)
        {
            throw new InvalidOperationException(
                "No account credentials input supplied. Use .\\scripts\\seed-demo-data.ps1 so generated local credentials are provided safely.");
        }

        var accountInputByEmail = input.Accounts.ToDictionary(
            a => a.Email.Trim(),
            a => a,
            StringComparer.OrdinalIgnoreCase);

        foreach (var spec in AccountSpecs)
        {
            if (!accountInputByEmail.TryGetValue(spec.Email, out var accInput) || string.IsNullOrWhiteSpace(accInput.Password))
            {
                throw new InvalidOperationException($"Missing generated password in input for demo account '{spec.Email}'.");
            }
        }

        await IdentityRoleSeeder.SeedRolesAsync(services);

        var manifest = await DemoDataManifest.LoadAsync(manifestPath, cancellationToken)
            ?? new DemoDataManifest { TargetDatabase = DemoDatabaseGuard.RequiredDatabaseName };

        var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var claimsFactory = sp.GetRequiredService<IUserClaimsPrincipalFactory<ApplicationUser>>();
        var availabilityService = sp.GetRequiredService<AvailabilityService>();
        var confirmationService = sp.GetRequiredService<BookingConfirmationService>();
        var eventManagementService = sp.GetRequiredService<EventManagementService>();
        var eventSessionService = sp.GetRequiredService<EventSessionService>();
        var registerForEventService = sp.GetRequiredService<RegisterForEventService>();
        var cancelRegistrationService = sp.GetRequiredService<CancelRegistrationService>();
        var mediaStorage = sp.GetRequiredService<IMediaStorage>();

        // 1. Provision Identity accounts using UserManager & OperatorRoleProvisioner
        var usersByEmail = new Dictionary<string, ApplicationUser>(StringComparer.OrdinalIgnoreCase);
        foreach (var spec in AccountSpecs)
        {
            var accInput = accountInputByEmail[spec.Email];
            var user = await EnsureAccountAsync(
                sp,
                userManager,
                spec,
                accInput.Password,
                input.ResetPasswords || accInput.ResetIfExists,
                manifest);
            usersByEmail[spec.Email] = user;
        }

        var uniAdmin = usersByEmail["uniadmin@demo.campus.internal"];
        var facilityCentral = usersByEmail["facility.central@demo.campus.internal"];
        var facilityArts = usersByEmail["facility.arts@demo.campus.internal"];
        var coordTech = usersByEmail["coordinator.tech@demo.campus.internal"];
        var coordCulture = usersByEmail["coordinator.culture@demo.campus.internal"];
        var requesterStudent = usersByEmail["requester.student@demo.campus.internal"];

        // 2. Equipment & Accessibility Catalogs
        var equipmentByCode = await EnsureEquipmentCatalogAsync(dbContext, manifest, cancellationToken);
        var accessibilityByCode = await EnsureAccessibilityCatalogAsync(dbContext, manifest, cancellationToken);

        // 3. University Buildings (4)
        var buildingsByCode = await EnsureBuildingsAsync(dbContext, manifest, cancellationToken);

        // 4. Venues (7 total: 6 active, 1 inactive)
        var venuesByCode = await EnsureVenuesAsync(dbContext, buildingsByCode, manifest, cancellationToken);

        // 5. Venue Managers
        await EnsureVenueManagersAsync(dbContext, venuesByCode, facilityCentral, facilityArts, manifest, cancellationToken);

        // 6. Venue Capabilities
        await EnsureVenueCapabilitiesAsync(dbContext, venuesByCode, equipmentByCode, accessibilityByCode, manifest, cancellationToken);

        // 7. Venue Media (via IMediaStorage)
        await EnsureVenueMediaAsync(dbContext, mediaStorage, venuesByCode, facilityCentral, facilityArts, manifest, cancellationToken);

        // 8. Verified Calendar Coverages & Calendar Blocks (aligned to SLT UTC+05:30)
        var baseSltDate = DateOnly.FromDateTime(DateTime.UtcNow.Add(SriLankaOffset).Date);
        await EnsureCalendarCoveragesAndBlocksAsync(
            dbContext,
            venuesByCode,
            facilityCentral,
            facilityArts,
            baseSltDate,
            manifest,
            cancellationToken);

        // 9. Booking Requests & Confirmed Reservations (via AvailabilityService + BookingConfirmationService)
        var bookingResults = await EnsureBookingRequestsAndReservationsAsync(
            dbContext,
            availabilityService,
            confirmationService,
            venuesByCode,
            usersByEmail,
            baseSltDate,
            manifest,
            cancellationToken);

        // 10. Phase 6 & Phase 7 Events, Admission Modes, Registrations & Digital Tickets
        var seededEvents = await EnsureEventsAsync(
            dbContext,
            claimsFactory,
            eventManagementService,
            eventSessionService,
            mediaStorage,
            bookingResults,
            usersByEmail,
            baseSltDate,
            manifest,
            cancellationToken);

        await EnsureRegistrationsAndTicketsAsync(
            dbContext,
            claimsFactory,
            registerForEventService,
            cancelRegistrationService,
            seededEvents,
            usersByEmail,
            manifest,
            cancellationToken);

        await manifest.SaveAsync(manifestPath, cancellationToken);

        logger.LogInformation(
            "Demo dataset seeded idempotently into '{Database}': {Users} users, {Buildings} buildings, {Venues} venues, {Bookings} booking requests, {Reservations} confirmed reservations, {Events} events, {Registrations} registrations, {Tickets} tickets.",
            DemoDatabaseGuard.RequiredDatabaseName,
            manifest.UserIds.Count,
            manifest.BuildingIds.Count,
            manifest.VenueIds.Count,
            manifest.BookingRequestIds.Count,
            manifest.ConfirmedReservationIds.Count,
            manifest.EventIds.Count,
            manifest.EventRegistrationIds.Count,
            manifest.EventTicketIds.Count);

        return 0;
    }

    private static async Task RunDryRunAsync(
        CampusVenueDbContext dbContext,
        string manifestPath,
        CancellationToken cancellationToken)
    {
        var manifest = await DemoDataManifest.LoadAsync(manifestPath, cancellationToken);

        var emails = AccountSpecs.Select(a => a.Email.ToUpperInvariant()).ToList();
        var existingUsers = await dbContext.Users
            .AsNoTracking()
            .Where(u => u.NormalizedEmail != null && emails.Contains(u.NormalizedEmail))
            .CountAsync(cancellationToken);

        var buildingCodes = new[] { "ENG-TECH", "SEN-HALL", "HUM-BLK", "ST-INNOV" };
        var existingBuildings = await dbContext.Buildings
            .AsNoTracking()
            .Where(b => buildingCodes.Contains(b.Code))
            .CountAsync(cancellationToken);

        var venueCodes = new[] { "SEN-AUD-01", "ENG-LT-A", "ENG-LAB-202", "HUM-SEM-204", "INNOV-MPH-01", "ST-PAV-02", "HUM-ARCH-99" };
        var existingVenues = await dbContext.Venues
            .AsNoTracking()
            .Where(v => venueCodes.Contains(v.Code))
            .CountAsync(cancellationToken);

        var bookingKeys = Enumerable.Range(1, 18).Select(i => $"demo-seed-br-{i:00}").ToList();
        var existingBookings = await dbContext.VenueBookingRequests
            .AsNoTracking()
            .Where(r => r.IdempotencyKey != null && bookingKeys.Contains(r.IdempotencyKey))
            .CountAsync(cancellationToken);

        Console.WriteLine($"[DRY RUN] Target database verified: '{DemoDatabaseGuard.RequiredDatabaseName}'");
        Console.WriteLine($"[DRY RUN] Existing manifest: {(manifest != null ? manifestPath : "<none>")}");
        Console.WriteLine($"[DRY RUN] Demo accounts: {existingUsers}/{AccountSpecs.Count} already present, {AccountSpecs.Count - existingUsers} would be created.");
        Console.WriteLine($"[DRY RUN] Demo buildings: {existingBuildings}/4 already present, {4 - existingBuildings} would be created.");
        Console.WriteLine($"[DRY RUN] Demo venues: {existingVenues}/7 already present, {7 - existingVenues} would be created.");
        Console.WriteLine($"[DRY RUN] Demo booking requests: {existingBookings}/18 already present, {18 - existingBookings} would be created.");
        Console.WriteLine($"[DRY RUN] Tracked demo events/registrations/tickets: {manifest?.EventIds.Count ?? 0} / {manifest?.EventRegistrationIds.Count ?? 0} / {manifest?.EventTicketIds.Count ?? 0}");
        Console.WriteLine("[DRY RUN] No database or storage changes were made.");
    }

    private static async Task<ApplicationUser> EnsureAccountAsync(
        IServiceProvider sp,
        UserManager<ApplicationUser> userManager,
        AccountSpec spec,
        string password,
        bool resetPasswords,
        DemoDataManifest manifest)
    {
        var user = await userManager.FindByEmailAsync(spec.Email);
        var createdNow = false;

        if (user == null)
        {
            user = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                UserName = spec.Email,
                Email = spec.Email,
                EmailConfirmed = true,
                LockoutEnabled = true,
                TwoFactorEnabled = false,
                CreatedAtUtc = DateTime.UtcNow
            };

            var createResult = await userManager.CreateAsync(user, password);
            if (!createResult.Succeeded)
            {
                var errors = string.Join("; ", createResult.Errors.Select(e => e.Description));
                throw new InvalidOperationException($"Failed to create demo user '{spec.Email}': {errors}");
            }

            createdNow = true;
        }
        else
        {
            if (!user.EmailConfirmed)
            {
                user.EmailConfirmed = true;
                await userManager.UpdateAsync(user);
            }

            if (resetPasswords)
            {
                var resetToken = await userManager.GeneratePasswordResetTokenAsync(user);
                var resetResult = await userManager.ResetPasswordAsync(user, resetToken, password);
                if (!resetResult.Succeeded)
                {
                    var errors = string.Join("; ", resetResult.Errors.Select(e => e.Description));
                    throw new InvalidOperationException($"Failed to reset password for '{spec.Email}': {errors}");
                }

                await userManager.SetLockoutEndDateAsync(user, null);
                await userManager.ResetAccessFailedCountAsync(user);
            }
        }

        if (string.Equals(spec.Role, CampusRoles.UniversityAdmin, StringComparison.Ordinal))
        {
            var grantResult = await OperatorRoleProvisioner.GrantUniversityAdminAsync(sp, spec.Email);
            if (!grantResult.Succeeded)
            {
                throw new InvalidOperationException($"Failed to grant UniversityAdmin to '{spec.Email}': {grantResult.Error}");
            }
        }
        else if (!string.IsNullOrWhiteSpace(spec.Role))
        {
            if (!await userManager.IsInRoleAsync(user, spec.Role))
            {
                var addRoleResult = await userManager.AddToRoleAsync(user, spec.Role);
                if (!addRoleResult.Succeeded)
                {
                    var errors = string.Join("; ", addRoleResult.Errors.Select(e => e.Description));
                    throw new InvalidOperationException($"Failed to assign role '{spec.Role}' to '{spec.Email}': {errors}");
                }
            }
        }

        var actualRoles = await userManager.GetRolesAsync(user);
        IReadOnlyList<string> effectiveRoles = actualRoles.Count > 0 ? actualRoles.ToList() : [CampusRoles.Participant];

        if (createdNow || manifest.UserIds.Contains(user.Id))
        {
            manifest.UpsertUser(user.Id, spec.Email, effectiveRoles);
        }
        else
        {
            manifest.UpsertUser(user.Id, spec.Email, effectiveRoles);
        }

        return user;
    }

    private static async Task<Dictionary<string, EquipmentType>> EnsureEquipmentCatalogAsync(
        CampusVenueDbContext dbContext,
        DemoDataManifest manifest,
        CancellationToken cancellationToken)
    {
        var specs = new (string Code, string Name, string Description)[]
        {
            ("PROJ-4K", "4K Laser Projector", "High-lumen WUXGA/4K projection system with HDMI and wireless presentation bridge."),
            ("MIC-WL", "Wireless Handheld Microphone", "UHF diversity handheld or lapel wireless microphone kit."),
            ("CAM-REC", "Lecture Capture Camera System", "PTZ auto-tracking recording camera with HDMI/USB streaming feed."),
            ("AUD-PA", "PA Sound & Mixer Array", "Multi-channel digital audio console with line-array main speakers."),
            ("POD-SMART", "Interactive Smart Podium", "Touch-enabled lectern with dual confidence monitors and timer."),
            ("PART-ACOUSTIC", "Movable Acoustic Partition", "Sound-dampening modular divider for breakout workshop zones.")
        };

        var codes = specs.Select(s => s.Code).ToList();
        var existing = await dbContext.EquipmentTypes
            .Where(e => codes.Contains(e.Code))
            .ToDictionaryAsync(e => e.Code, StringComparer.OrdinalIgnoreCase, cancellationToken);

        var now = DateTime.UtcNow;
        foreach (var (code, name, desc) in specs)
        {
            if (!existing.TryGetValue(code, out var entity))
            {
                entity = new EquipmentType
                {
                    Id = Guid.NewGuid(),
                    Code = code,
                    Name = name,
                    Description = desc,
                    IsActive = true,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                dbContext.EquipmentTypes.Add(entity);
                existing[code] = entity;
            }
            DemoDataManifest.AddDistinct(manifest.EquipmentTypeIds, entity.Id);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return existing;
    }

    private static async Task<Dictionary<string, AccessibilityFeature>> EnsureAccessibilityCatalogAsync(
        CampusVenueDbContext dbContext,
        DemoDataManifest manifest,
        CancellationToken cancellationToken)
    {
        var specs = new (string Code, string Name, string Description)[]
        {
            ("ACC-STEPFREE", "Step-Free Wheelchair Access", "Ramp or grade-level entry route from campus pathways to seating floor."),
            ("ACC-ELEVATOR", "Accessible Elevator Nearby", "Passenger elevator serving all venue levels with tactile signage."),
            ("ACC-HEARING-LOOP", "Hearing Induction Loop", "T-coil assistive listening coverage across primary seating rows."),
            ("ACC-WHEELCHAIR-BAYS", "Reserved Wheelchair Seating Bays", "Dedicated companion seating spaces with unobstructed sightlines."),
            ("ACC-RESTROOM", "Accessible Restroom Proximity", "Single-user accessible restroom within 30 meters on the same floor.")
        };

        var codes = specs.Select(s => s.Code).ToList();
        var existing = await dbContext.AccessibilityFeatures
            .Where(a => codes.Contains(a.Code))
            .ToDictionaryAsync(a => a.Code, StringComparer.OrdinalIgnoreCase, cancellationToken);

        var now = DateTime.UtcNow;
        foreach (var (code, name, desc) in specs)
        {
            if (!existing.TryGetValue(code, out var entity))
            {
                entity = new AccessibilityFeature
                {
                    Id = Guid.NewGuid(),
                    Code = code,
                    Name = name,
                    Description = desc,
                    IsActive = true,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                dbContext.AccessibilityFeatures.Add(entity);
                existing[code] = entity;
            }
            DemoDataManifest.AddDistinct(manifest.AccessibilityFeatureIds, entity.Id);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return existing;
    }

    private static async Task<Dictionary<string, Building>> EnsureBuildingsAsync(
        CampusVenueDbContext dbContext,
        DemoDataManifest manifest,
        CancellationToken cancellationToken)
    {
        var specs = new (string Code, string Name)[]
        {
            ("ENG-TECH", "Engineering & Technology Complex"),
            ("SEN-HALL", "Senate & Central Administration Hall"),
            ("HUM-BLK", "Faculty of Humanities & Social Sciences"),
            ("ST-INNOV", "Student Activities & Innovation Center")
        };

        var codes = specs.Select(s => s.Code).ToList();
        var existing = await dbContext.Buildings
            .Where(b => codes.Contains(b.Code))
            .ToDictionaryAsync(b => b.Code, StringComparer.OrdinalIgnoreCase, cancellationToken);

        var now = DateTime.UtcNow;
        foreach (var (code, name) in specs)
        {
            if (!existing.TryGetValue(code, out var entity))
            {
                entity = new Building
                {
                    Id = Guid.NewGuid(),
                    Code = code,
                    Name = name,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                dbContext.Buildings.Add(entity);
                existing[code] = entity;
            }
            DemoDataManifest.AddDistinct(manifest.BuildingIds, entity.Id);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return existing;
    }

    private static async Task<Dictionary<string, Venue>> EnsureVenuesAsync(
        CampusVenueDbContext dbContext,
        IReadOnlyDictionary<string, Building> buildings,
        DemoDataManifest manifest,
        CancellationToken cancellationToken)
    {
        var specs = new[]
        {
            new
            {
                Code = "SEN-AUD-01",
                Name = "Senate Main Auditorium",
                BuildingCode = "SEN-HALL",
                Type = "Central",
                ManagingUnit = "Central Facilities & Convocation Office",
                Capacity = 450,
                OpStart = new TimeOnly(8, 0),
                OpEnd = new TimeOnly(21, 0),
                MinNotice = 72,
                Setup = 45,
                Cleanup = 30,
                MaxHours = 8,
                RequiresApproval = true,
                IsActive = true,
                Rules = "1. Food and beverages are prohibited inside the tiered seating gallery.\n2. Events over 250 attendees require Student Welfare and Security Marshal sign-off.\n3. AV technician briefing must conclude 30 minutes prior to doors opening."
            },
            new
            {
                Code = "ENG-LT-A",
                Name = "Engineering Lecture Theater A",
                BuildingCode = "ENG-TECH",
                Type = "Departmental",
                ManagingUnit = "Faculty of Engineering",
                Capacity = 180,
                OpStart = new TimeOnly(8, 0),
                OpEnd = new TimeOnly(19, 0),
                MinNotice = 24,
                Setup = 20,
                Cleanup = 15,
                MaxHours = 6,
                RequiresApproval = false,
                IsActive = true,
                Rules = "1. Power down projector and smart podium after session end.\n2. Keep aisle emergency exits clear at all times."
            },
            new
            {
                Code = "ENG-LAB-202",
                Name = "AI & Robotics Collaboration Lab",
                BuildingCode = "ENG-TECH",
                Type = "Departmental",
                ManagingUnit = "Department of Computer Science & Engineering",
                Capacity = 60,
                OpStart = new TimeOnly(8, 30),
                OpEnd = new TimeOnly(20, 0),
                MinNotice = 24,
                Setup = 30,
                Cleanup = 20,
                MaxHours = 5,
                RequiresApproval = false,
                IsActive = true,
                Rules = "1. No open liquids near laboratory workbenches or GPU stations.\n2. Return power strips and demonstration kits to lab lockers."
            },
            new
            {
                Code = "HUM-SEM-204",
                Name = "Humanities Seminar Room 204",
                BuildingCode = "HUM-BLK",
                Type = "Departmental",
                ManagingUnit = "Faculty of Humanities & Social Sciences",
                Capacity = 45,
                OpStart = new TimeOnly(8, 0),
                OpEnd = new TimeOnly(18, 0),
                MinNotice = 12,
                Setup = 15,
                Cleanup = 15,
                MaxHours = 4,
                RequiresApproval = false,
                IsActive = true,
                Rules = "1. Restore seminar circle seating layout before leaving.\n2. Acoustic corridor rules apply while adjacent tutorials are in session."
            },
            new
            {
                Code = "INNOV-MPH-01",
                Name = "Student Innovation Multipurpose Hall",
                BuildingCode = "ST-INNOV",
                Type = "Central",
                ManagingUnit = "Student Welfare & Societies Division",
                Capacity = 240,
                OpStart = new TimeOnly(8, 0),
                OpEnd = new TimeOnly(22, 0),
                MinNotice = 48,
                Setup = 30,
                Cleanup = 30,
                MaxHours = 8,
                RequiresApproval = true,
                IsActive = true,
                Rules = "1. Amplified sound must remain below 80 dB after 19:00.\n2. Student societies must leave staging floor swept and cleared of banners."
            },
            new
            {
                Code = "ST-PAV-02",
                Name = "Annex Courtyard Seminar Pavilion",
                BuildingCode = "ST-INNOV",
                Type = "Departmental",
                ManagingUnit = "Student Activities Office",
                Capacity = 100,
                OpStart = new TimeOnly(7, 0),
                OpEnd = new TimeOnly(17, 0),
                MinNotice = 24,
                Setup = 15,
                Cleanup = 15,
                MaxHours = 4,
                RequiresApproval = false,
                IsActive = true,
                Rules = "1. Semi-outdoor pavilion; weather contingency plans recommended.\n2. Verify active term timetable coverage before confirming bookings."
            },
            new
            {
                Code = "HUM-ARCH-99",
                Name = "Old Library Reading Room (Renovation)",
                BuildingCode = "HUM-BLK",
                Type = "Departmental",
                ManagingUnit = "Faculty of Humanities & Social Sciences",
                Capacity = 35,
                OpStart = new TimeOnly(8, 0),
                OpEnd = new TimeOnly(17, 0),
                MinNotice = 24,
                Setup = 15,
                Cleanup = 15,
                MaxHours = 4,
                RequiresApproval = false,
                IsActive = false,
                Rules = "Temporarily inactive during structural ceiling refurbishment."
            }
        };

        var codes = specs.Select(s => s.Code).ToList();
        var existing = await dbContext.Venues
            .Where(v => codes.Contains(v.Code))
            .ToDictionaryAsync(v => v.Code, StringComparer.OrdinalIgnoreCase, cancellationToken);

        var now = DateTime.UtcNow;
        foreach (var s in specs)
        {
            if (!existing.TryGetValue(s.Code, out var venue))
            {
                venue = new Venue
                {
                    Id = Guid.NewGuid(),
                    BuildingId = buildings[s.BuildingCode].Id,
                    Name = s.Name,
                    Code = s.Code,
                    Type = s.Type,
                    ManagingUnit = s.ManagingUnit,
                    Capacity = s.Capacity,
                    OperatingHoursStart = s.OpStart,
                    OperatingHoursEnd = s.OpEnd,
                    MinNoticeHours = s.MinNotice,
                    DefaultSetupMinutes = s.Setup,
                    DefaultCleanupMinutes = s.Cleanup,
                    MaxBookingHours = s.MaxHours,
                    RequiresEventApproval = s.RequiresApproval,
                    GeneralRules = s.Rules,
                    IsActive = s.IsActive,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                dbContext.Venues.Add(venue);
                existing[s.Code] = venue;
            }
            DemoDataManifest.AddDistinct(manifest.VenueIds, venue.Id);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return existing;
    }

    private static async Task EnsureVenueManagersAsync(
        CampusVenueDbContext dbContext,
        IReadOnlyDictionary<string, Venue> venues,
        ApplicationUser facilityCentral,
        ApplicationUser facilityArts,
        DemoDataManifest manifest,
        CancellationToken cancellationToken)
    {
        var assignments = new (string VenueCode, ApplicationUser Manager)[]
        {
            ("SEN-AUD-01", facilityCentral),
            ("ENG-LT-A", facilityCentral),
            ("ENG-LAB-202", facilityCentral),
            ("HUM-SEM-204", facilityArts),
            ("INNOV-MPH-01", facilityArts),
            ("ST-PAV-02", facilityArts),
            ("HUM-ARCH-99", facilityArts)
        };

        var venueIds = venues.Values.Select(v => v.Id).ToList();
        var existingPairs = await dbContext.VenueManagers
            .Where(vm => venueIds.Contains(vm.VenueId))
            .Select(vm => new { vm.VenueId, vm.UserId })
            .ToListAsync(cancellationToken);

        var existingSet = existingPairs.Select(x => (x.VenueId, x.UserId)).ToHashSet();
        var now = DateTime.UtcNow;

        foreach (var (venueCode, manager) in assignments)
        {
            var venueId = venues[venueCode].Id;
            if (!existingSet.Contains((venueId, manager.Id)))
            {
                dbContext.VenueManagers.Add(new VenueManager
                {
                    VenueId = venueId,
                    UserId = manager.Id,
                    AssignedAtUtc = now
                });
            }
            manifest.AddVenueManager(venueId, manager.Id);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static async Task EnsureVenueCapabilitiesAsync(
        CampusVenueDbContext dbContext,
        IReadOnlyDictionary<string, Venue> venues,
        IReadOnlyDictionary<string, EquipmentType> equipment,
        IReadOnlyDictionary<string, AccessibilityFeature> accessibility,
        DemoDataManifest manifest,
        CancellationToken cancellationToken)
    {
        var equipmentAssignments = new (string VenueCode, string EqCode, int Qty, string Notes)[]
        {
            ("SEN-AUD-01", "PROJ-4K", 2, "Dual main screen ceiling laser projectors"),
            ("SEN-AUD-01", "MIC-WL", 6, "4 handheld + 2 lapel transmitters"),
            ("SEN-AUD-01", "CAM-REC", 2, "Rear balcony + stage PTZ capture"),
            ("SEN-AUD-01", "AUD-PA", 1, "32-channel digital console + main array"),
            ("SEN-AUD-01", "POD-SMART", 1, "Main stage height-adjustable podium"),

            ("ENG-LT-A", "PROJ-4K", 1, "Central ceiling laser projector"),
            ("ENG-LT-A", "MIC-WL", 2, "Dual lectern wireless microphones"),
            ("ENG-LT-A", "CAM-REC", 1, "Automated lecture capture camera"),
            ("ENG-LT-A", "POD-SMART", 1, "Touch annotation lectern"),

            ("ENG-LAB-202", "PROJ-4K", 1, "Wide-throw collaboration wall projector"),
            ("ENG-LAB-202", "POD-SMART", 1, "Instructor demo station"),

            ("HUM-SEM-204", "MIC-WL", 1, "Portable seminar mic"),
            ("HUM-SEM-204", "PART-ACOUSTIC", 1, "Foldable acoustic screen"),

            ("INNOV-MPH-01", "PROJ-4K", 1, "Portable high-brightness hall projector"),
            ("INNOV-MPH-01", "MIC-WL", 4, "Multi-speaker panel microphone kit"),
            ("INNOV-MPH-01", "AUD-PA", 1, "Event PA system with stage monitors"),
            ("INNOV-MPH-01", "PART-ACOUSTIC", 2, "Breakout zone dividers"),

            ("ST-PAV-02", "MIC-WL", 2, "Battery-powered outdoor wireless mics")
        };

        var venueIds = venues.Values.Select(v => v.Id).ToList();
        var existingEq = await dbContext.VenueEquipments
            .Where(ve => venueIds.Contains(ve.VenueId))
            .ToListAsync(cancellationToken);
        var existingEqKeys = existingEq.ToDictionary(x => (x.VenueId, x.EquipmentTypeId));

        var now = DateTime.UtcNow;
        foreach (var (venueCode, eqCode, qty, notes) in equipmentAssignments)
        {
            var venueId = venues[venueCode].Id;
            var eqId = equipment[eqCode].Id;
            if (!existingEqKeys.TryGetValue((venueId, eqId), out var entity))
            {
                entity = new VenueEquipment
                {
                    Id = Guid.NewGuid(),
                    VenueId = venueId,
                    EquipmentTypeId = eqId,
                    Quantity = qty,
                    Notes = notes,
                    AssignedAtUtc = now,
                    UpdatedAtUtc = now
                };
                dbContext.VenueEquipments.Add(entity);
            }
            DemoDataManifest.AddDistinct(manifest.VenueEquipmentIds, entity.Id);
        }

        var accAssignments = new (string VenueCode, string AccCode, string Notes)[]
        {
            ("SEN-AUD-01", "ACC-STEPFREE", "South foyer ramp to auditorium floor"),
            ("SEN-AUD-01", "ACC-ELEVATOR", "Central elevator serving ground and balcony"),
            ("SEN-AUD-01", "ACC-HEARING-LOOP", "Covers rows A through L"),
            ("SEN-AUD-01", "ACC-WHEELCHAIR-BAYS", "6 bays with companion seating"),
            ("SEN-AUD-01", "ACC-RESTROOM", "Adjacent to main lobby"),

            ("ENG-LT-A", "ACC-STEPFREE", "Ground level rear & front doors"),
            ("ENG-LT-A", "ACC-ELEVATOR", "Engineering West elevator"),
            ("ENG-LT-A", "ACC-RESTROOM", "15m down ground corridor"),

            ("ENG-LAB-202", "ACC-STEPFREE", "Level threshold from 2nd floor corridor"),
            ("ENG-LAB-202", "ACC-ELEVATOR", "Engineering East elevator"),

            ("HUM-SEM-204", "ACC-STEPFREE", "Level courtyard ramp"),
            ("HUM-SEM-204", "ACC-RESTROOM", "Adjacent Humanities Wing"),

            ("INNOV-MPH-01", "ACC-STEPFREE", "Step-free atrium entrance"),
            ("INNOV-MPH-01", "ACC-WHEELCHAIR-BAYS", "4 flexible floor bays"),
            ("INNOV-MPH-01", "ACC-RESTROOM", "Inside Student Center foyer"),

            ("ST-PAV-02", "ACC-STEPFREE", "Paved courtyard entry")
        };

        var existingAcc = await dbContext.VenueAccessibilityFeatures
            .Where(va => venueIds.Contains(va.VenueId))
            .ToListAsync(cancellationToken);
        var existingAccKeys = existingAcc.ToDictionary(x => (x.VenueId, x.AccessibilityFeatureId));

        foreach (var (venueCode, accCode, notes) in accAssignments)
        {
            var venueId = venues[venueCode].Id;
            var accId = accessibility[accCode].Id;
            if (!existingAccKeys.TryGetValue((venueId, accId), out var entity))
            {
                entity = new VenueAccessibilityFeature
                {
                    Id = Guid.NewGuid(),
                    VenueId = venueId,
                    AccessibilityFeatureId = accId,
                    Notes = notes,
                    AssignedAtUtc = now,
                    UpdatedAtUtc = now
                };
                dbContext.VenueAccessibilityFeatures.Add(entity);
            }
            DemoDataManifest.AddDistinct(manifest.VenueAccessibilityFeatureIds, entity.Id);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static async Task EnsureVenueMediaAsync(
        CampusVenueDbContext dbContext,
        IMediaStorage mediaStorage,
        IReadOnlyDictionary<string, Venue> venues,
        ApplicationUser facilityCentral,
        ApplicationUser facilityArts,
        DemoDataManifest manifest,
        CancellationToken cancellationToken)
    {
        var specs = new[]
        {
            new
            {
                VenueCode = "SEN-AUD-01",
                FileName = "demo-sen-aud-interior.png",
                Category = VenueMediaCategories.Interior,
                Status = VenueMediaPublicationStatuses.Published,
                PreferCover = true,
                Caption = "Senate Main Auditorium tiered seating and acoustic canopy",
                AltText = "Interior wide view of Senate Main Auditorium seating",
                Uploader = facilityCentral,
                Colors = ((byte)30, (byte)58, (byte)138, (byte)79, (byte)70, (byte)229, (byte)245, (byte)158, (byte)11)
            },
            new
            {
                VenueCode = "SEN-AUD-01",
                FileName = "demo-sen-aud-stage.png",
                Category = VenueMediaCategories.Stage,
                Status = VenueMediaPublicationStatuses.Published,
                PreferCover = false,
                Caption = "Main stage dual projection screen and smart podium",
                AltText = "Main stage view of Senate Main Auditorium",
                Uploader = facilityCentral,
                Colors = ((byte)15, (byte)23, (byte)42, (byte)51, (byte)65, (byte)85, (byte)56, (byte)189, (byte)248)
            },
            new
            {
                VenueCode = "SEN-AUD-01",
                FileName = "demo-sen-aud-floorplan-draft.png",
                Category = VenueMediaCategories.FloorPlan,
                Status = VenueMediaPublicationStatuses.Draft,
                PreferCover = false,
                Caption = "Draft rigging & emergency egress layout (managers only)",
                AltText = "Draft floor plan of Senate Main Auditorium",
                Uploader = facilityCentral,
                Colors = ((byte)71, (byte)85, (byte)105, (byte)100, (byte)116, (byte)139, (byte)251, (byte)191, (byte)36)
            },
            new
            {
                VenueCode = "ENG-LT-A",
                FileName = "demo-eng-lta-interior.png",
                Category = VenueMediaCategories.Interior,
                Status = VenueMediaPublicationStatuses.Published,
                PreferCover = true,
                Caption = "Engineering Lecture Theater A main teaching gallery",
                AltText = "Interior view of Engineering Lecture Theater A",
                Uploader = facilityCentral,
                Colors = ((byte)6, (byte)78, (byte)59, (byte)16, (byte)185, (byte)129, (byte)167, (byte)243, (byte)208)
            },
            new
            {
                VenueCode = "INNOV-MPH-01",
                FileName = "demo-innov-mph-exterior.png",
                Category = VenueMediaCategories.Exterior,
                Status = VenueMediaPublicationStatuses.Published,
                PreferCover = true,
                Caption = "Student Innovation Center glass atrium & multipurpose hall entrance",
                AltText = "Exterior entrance to Student Innovation Multipurpose Hall",
                Uploader = facilityArts,
                Colors = ((byte)124, (byte)45, (byte)18, (byte)234, (byte)88, (byte)12, (byte)253, (byte)186, (byte)116)
            }
        };

        var venueIds = specs.Select(s => venues[s.VenueCode].Id).Distinct().ToList();
        var existingMedia = await dbContext.VenueMedia
            .Where(m => venueIds.Contains(m.VenueId))
            .ToListAsync(cancellationToken);

        foreach (var s in specs)
        {
            var venue = venues[s.VenueCode];
            var venueMedia = existingMedia.Where(m => m.VenueId == venue.Id).ToList();
            var existingItem = venueMedia.FirstOrDefault(m => string.Equals(m.OriginalFileName, s.FileName, StringComparison.OrdinalIgnoreCase));
            if (existingItem != null)
            {
                DemoDataManifest.AddDistinct(manifest.VenueMediaIds, existingItem.Id);
                DemoDataManifest.AddDistinct(manifest.StorageKeys, existingItem.StorageKey);
                continue;
            }

            const int width = 640;
            const int height = 360;
            var pngBytes = DemoPngGenerator.CreateGradientBanner(
                width,
                height,
                (s.Colors.Item1, s.Colors.Item2, s.Colors.Item3),
                (s.Colors.Item4, s.Colors.Item5, s.Colors.Item6),
                (s.Colors.Item7, s.Colors.Item8, s.Colors.Item9));

            var storageKey = ImageUploadValidator.GenerateStorageKey("venues", venue.Id, ".png");
            await using (var ms = new MemoryStream(pngBytes))
            {
                await mediaStorage.SaveAsync(storageKey, ms, "image/png", pngBytes.Length, cancellationToken);
            }

            var nextSortOrder = venueMedia.Count == 0 ? 0 : venueMedia.Max(m => m.SortOrder) + 1;
            var hasCover = venueMedia.Any(m => m.IsCover);
            var isCover = s.PreferCover &&
                          !hasCover &&
                          string.Equals(s.Status, VenueMediaPublicationStatuses.Published, StringComparison.Ordinal);

            var now = DateTime.UtcNow;
            var entity = new VenueMedia
            {
                Id = Guid.NewGuid(),
                VenueId = venue.Id,
                OriginalFileName = s.FileName,
                StorageKey = storageKey,
                ContentType = "image/png",
                SizeBytes = pngBytes.Length,
                Width = width,
                Height = height,
                SortOrder = nextSortOrder,
                IsCover = isCover,
                Caption = s.Caption,
                AltText = s.AltText,
                Category = s.Category,
                PublicationStatus = s.Status,
                UploadedByUserId = s.Uploader.Id,
                UploadedAtUtc = now,
                UpdatedAtUtc = now
            };

            dbContext.VenueMedia.Add(entity);
            existingMedia.Add(entity);
            DemoDataManifest.AddDistinct(manifest.VenueMediaIds, entity.Id);
            DemoDataManifest.AddDistinct(manifest.StorageKeys, storageKey);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static async Task EnsureCalendarCoveragesAndBlocksAsync(
        CampusVenueDbContext dbContext,
        IReadOnlyDictionary<string, Venue> venues,
        ApplicationUser facilityCentral,
        ApplicationUser facilityArts,
        DateOnly baseSltDate,
        DemoDataManifest manifest,
        CancellationToken cancellationToken)
    {
        var coverageSpecs = new[]
        {
            new
            {
                VenueCode = "SEN-AUD-01",
                SourceName = "Central Academic & Convocation Master Calendar",
                SourceRef = "DEMO-SEED-COV-SEN-2026",
                From = DateTime.UtcNow.Date.AddDays(-14),
                To = DateTime.UtcNow.Date.AddDays(90),
                Verifier = facilityCentral,
                Notes = "Demo verified coverage through next 90 days."
            },
            new
            {
                VenueCode = "ENG-LT-A",
                SourceName = "Faculty of Engineering Timetable Feed",
                SourceRef = "DEMO-SEED-COV-ENGLTA-2026",
                From = DateTime.UtcNow.Date.AddDays(-14),
                To = DateTime.UtcNow.Date.AddDays(90),
                Verifier = facilityCentral,
                Notes = "Demo verified engineering lecture schedule."
            },
            new
            {
                VenueCode = "ENG-LAB-202",
                SourceName = "CSE Department Lab Reservation Log",
                SourceRef = "DEMO-SEED-COV-LAB202-2026",
                From = DateTime.UtcNow.Date.AddDays(-14),
                To = DateTime.UtcNow.Date.AddDays(90),
                Verifier = facilityCentral,
                Notes = "Demo verified robotics lab schedule."
            },
            new
            {
                VenueCode = "HUM-SEM-204",
                SourceName = "Humanities Faculty Room Registry",
                SourceRef = "DEMO-SEED-COV-HUM204-2026",
                From = DateTime.UtcNow.Date.AddDays(-14),
                To = DateTime.UtcNow.Date.AddDays(90),
                Verifier = facilityArts,
                Notes = "Demo verified seminar room timetable."
            },
            new
            {
                VenueCode = "INNOV-MPH-01",
                SourceName = "Student Welfare Activities Calendar",
                SourceRef = "DEMO-SEED-COV-INNOV-2026",
                From = DateTime.UtcNow.Date.AddDays(-14),
                To = DateTime.UtcNow.Date.AddDays(90),
                Verifier = facilityArts,
                Notes = "Demo verified multipurpose hall bookings."
            },
            new
            {
                VenueCode = "ST-PAV-02",
                SourceName = "Student Activities Office Legacy Sheet",
                SourceRef = "DEMO-SEED-COV-STPAV-EXPIRED",
                From = DateTime.UtcNow.Date.AddDays(-45),
                To = DateTime.UtcNow.Date.AddDays(-1),
                Verifier = facilityArts,
                Notes = "Intentionally expired coverage to demonstrate 'Availability unverified' status for upcoming dates."
            }
        };

        var venueIds = venues.Values.Select(v => v.Id).ToList();
        var existingCoverages = await dbContext.VenueCalendarCoverages
            .Where(c => venueIds.Contains(c.VenueId))
            .ToListAsync(cancellationToken);

        var now = DateTime.UtcNow;
        foreach (var s in coverageSpecs)
        {
            var venueId = venues[s.VenueCode].Id;
            var cov = existingCoverages.FirstOrDefault(c => c.VenueId == venueId && string.Equals(c.SourceReference, s.SourceRef, StringComparison.Ordinal));
            if (cov == null)
            {
                cov = new VenueCalendarCoverage
                {
                    Id = Guid.NewGuid(),
                    VenueId = venueId,
                    SourceName = s.SourceName,
                    SourceReference = s.SourceRef,
                    CoversFromUtc = DateTime.SpecifyKind(s.From, DateTimeKind.Utc),
                    CoversToUtc = DateTime.SpecifyKind(s.To, DateTimeKind.Utc),
                    VerifiedByUserId = s.Verifier.Id,
                    VerifiedAtUtc = now,
                    Notes = s.Notes,
                    CreatedAtUtc = now
                };
                dbContext.VenueCalendarCoverages.Add(cov);
            }
            DemoDataManifest.AddDistinct(manifest.VenueCalendarCoverageIds, cov.Id);
        }

        var blockSpecs = new[]
        {
            new
            {
                VenueCode = "SEN-AUD-01",
                Title = "Demo: University Convocation Rehearsal & AV Calibration",
                BlockType = "Exam",
                StartUtc = FromSlt(baseSltDate.AddDays(5), new TimeOnly(9, 0)),
                EndUtc = FromSlt(baseSltDate.AddDays(5), new TimeOnly(12, 0)),
                Creator = facilityCentral
            },
            new
            {
                VenueCode = "ENG-LT-A",
                Title = "Demo: CS3040 Distributed Systems Lecture",
                BlockType = "Class",
                StartUtc = FromSlt(baseSltDate.AddDays(5), new TimeOnly(10, 0)),
                EndUtc = FromSlt(baseSltDate.AddDays(5), new TimeOnly(12, 0)),
                Creator = facilityCentral
            },
            new
            {
                VenueCode = "ENG-LAB-202",
                Title = "Demo: GPU Rack & Workbench Safety Inspection",
                BlockType = "Maintenance",
                StartUtc = FromSlt(baseSltDate.AddDays(8), new TimeOnly(14, 0)),
                EndUtc = FromSlt(baseSltDate.AddDays(8), new TimeOnly(17, 0)),
                Creator = facilityCentral
            },
            new
            {
                VenueCode = "HUM-SEM-204",
                Title = "Demo: HIST2110 Contemporary South Asian History",
                BlockType = "Class",
                StartUtc = FromSlt(baseSltDate.AddDays(10), new TimeOnly(9, 0)),
                EndUtc = FromSlt(baseSltDate.AddDays(10), new TimeOnly(11, 30)),
                Creator = facilityArts
            },
            new
            {
                VenueCode = "INNOV-MPH-01",
                Title = "Demo: Alumni Association Annual Reception",
                BlockType = "ExternalBooking",
                StartUtc = FromSlt(baseSltDate.AddDays(12), new TimeOnly(18, 0)),
                EndUtc = FromSlt(baseSltDate.AddDays(12), new TimeOnly(21, 0)),
                Creator = facilityArts
            }
        };

        var existingBlocks = await dbContext.VenueCalendarBlocks
            .Where(b => venueIds.Contains(b.VenueId))
            .ToListAsync(cancellationToken);

        foreach (var b in blockSpecs)
        {
            var venueId = venues[b.VenueCode].Id;
            var block = existingBlocks.FirstOrDefault(x => x.VenueId == venueId && string.Equals(x.Title, b.Title, StringComparison.Ordinal));
            if (block == null)
            {
                block = new VenueCalendarBlock
                {
                    Id = Guid.NewGuid(),
                    VenueId = venueId,
                    Title = b.Title,
                    BlockType = b.BlockType,
                    StartUtc = b.StartUtc,
                    EndUtc = b.EndUtc,
                    CreatedByUserId = b.Creator.Id,
                    CreatedAtUtc = now
                };
                dbContext.VenueCalendarBlocks.Add(block);
            }
            DemoDataManifest.AddDistinct(manifest.VenueCalendarBlockIds, block.Id);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private sealed record BookingSeedSpec(
        string Key,
        string VenueCode,
        string RequesterEmail,
        string ReviewerEmail,
        string EventTitle,
        string Description,
        int ExpectedAttendance,
        DateTime StartUtc,
        DateTime EndUtc,
        string TargetStatus,
        string? ReviewNotes = null,
        string? Conditions = null
    );

    private static async Task<Dictionary<string, VenueBookingRequest>> EnsureBookingRequestsAndReservationsAsync(
        CampusVenueDbContext dbContext,
        AvailabilityService availabilityService,
        BookingConfirmationService confirmationService,
        IReadOnlyDictionary<string, Venue> venues,
        IReadOnlyDictionary<string, ApplicationUser> usersByEmail,
        DateOnly baseSltDate,
        DemoDataManifest manifest,
        CancellationToken cancellationToken)
    {
        var specs = new List<BookingSeedSpec>
        {
            // 11 Confirmed reservations (7 back Events 1-6, 4 remain unlinked for coordinator testing)
            new("demo-seed-br-01", "SEN-AUD-01", "coordinator.tech@demo.campus.internal", "facility.central@demo.campus.internal",
                "Annual Engineering & AI Symposium 2026 - Main Hall",
                "Full-day main auditorium booking for keynote and industry panel sessions.", 380,
                FromSlt(baseSltDate.AddDays(6), new TimeOnly(9, 0)),
                FromSlt(baseSltDate.AddDays(6), new TimeOnly(16, 0)),
                BookingRequestStatus.Confirmed,
                ReviewNotes: "Approved with central AV technician assigned."),

            new("demo-seed-br-02", "ENG-LAB-202", "coordinator.tech@demo.campus.internal", "facility.central@demo.campus.internal",
                "Annual Engineering & AI Symposium 2026 - Robotics Workshop",
                "Day 2 hands-on autonomous robotics workshop in CSE lab.", 45,
                FromSlt(baseSltDate.AddDays(7), new TimeOnly(9, 30)),
                FromSlt(baseSltDate.AddDays(7), new TimeOnly(13, 30)),
                BookingRequestStatus.Confirmed,
                ReviewNotes: "Workbench power and safety briefing cleared."),

            new("demo-seed-br-03", "INNOV-MPH-01", "coordinator.culture@demo.campus.internal", "facility.arts@demo.campus.internal",
                "Campus Cultural Arts & Music Evening",
                "Evening cultural performances and student bands showcase.", 200,
                FromSlt(baseSltDate.AddDays(8), new TimeOnly(14, 30)),
                FromSlt(baseSltDate.AddDays(8), new TimeOnly(20, 30)),
                BookingRequestStatus.Confirmed,
                ReviewNotes: "Approved subject to standard 80 dB evening acoustic limit."),

            new("demo-seed-br-04", "ENG-LT-A", "coordinator.culture@demo.campus.internal", "facility.central@demo.campus.internal",
                "Leadership & Debate Society Invitational",
                "Inter-university parliamentary debate briefing and opening rounds.", 120,
                FromSlt(baseSltDate.AddDays(9), new TimeOnly(13, 30)),
                FromSlt(baseSltDate.AddDays(9), new TimeOnly(17, 0)),
                BookingRequestStatus.Confirmed,
                ReviewNotes: "Approved for afternoon lecture theater slot."),

            new("demo-seed-br-05", "INNOV-MPH-01", "coordinator.tech@demo.campus.internal", "facility.arts@demo.campus.internal",
                "Spring Hackathon Kickoff & Orientation",
                "Hackathon opening briefing, team formation, and mentor clinics.", 180,
                FromSlt(baseSltDate.AddDays(10), new TimeOnly(9, 0)),
                FromSlt(baseSltDate.AddDays(10), new TimeOnly(16, 0)),
                BookingRequestStatus.Confirmed,
                ReviewNotes: "Approved; auxiliary power distribution coordinated."),

            new("demo-seed-br-06", "HUM-SEM-204", "coordinator.tech@demo.campus.internal", "facility.arts@demo.campus.internal",
                "Academic Research Writing Bootcamp",
                "Interactive seminar on structuring peer-reviewed research papers.", 35,
                FromSlt(baseSltDate.AddDays(11), new TimeOnly(9, 30)),
                FromSlt(baseSltDate.AddDays(11), new TimeOnly(12, 30)),
                BookingRequestStatus.Confirmed,
                ReviewNotes: "Approved."),

            new("demo-seed-br-07", "ENG-LT-A", "coordinator.tech@demo.campus.internal", "facility.central@demo.campus.internal",
                "Cloud-Native Architecture Guest Lecture",
                "Unlinked confirmed reservation ready for creating a new event in the browser.", 140,
                FromSlt(baseSltDate.AddDays(12), new TimeOnly(9, 0)),
                FromSlt(baseSltDate.AddDays(12), new TimeOnly(12, 30)),
                BookingRequestStatus.Confirmed,
                ReviewNotes: "Approved for technical guest talk."),

            new("demo-seed-br-08", "ENG-LAB-202", "coordinator.tech@demo.campus.internal", "facility.central@demo.campus.internal",
                "Embedded Systems & Edge AI Clinic",
                "Unlinked secondary confirmed reservation for multi-reservation event attachment testing.", 40,
                FromSlt(baseSltDate.AddDays(13), new TimeOnly(14, 0)),
                FromSlt(baseSltDate.AddDays(13), new TimeOnly(17, 0)),
                BookingRequestStatus.Confirmed,
                ReviewNotes: "Approved."),

            new("demo-seed-br-09", "HUM-SEM-204", "requester.student@demo.campus.internal", "facility.arts@demo.campus.internal",
                "Student Literary Circle Reading Afternoon",
                "Unlinked confirmed reservation owned by student requester.", 30,
                FromSlt(baseSltDate.AddDays(17), new TimeOnly(14, 0)),
                FromSlt(baseSltDate.AddDays(17), new TimeOnly(16, 30)),
                BookingRequestStatus.Confirmed,
                ReviewNotes: "Approved."),

            new("demo-seed-br-10", "INNOV-MPH-01", "coordinator.culture@demo.campus.internal", "facility.arts@demo.campus.internal",
                "Annual University Photography & Design Expo",
                "Unlinked confirmed reservation owned by cultural coordinator.", 160,
                FromSlt(baseSltDate.AddDays(18), new TimeOnly(10, 0)),
                FromSlt(baseSltDate.AddDays(18), new TimeOnly(14, 0)),
                BookingRequestStatus.Confirmed,
                ReviewNotes: "Approved."),

            new("demo-seed-br-18", "ENG-LT-A", "coordinator.tech@demo.campus.internal", "facility.central@demo.campus.internal",
                "University AI Ethics & Policy Forum",
                "Confirmed morning lecture theater reservation for open registration forum.", 120,
                FromSlt(baseSltDate.AddDays(13), new TimeOnly(9, 0)),
                FromSlt(baseSltDate.AddDays(13), new TimeOnly(12, 0)),
                BookingRequestStatus.Confirmed,
                ReviewNotes: "Approved with lectern microphone and livestream recording feed."),

            // 1 AwaitingConfirmation (ready for requester.student to confirm in My Requests)
            new("demo-seed-br-11", "ENG-LAB-202", "requester.student@demo.campus.internal", "facility.central@demo.campus.internal",
                "Open-Source Linux InstallFest Workshop",
                "Approved request awaiting final confirmation by student organizer.", 45,
                FromSlt(baseSltDate.AddDays(16), new TimeOnly(10, 0)),
                FromSlt(baseSltDate.AddDays(16), new TimeOnly(13, 0)),
                BookingRequestStatus.AwaitingConfirmation,
                ReviewNotes: "Approved. Please confirm within 48 hours to lock the lab calendar."),

            // 1 ApprovedWithConditions (ready for requester.student to accept/decline conditions)
            new("demo-seed-br-12", "INNOV-MPH-01", "requester.student@demo.campus.internal", "facility.arts@demo.campus.internal",
                "Student Societies Joint Cultural Fair",
                "Multipurpose hall exhibition requiring acoustic and steward conditions.", 180,
                FromSlt(baseSltDate.AddDays(19), new TimeOnly(15, 0)),
                FromSlt(baseSltDate.AddDays(19), new TimeOnly(19, 0)),
                BookingRequestStatus.ApprovedWithConditions,
                ReviewNotes: "Conditionally approved pending steward roster acknowledgment.",
                Conditions: "Sound output must stay below 80 dB and two student safety stewards must remain at the atrium entrance throughout the event."),

            // 3 PendingReview (visible in Review Queue for facility.central and facility.arts)
            new("demo-seed-br-13", "SEN-AUD-01", "coordinator.culture@demo.campus.internal", "facility.central@demo.campus.internal",
                "Chancellor's Distinguished Lecture Series",
                "Pending auditorium review for distinguished visiting speaker.", 350,
                FromSlt(baseSltDate.AddDays(14), new TimeOnly(14, 0)),
                FromSlt(baseSltDate.AddDays(14), new TimeOnly(17, 0)),
                BookingRequestStatus.PendingReview),

            new("demo-seed-br-14", "ENG-LT-A", "requester.student@demo.campus.internal", "facility.central@demo.campus.internal",
                "Career Readiness & CV Clinic",
                "Pending engineering lecture theater review for alumni career panel.", 120,
                FromSlt(baseSltDate.AddDays(15), new TimeOnly(9, 30)),
                FromSlt(baseSltDate.AddDays(15), new TimeOnly(12, 0)),
                BookingRequestStatus.PendingReview),

            new("demo-seed-br-15", "INNOV-MPH-01", "coordinator.tech@demo.campus.internal", "facility.arts@demo.campus.internal",
                "University Startup Demo Day & Pitch Finals",
                "Pending review for startup showcase booths and pitch stage.", 200,
                FromSlt(baseSltDate.AddDays(20), new TimeOnly(9, 0)),
                FromSlt(baseSltDate.AddDays(20), new TimeOnly(13, 0)),
                BookingRequestStatus.PendingReview),

            // 2 Rejected requests (for rejected request inspection)
            new("demo-seed-br-16", "SEN-AUD-01", "coordinator.tech@demo.campus.internal", "facility.central@demo.campus.internal",
                "Mid-Week Tech Briefing (Conflicting Slot)",
                "Submitted prior to rehearsal notice; rejected due to convocation rehearsal.", 300,
                FromSlt(baseSltDate.AddDays(5), new TimeOnly(10, 0)),
                FromSlt(baseSltDate.AddDays(5), new TimeOnly(13, 0)),
                BookingRequestStatus.Rejected,
                ReviewNotes: "Rejected: Overlaps mandatory University Convocation Rehearsal & AV Calibration window."),

            new("demo-seed-br-17", "HUM-SEM-204", "requester.student@demo.campus.internal", "facility.arts@demo.campus.internal",
                "Student Drama Script Table Read",
                "Morning seminar request conflicting with scheduled history lecture.", 35,
                FromSlt(baseSltDate.AddDays(10), new TimeOnly(10, 0)),
                FromSlt(baseSltDate.AddDays(10), new TimeOnly(12, 0)),
                BookingRequestStatus.Rejected,
                ReviewNotes: "Rejected: Room is reserved for HIST2110 scheduled undergraduate lecture.")
        };

        var keys = specs.Select(s => s.Key).ToList();
        var existingByKey = await dbContext.VenueBookingRequests
            .Include(r => r.ConfirmedReservation)
            .Include(r => r.Notifications)
            .Where(r => r.IdempotencyKey != null && keys.Contains(r.IdempotencyKey))
            .ToDictionaryAsync(r => r.IdempotencyKey!, StringComparer.Ordinal, cancellationToken);

        var result = new Dictionary<string, VenueBookingRequest>(StringComparer.Ordinal);

        foreach (var spec in specs)
        {
            var venue = venues[spec.VenueCode];
            var requester = usersByEmail[spec.RequesterEmail];
            var reviewer = usersByEmail[spec.ReviewerEmail];

            if (!existingByKey.TryGetValue(spec.Key, out var booking))
            {
                // Verify availability via AvailabilityService for non-rejected slots before creating
                if (spec.TargetStatus != BookingRequestStatus.Rejected)
                {
                    var avail = await availabilityService.CheckAvailabilityAsync(
                        venue,
                        new CheckAvailabilityRequest(spec.StartUtc, spec.EndUtc, venue.DefaultSetupMinutes, venue.DefaultCleanupMinutes),
                        dbContext,
                        cancellationToken);

                    if (!avail.IsAvailable)
                    {
                        throw new InvalidOperationException(
                            $"Demo seed schedule error for '{spec.Key}' ({spec.VenueCode} {spec.StartUtc:u}..{spec.EndUtc:u}): {avail.Reason}");
                    }
                }

                var now = DateTime.UtcNow;
                var initialStatus = spec.TargetStatus == BookingRequestStatus.Confirmed
                    ? BookingRequestStatus.AwaitingConfirmation
                    : spec.TargetStatus;

                booking = new VenueBookingRequest
                {
                    Id = Guid.NewGuid(),
                    VenueId = venue.Id,
                    RequesterId = requester.Id,
                    EventTitle = spec.EventTitle,
                    Description = spec.Description,
                    ExpectedAttendance = spec.ExpectedAttendance,
                    EventStartUtc = spec.StartUtc,
                    EventEndUtc = spec.EndUtc,
                    SetupMinutes = venue.DefaultSetupMinutes,
                    CleanupMinutes = venue.DefaultCleanupMinutes,
                    Status = initialStatus,
                    ReviewNotes = spec.ReviewNotes,
                    Conditions = spec.Conditions,
                    ConditionsAccepted = null,
                    ReviewedByUserId = initialStatus == BookingRequestStatus.PendingReview ? null : reviewer.Id,
                    ReviewedAtUtc = initialStatus == BookingRequestStatus.PendingReview ? null : now,
                    IdempotencyKey = spec.Key,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };

                var notifications = BuildInitialNotifications(booking, venue, requester, reviewer, spec.TargetStatus, now);

                dbContext.VenueBookingRequests.Add(booking);
                dbContext.BookingNotifications.AddRange(notifications);
                await dbContext.SaveChangesAsync(cancellationToken);

                DemoDataManifest.AddDistinct(manifest.BookingRequestIds, booking.Id);
                foreach (var n in notifications)
                {
                    DemoDataManifest.AddDistinct(manifest.BookingNotificationIds, n.Id);
                }

                if (spec.TargetStatus == BookingRequestStatus.Confirmed)
                {
                    var confirmResult = await confirmationService.ConfirmAsync(booking.Id, requester.Id, cancellationToken);
                    if (confirmResult.Status != BookingConfirmationStatus.Success || confirmResult.BookingRequest?.ConfirmedReservation == null)
                    {
                        throw new InvalidOperationException(
                            $"Failed to confirm demo reservation '{spec.Key}': {confirmResult.ErrorMessage}");
                    }

                    booking = confirmResult.BookingRequest;
                    DemoDataManifest.AddDistinct(manifest.ConfirmedReservationIds, booking.ConfirmedReservation.Id);
                    foreach (var n in booking.Notifications)
                    {
                        DemoDataManifest.AddDistinct(manifest.BookingNotificationIds, n.Id);
                    }
                }

                existingByKey[spec.Key] = booking;
            }
            else
            {
                // Idempotent tracking for existing seeded records
                DemoDataManifest.AddDistinct(manifest.BookingRequestIds, booking.Id);
                foreach (var n in booking.Notifications)
                {
                    DemoDataManifest.AddDistinct(manifest.BookingNotificationIds, n.Id);
                }

                if (spec.TargetStatus == BookingRequestStatus.Confirmed &&
                    booking.Status == BookingRequestStatus.AwaitingConfirmation)
                {
                    var confirmResult = await confirmationService.ConfirmAsync(booking.Id, requester.Id, cancellationToken);
                    if (confirmResult.Status == BookingConfirmationStatus.Success && confirmResult.BookingRequest != null)
                    {
                        booking = confirmResult.BookingRequest;
                    }
                }

                if (booking.ConfirmedReservation != null)
                {
                    DemoDataManifest.AddDistinct(manifest.ConfirmedReservationIds, booking.ConfirmedReservation.Id);
                }
            }

            result[spec.Key] = booking;
        }

        return result;
    }

    private static List<BookingNotification> BuildInitialNotifications(
        VenueBookingRequest booking,
        Venue venue,
        ApplicationUser requester,
        ApplicationUser reviewer,
        string targetStatus,
        DateTime now)
    {
        var list = new List<BookingNotification>
        {
            new()
            {
                Id = Guid.NewGuid(),
                BookingRequestId = booking.Id,
                RecipientUserId = reviewer.Id,
                RecipientEmail = reviewer.Email ?? string.Empty,
                NotificationType = "ManagerReviewRequired",
                Subject = $"[CampusVenue] Action Required: New Booking Request for {venue.Name} - {booking.EventTitle}",
                BodyHtml = $"<p>Booking request submitted by {requester.Email} for {venue.Name}.</p>",
                SentAtUtc = now,
                CreatedAtUtc = now
            }
        };

        if (targetStatus is BookingRequestStatus.AwaitingConfirmation or BookingRequestStatus.Confirmed)
        {
            list.Add(new BookingNotification
            {
                Id = Guid.NewGuid(),
                BookingRequestId = booking.Id,
                RecipientUserId = requester.Id,
                RecipientEmail = requester.Email ?? string.Empty,
                NotificationType = "RequestApproved",
                Subject = $"[CampusVenue] Booking Request Approved: {booking.EventTitle}",
                BodyHtml = $"<p>Your booking request for {venue.Name} was approved by {reviewer.Email}.</p>",
                SentAtUtc = now,
                CreatedAtUtc = now
            });
        }
        else if (targetStatus == BookingRequestStatus.ApprovedWithConditions)
        {
            list.Add(new BookingNotification
            {
                Id = Guid.NewGuid(),
                BookingRequestId = booking.Id,
                RecipientUserId = requester.Id,
                RecipientEmail = requester.Email ?? string.Empty,
                NotificationType = "ConditionsProposed",
                Subject = $"[CampusVenue] Conditions Proposed for Booking: {booking.EventTitle}",
                BodyHtml = $"<p>Conditions proposed by {reviewer.Email}: {booking.Conditions}</p>",
                SentAtUtc = now,
                CreatedAtUtc = now
            });
        }
        else if (targetStatus == BookingRequestStatus.Rejected)
        {
            list.Add(new BookingNotification
            {
                Id = Guid.NewGuid(),
                BookingRequestId = booking.Id,
                RecipientUserId = requester.Id,
                RecipientEmail = requester.Email ?? string.Empty,
                NotificationType = "RequestRejected",
                Subject = $"[CampusVenue] Booking Request Rejected: {booking.EventTitle}",
                BodyHtml = $"<p>Rejected by {reviewer.Email}. Reason: {booking.ReviewNotes}</p>",
                SentAtUtc = now,
                CreatedAtUtc = now
            });
        }

        return list;
    }

    private static async Task<Dictionary<string, Guid>> EnsureEventsAsync(
        CampusVenueDbContext dbContext,
        IUserClaimsPrincipalFactory<ApplicationUser> claimsFactory,
        EventManagementService eventManagementService,
        EventSessionService eventSessionService,
        IMediaStorage mediaStorage,
        IReadOnlyDictionary<string, VenueBookingRequest> bookings,
        IReadOnlyDictionary<string, ApplicationUser> usersByEmail,
        DateOnly baseSltDate,
        DemoDataManifest manifest,
        CancellationToken cancellationToken)
    {
        var principals = new Dictionary<string, ClaimsPrincipal>(StringComparer.OrdinalIgnoreCase);
        foreach (var email in new[] { "coordinator.tech@demo.campus.internal", "coordinator.culture@demo.campus.internal" })
        {
            principals[email] = await claimsFactory.CreateAsync(usersByEmail[email]);
        }

        var eventIdsByKey = new Dictionary<string, Guid>(StringComparer.Ordinal);

        // Event 1: Published, Multi-Reservation (2 venues / 2 days), 3 Sessions, Banner, GeneralAdmission (cap 45 <= 60 ENG-LAB-202 cap)
        eventIdsByKey["symposium"] = await EnsureSingleEventAsync(
            dbContext,
            eventManagementService,
            eventSessionService,
            mediaStorage,
            principals["coordinator.tech@demo.campus.internal"],
            primaryReservationId: bookings["demo-seed-br-01"].ConfirmedReservation!.Id,
            title: "Annual Engineering & AI Symposium 2026",
            description: "Two-day university flagship symposium spanning keynote addresses in Senate Main Auditorium and hands-on robotics workshops in the Engineering Complex.",
            category: EventCategory.Conference,
            organizingUnit: "Faculty of Engineering & IEEE Student Branch",
            admissionMode: EventAdmissionMode.GeneralAdmission,
            maxRegistrationCapacity: 45,
            publish: true,
            initialSessions:
            [
                new CreateEventSessionInput(
                    "Opening Keynote: Trustworthy Campus AI",
                    "Plenary keynote covering verified AI systems and institutional infrastructure.",
                    FromSlt(baseSltDate.AddDays(6), new TimeOnly(9, 30)),
                    FromSlt(baseSltDate.AddDays(6), new TimeOnly(11, 30)),
                    bookings["demo-seed-br-01"].ConfirmedReservation!.Id),
                new CreateEventSessionInput(
                    "Industry Panel & Research Showcase",
                    "Faculty and industry leaders discuss sustainable campus engineering projects.",
                    FromSlt(baseSltDate.AddDays(6), new TimeOnly(13, 0)),
                    FromSlt(baseSltDate.AddDays(6), new TimeOnly(15, 30)),
                    bookings["demo-seed-br-01"].ConfirmedReservation!.Id)
            ],
            extraSessions:
            [
                new AddEventSessionRequest(
                    "Hands-On Autonomous Robotics Workshop",
                    "Practical sensor fusion and navigation lab on university robotics testbeds.",
                    FromSlt(baseSltDate.AddDays(7), new TimeOnly(10, 0)),
                    FromSlt(baseSltDate.AddDays(7), new TimeOnly(13, 0)),
                    bookings["demo-seed-br-02"].ConfirmedReservation!.Id)
            ],
            bannerSpec: ("demo-symposium-banner.png", "Annual Engineering and AI Symposium 2026 banner", (15, 23, 42), (37, 99, 235), (56, 189, 248)),
            manifest: manifest,
            cancellationToken: cancellationToken);

        // Event 2: Published, Multi-Session, Banner, AssignedSeating (cap 180 <= 240 INNOV-MPH-01 cap)
        eventIdsByKey["cultural"] = await EnsureSingleEventAsync(
            dbContext,
            eventManagementService,
            eventSessionService,
            mediaStorage,
            principals["coordinator.culture@demo.campus.internal"],
            primaryReservationId: bookings["demo-seed-br-03"].ConfirmedReservation!.Id,
            title: "Campus Cultural Arts & Music Evening",
            description: "Celebrating student musicians, classical ensembles, and contemporary bands at the Student Innovation Multipurpose Hall.",
            category: EventCategory.Cultural,
            organizingUnit: "Cultural Council & Fine Arts Society",
            admissionMode: EventAdmissionMode.AssignedSeating,
            maxRegistrationCapacity: 180,
            publish: true,
            initialSessions:
            [
                new CreateEventSessionInput(
                    "Traditional Ensemble & Choir Showcase",
                    "Acoustic ensemble and university choral performances.",
                    FromSlt(baseSltDate.AddDays(8), new TimeOnly(15, 0)),
                    FromSlt(baseSltDate.AddDays(8), new TimeOnly(17, 0)),
                    bookings["demo-seed-br-03"].ConfirmedReservation!.Id),
                new CreateEventSessionInput(
                    "Contemporary Student Bands Finale",
                    "Live showcase of original student compositions and closing gala.",
                    FromSlt(baseSltDate.AddDays(8), new TimeOnly(17, 30)),
                    FromSlt(baseSltDate.AddDays(8), new TimeOnly(20, 0)),
                    bookings["demo-seed-br-03"].ConfirmedReservation!.Id)
            ],
            extraSessions: [],
            bannerSpec: ("demo-cultural-banner.png", "Campus Cultural Arts and Music Evening banner", (88, 28, 135), (219, 39, 119), (251, 191, 36)),
            manifest: manifest,
            cancellationToken: cancellationToken);

        // Event 3: Published, Single Session, No Banner, Open Admission (no registration required)
        eventIdsByKey["bootcamp"] = await EnsureSingleEventAsync(
            dbContext,
            eventManagementService,
            eventSessionService,
            mediaStorage,
            principals["coordinator.tech@demo.campus.internal"],
            primaryReservationId: bookings["demo-seed-br-06"].ConfirmedReservation!.Id,
            title: "Academic Research Writing Bootcamp",
            description: "Intensive half-day seminar helping postgraduate and honors students structure peer-reviewed manuscripts.",
            category: EventCategory.Workshop,
            organizingUnit: "Postgraduate Research Directorate",
            admissionMode: EventAdmissionMode.Open,
            maxRegistrationCapacity: null,
            publish: true,
            initialSessions:
            [
                new CreateEventSessionInput(
                    "Structuring Peer-Reviewed Papers",
                    "Hands-on manuscript clinic and citation review.",
                    FromSlt(baseSltDate.AddDays(11), new TimeOnly(9, 30)),
                    FromSlt(baseSltDate.AddDays(11), new TimeOnly(12, 30)),
                    bookings["demo-seed-br-06"].ConfirmedReservation!.Id)
            ],
            extraSessions: [],
            bannerSpec: null,
            manifest: manifest,
            cancellationToken: cancellationToken);

        // Event 4: Draft, Multi-Session, Banner, GeneralAdmission (Coordinator 1)
        eventIdsByKey["hackathon-draft"] = await EnsureSingleEventAsync(
            dbContext,
            eventManagementService,
            eventSessionService,
            mediaStorage,
            principals["coordinator.tech@demo.campus.internal"],
            primaryReservationId: bookings["demo-seed-br-05"].ConfirmedReservation!.Id,
            title: "Spring Hackathon Kickoff & Orientation",
            description: "Draft event preparing team formation and mentor clinics prior to public announcement.",
            category: EventCategory.StudentClub,
            organizingUnit: "ACM & FOSS Student Chapter",
            admissionMode: EventAdmissionMode.GeneralAdmission,
            maxRegistrationCapacity: 150,
            publish: false,
            initialSessions:
            [
                new CreateEventSessionInput(
                    "Team Formation & Problem Statements",
                    "Track announcements and team matchmaking.",
                    FromSlt(baseSltDate.AddDays(10), new TimeOnly(9, 30)),
                    FromSlt(baseSltDate.AddDays(10), new TimeOnly(11, 30)),
                    bookings["demo-seed-br-05"].ConfirmedReservation!.Id),
                new CreateEventSessionInput(
                    "API Tooling & Mentor Office Hours",
                    "Technical onboarding and architectural Q&A with mentors.",
                    FromSlt(baseSltDate.AddDays(10), new TimeOnly(13, 0)),
                    FromSlt(baseSltDate.AddDays(10), new TimeOnly(15, 30)),
                    bookings["demo-seed-br-05"].ConfirmedReservation!.Id)
            ],
            extraSessions: [],
            bannerSpec: ("demo-hackathon-draft-banner.png", "Draft Spring Hackathon Kickoff banner", (6, 95, 70), (14, 116, 144), (52, 211, 153)),
            manifest: manifest,
            cancellationToken: cancellationToken);

        // Event 5: Draft, Single Session, No Banner, AssignedSeating (Coordinator 2)
        eventIdsByKey["debate-draft"] = await EnsureSingleEventAsync(
            dbContext,
            eventManagementService,
            eventSessionService,
            mediaStorage,
            principals["coordinator.culture@demo.campus.internal"],
            primaryReservationId: bookings["demo-seed-br-04"].ConfirmedReservation!.Id,
            title: "Leadership & Debate Society Invitational",
            description: "Draft invitational tournament schedule awaiting final adjudication panel confirmation.",
            category: EventCategory.Academic,
            organizingUnit: "University Debating Society",
            admissionMode: EventAdmissionMode.AssignedSeating,
            maxRegistrationCapacity: 100,
            publish: false,
            initialSessions:
            [
                new CreateEventSessionInput(
                    "Preliminary Round Briefing",
                    "Adjudicator briefing and first-round room pairings.",
                    FromSlt(baseSltDate.AddDays(9), new TimeOnly(14, 0)),
                    FromSlt(baseSltDate.AddDays(9), new TimeOnly(16, 30)),
                    bookings["demo-seed-br-04"].ConfirmedReservation!.Id)
            ],
            extraSessions: [],
            bannerSpec: null,
            manifest: manifest,
            cancellationToken: cancellationToken);

        // Event 6: Published, Single Session, GeneralAdmission (cap 120 <= 180 ENG-LT-A cap) — open for live registration tests
        eventIdsByKey["ethics-forum"] = await EnsureSingleEventAsync(
            dbContext,
            eventManagementService,
            eventSessionService,
            mediaStorage,
            principals["coordinator.tech@demo.campus.internal"],
            primaryReservationId: bookings["demo-seed-br-18"].ConfirmedReservation!.Id,
            title: "University AI Ethics & Policy Forum",
            description: "Cross-faculty policy roundtable examining academic integrity, data governance, and responsible campus automation.",
            category: EventCategory.Seminar,
            organizingUnit: "Center for Responsible Computing & Law",
            admissionMode: EventAdmissionMode.GeneralAdmission,
            maxRegistrationCapacity: 120,
            publish: true,
            initialSessions:
            [
                new CreateEventSessionInput(
                    "Roundtable: Academic Integrity & AI Governance",
                    "Keynote panel and open audience Q&A in Engineering Lecture Theater A.",
                    FromSlt(baseSltDate.AddDays(13), new TimeOnly(9, 30)),
                    FromSlt(baseSltDate.AddDays(13), new TimeOnly(11, 30)),
                    bookings["demo-seed-br-18"].ConfirmedReservation!.Id)
            ],
            extraSessions: [],
            bannerSpec: ("demo-ethics-forum-banner.png", "University AI Ethics and Policy Forum banner", (17, 24, 39), (79, 70, 229), (165, 180, 252)),
            manifest: manifest,
            cancellationToken: cancellationToken);

        return eventIdsByKey;
    }

    private static (DateTime? OpensAtUtc, DateTime? ClosesAtUtc) ComputeDemoRegistrationWindow(
        string admissionMode,
        DateTime? firstSessionStartUtc)
    {
        if (string.Equals(admissionMode, EventAdmissionMode.Open, StringComparison.Ordinal) || !firstSessionStartUtc.HasValue)
        {
            return (null, null);
        }

        var firstStart = DateTime.SpecifyKind(firstSessionStartUtc.Value, DateTimeKind.Utc);
        var closesAt = DateTime.SpecifyKind(firstStart.AddHours(-1), DateTimeKind.Utc);
        var twoDaysAgo = DateTime.SpecifyKind(DateTime.UtcNow.AddDays(-2), DateTimeKind.Utc);
        var sevenDaysBeforeClose = DateTime.SpecifyKind(closesAt.AddDays(-7), DateTimeKind.Utc);
        var opensAt = twoDaysAgo < sevenDaysBeforeClose ? twoDaysAgo : sevenDaysBeforeClose;
        return (opensAt, closesAt);
    }

    private static async Task<Guid> EnsureSingleEventAsync(
        CampusVenueDbContext dbContext,
        EventManagementService eventManagementService,
        EventSessionService eventSessionService,
        IMediaStorage mediaStorage,
        ClaimsPrincipal coordinatorPrincipal,
        Guid primaryReservationId,
        string title,
        string description,
        string category,
        string organizingUnit,
        string admissionMode,
        int? maxRegistrationCapacity,
        bool publish,
        IReadOnlyList<CreateEventSessionInput> initialSessions,
        IReadOnlyList<AddEventSessionRequest> extraSessions,
        (string FileName, string AltText, (byte R, byte G, byte B) TopLeft, (byte R, byte G, byte B) BottomRight, (byte R, byte G, byte B) Accent)? bannerSpec,
        DemoDataManifest manifest,
        CancellationToken cancellationToken)
    {
        var existingLink = await dbContext.EventReservations
            .AsNoTracking()
            .FirstOrDefaultAsync(er => er.ConfirmedReservationId == primaryReservationId, cancellationToken);

        Guid eventId;
        if (existingLink != null)
        {
            eventId = existingLink.EventId;

            var existingEvent = await dbContext.Events
                .Include(e => e.Sessions)
                .AsNoTracking()
                .FirstAsync(e => e.Id == eventId, cancellationToken);

            var hasRegistrations = await dbContext.EventRegistrations
                .AsNoTracking()
                .AnyAsync(r => r.EventId == eventId, cancellationToken);

            // Idempotently upgrade pre-existing Phase 6 demo events from Open to their target Phase 7 admission configuration when safe
            if (!hasRegistrations
                && string.Equals(existingEvent.AdmissionMode, EventAdmissionMode.Open, StringComparison.Ordinal)
                && !string.Equals(admissionMode, EventAdmissionMode.Open, StringComparison.Ordinal))
            {
                DateTime? firstStart = existingEvent.Sessions.Count > 0
                    ? existingEvent.Sessions.Min(s => s.StartUtc)
                    : null;
                var (opensAt, closesAt) = ComputeDemoRegistrationWindow(admissionMode, firstStart);
                var updateResult = await eventManagementService.UpdateEventAsync(
                    eventId,
                    new UpdateEventRequest(
                        existingEvent.Title,
                        existingEvent.Description,
                        existingEvent.Category,
                        existingEvent.OrganizingUnit,
                        admissionMode,
                        opensAt,
                        closesAt,
                        maxRegistrationCapacity),
                    coordinatorPrincipal,
                    cancellationToken);

                if (updateResult.Status != EventOperationStatus.Success)
                {
                    throw new InvalidOperationException(
                        $"Failed to update admission config for existing demo event '{title}': {updateResult.ErrorTitle} - {updateResult.ErrorDetail}");
                }
            }
        }
        else
        {
            var firstStart = initialSessions.Count > 0 ? initialSessions.Min(s => s.StartUtc) : (DateTime?)null;
            var (opensAt, closesAt) = ComputeDemoRegistrationWindow(admissionMode, firstStart);

            var createResult = await eventManagementService.CreateEventAsync(
                new CreateEventRequest(
                    primaryReservationId,
                    title,
                    description,
                    category,
                    organizingUnit,
                    initialSessions,
                    admissionMode,
                    opensAt,
                    closesAt,
                    maxRegistrationCapacity),
                coordinatorPrincipal,
                cancellationToken);

            if (createResult.Status != EventOperationStatus.Success || createResult.Event == null)
            {
                throw new InvalidOperationException(
                    $"Failed to create demo event '{title}': {createResult.ErrorTitle} - {createResult.ErrorDetail}");
            }

            eventId = createResult.Event.Id;

            foreach (var extra in extraSessions)
            {
                var addResult = await eventSessionService.AddSessionAsync(eventId, extra, coordinatorPrincipal, cancellationToken);
                if (addResult.Status != EventOperationStatus.Success)
                {
                    throw new InvalidOperationException(
                        $"Failed to add session '{extra.Title}' to demo event '{title}': {addResult.ErrorTitle} - {addResult.ErrorDetail}");
                }
            }

            if (bannerSpec.HasValue)
            {
                const int width = 960;
                const int height = 360;
                var pngBytes = DemoPngGenerator.CreateGradientBanner(
                    width,
                    height,
                    bannerSpec.Value.TopLeft,
                    bannerSpec.Value.BottomRight,
                    bannerSpec.Value.Accent);

                var storageKey = ImageUploadValidator.GenerateStorageKey("events", eventId, ".png");
                await using (var ms = new MemoryStream(pngBytes))
                {
                    await mediaStorage.SaveAsync(storageKey, ms, "image/png", pngBytes.Length, cancellationToken);
                }

                var trackedEvent = await dbContext.Events.FirstAsync(e => e.Id == eventId, cancellationToken);
                trackedEvent.BannerStorageKey = storageKey;
                trackedEvent.BannerOriginalFileName = bannerSpec.Value.FileName;
                trackedEvent.BannerContentType = "image/png";
                trackedEvent.BannerSizeBytes = pngBytes.Length;
                trackedEvent.BannerWidth = width;
                trackedEvent.BannerHeight = height;
                trackedEvent.BannerAltText = bannerSpec.Value.AltText;
                trackedEvent.UpdatedAtUtc = DateTime.UtcNow;
                await dbContext.SaveChangesAsync(cancellationToken);

                DemoDataManifest.AddDistinct(manifest.StorageKeys, storageKey);
            }

            if (publish)
            {
                var publishResult = await eventManagementService.PublishEventAsync(eventId, coordinatorPrincipal, cancellationToken);
                if (publishResult.Status != EventOperationStatus.Success)
                {
                    throw new InvalidOperationException(
                        $"Failed to publish demo event '{title}': {publishResult.ErrorTitle} - {publishResult.ErrorDetail}");
                }
            }
        }

        // Track event, event_reservations, event_sessions, quota, and banner storage key in manifest
        var eventEntity = await dbContext.Events
            .AsNoTracking()
            .Include(e => e.Reservations)
            .Include(e => e.Sessions)
            .FirstAsync(e => e.Id == eventId, cancellationToken);

        DemoDataManifest.AddDistinct(manifest.EventIds, eventEntity.Id);
        foreach (var er in eventEntity.Reservations)
        {
            DemoDataManifest.AddDistinct(manifest.EventReservationIds, er.Id);
        }
        foreach (var s in eventEntity.Sessions)
        {
            DemoDataManifest.AddDistinct(manifest.EventSessionIds, s.Id);
        }
        DemoDataManifest.AddDistinct(manifest.StorageKeys, eventEntity.BannerStorageKey);

        var hasQuota = await dbContext.EventRegistrationQuotas
            .AsNoTracking()
            .AnyAsync(q => q.EventId == eventEntity.Id, cancellationToken);
        if (hasQuota)
        {
            DemoDataManifest.AddDistinct(manifest.EventRegistrationQuotaIds, eventEntity.Id);
        }

        return eventEntity.Id;
    }

    private sealed record DemoRegistrationSeedSpec(
        string EventKey,
        string ParticipantEmail,
        bool CancelAfterRegister
    );

    private static async Task EnsureRegistrationsAndTicketsAsync(
        CampusVenueDbContext dbContext,
        IUserClaimsPrincipalFactory<ApplicationUser> claimsFactory,
        RegisterForEventService registerForEventService,
        CancelRegistrationService cancelRegistrationService,
        IReadOnlyDictionary<string, Guid> eventIdsByKey,
        IReadOnlyDictionary<string, ApplicationUser> usersByEmail,
        DemoDataManifest manifest,
        CancellationToken cancellationToken)
    {
        var specs = new List<DemoRegistrationSeedSpec>
        {
            // Event 1 (GeneralAdmission, cap 45): 2 confirmed + valid tickets, 1 cancelled + revoked ticket
            new("symposium", "participant@demo.campus.internal", false),
            new("symposium", "coordinator.culture@demo.campus.internal", false),
            new("symposium", "requester.student@demo.campus.internal", true),

            // Event 2 (AssignedSeating, cap 180): 2 awaiting seat selection (no tickets yet)
            new("cultural", "participant@demo.campus.internal", false),
            new("cultural", "requester.student@demo.campus.internal", false),

            // Event 6 (GeneralAdmission, cap 120): 1 confirmed + valid ticket (leaves participant@demo free to click Register live)
            new("ethics-forum", "staff.candidate@demo.campus.internal", false)
        };

        var principals = new Dictionary<string, ClaimsPrincipal>(StringComparer.OrdinalIgnoreCase);
        foreach (var email in specs.Select(s => s.ParticipantEmail).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            principals[email] = await claimsFactory.CreateAsync(usersByEmail[email]);
        }

        foreach (var spec in specs)
        {
            var eventId = eventIdsByKey[spec.EventKey];
            var user = usersByEmail[spec.ParticipantEmail];

            var existingReg = await dbContext.EventRegistrations
                .AsNoTracking()
                .Include(r => r.Ticket)
                .OrderByDescending(r => r.RegisteredAtUtc)
                .FirstOrDefaultAsync(r => r.EventId == eventId && r.ParticipantUserId == user.Id, cancellationToken);

            Guid registrationId;
            Guid? ticketId = null;

            if (existingReg != null)
            {
                registrationId = existingReg.Id;
                ticketId = existingReg.Ticket?.Id;
            }
            else
            {
                var regResult = await registerForEventService.RegisterAsync(
                    eventId,
                    principals[spec.ParticipantEmail],
                    cancellationToken);

                if (regResult.Status != RegistrationOperationStatus.Success || regResult.Registration == null)
                {
                    throw new InvalidOperationException(
                        $"Failed to seed demo registration for '{spec.ParticipantEmail}' on '{spec.EventKey}': {regResult.ErrorTitle} - {regResult.ErrorDetail}");
                }

                registrationId = regResult.Registration.Id;

                if (spec.CancelAfterRegister)
                {
                    var cancelResult = await cancelRegistrationService.CancelAsync(
                        registrationId,
                        principals[spec.ParticipantEmail],
                        cancellationToken);

                    if (cancelResult.Status != RegistrationOperationStatus.Success)
                    {
                        throw new InvalidOperationException(
                            $"Failed to cancel demo registration for '{spec.ParticipantEmail}' on '{spec.EventKey}': {cancelResult.ErrorTitle} - {cancelResult.ErrorDetail}");
                    }
                }

                var createdReg = await dbContext.EventRegistrations
                    .AsNoTracking()
                    .Include(r => r.Ticket)
                    .FirstAsync(r => r.Id == registrationId, cancellationToken);
                ticketId = createdReg.Ticket?.Id;
            }

            DemoDataManifest.AddDistinct(manifest.EventRegistrationIds, registrationId);
            if (ticketId.HasValue)
            {
                DemoDataManifest.AddDistinct(manifest.EventTicketIds, ticketId.Value);
            }
            DemoDataManifest.AddDistinct(manifest.EventRegistrationQuotaIds, eventId);
        }
    }

    private static DateTime FromSlt(DateOnly sltDate, TimeOnly sltTime)
    {
        var sltDateTime = sltDate.ToDateTime(sltTime);
        var utc = sltDateTime - SriLankaOffset;
        return DateTime.SpecifyKind(utc, DateTimeKind.Utc);
    }
}
