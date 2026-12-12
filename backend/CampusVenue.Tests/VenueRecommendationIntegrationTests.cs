using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Modules.Facilities.Domain;
using CampusVenue.Api.Modules.Facilities.Features.Availability;
using CampusVenue.Api.Modules.Facilities.Features.Buildings;
using CampusVenue.Api.Modules.Facilities.Features.Calendar;
using CampusVenue.Api.Modules.Facilities.Features.Capabilities;
using CampusVenue.Api.Modules.Facilities.Features.Media;
using CampusVenue.Api.Modules.Facilities.Features.Recommendations;
using CampusVenue.Api.Modules.Facilities.Features.Venues;
using CampusVenue.Api.Modules.Identity.Domain;
using CampusVenue.Api.Modules.Identity.Features.Auth;
using CampusVenue.Api.Modules.Identity.Features.TwoFactor;
using CampusVenue.Api.Modules.Reservations.Domain;
using CampusVenue.Api.Modules.Reservations.Features.BookingRequests;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NpgsqlTypes;
using Xunit;

namespace CampusVenue.Tests;

[Collection("SequentialFacilitiesReservations")]
public class VenueRecommendationIntegrationTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;

    public VenueRecommendationIntegrationTests(TestWebApplicationFactory factory)
    {
        _factory = factory;
        TestDatabaseHelper.EnsureMigrated();
    }

    private async Task<string> GetAntiforgeryTokenAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/auth/antiforgery");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = await response.Content.ReadFromJsonAsync<AntiforgeryTokenResponse>();
        data.Should().NotBeNull();
        return data!.RequestToken;
    }

    private async Task<HttpResponseMessage> SendWithCsrfAsync(
        HttpClient client,
        HttpMethod method,
        string url,
        object? payload = null)
    {
        var csrf = await GetAntiforgeryTokenAsync(client);
        var request = new HttpRequestMessage(method, url);
        if (payload != null)
        {
            request.Content = JsonContent.Create(payload);
        }

        request.Headers.Add("X-XSRF-TOKEN", csrf);
        return await client.SendAsync(request);
    }

    private async Task<ApplicationUser> EnsureUserWithRoleAsync(
        string email,
        string password,
        string role = CampusRoles.Participant)
    {
        using var scope = _factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();

        if (!await roleManager.RoleExistsAsync(role))
        {
            await roleManager.CreateAsync(new ApplicationRole
            {
                Id = Guid.NewGuid(),
                Name = role,
                NormalizedName = role.ToUpperInvariant(),
                Description = CampusRoles.GetDescription(role),
                CreatedAtUtc = DateTime.UtcNow
            });
        }

        var user = await userManager.FindByEmailAsync(email);
        if (user != null)
        {
            user.EmailConfirmed = true;
            await userManager.UpdateAsync(user);
            if (!await userManager.IsInRoleAsync(user, role))
            {
                await userManager.AddToRoleAsync(user, role);
            }

            return user;
        }

        user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            CreatedAtUtc = DateTime.UtcNow
        };

        (await userManager.CreateAsync(user, password)).Succeeded.Should().BeTrue();
        (await userManager.AddToRoleAsync(user, role)).Succeeded.Should().BeTrue();
        return user;
    }

    private async Task<HttpClient> CreateAuthenticatedClientAsync(string email, string password, string role)
    {
        await EnsureUserWithRoleAsync(email, password, role);

        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        var resp = await SendWithCsrfAsync(client, HttpMethod.Post, "/api/auth/login", new LoginRequest(email, password));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        return client;
    }

    private async Task<HttpClient> CreateAdminWithMfaClientAsync(string email, string password)
    {
        var user = await EnsureUserWithRoleAsync(email, password, CampusRoles.UniversityAdmin);

        var setupClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        (await SendWithCsrfAsync(setupClient, HttpMethod.Post, "/api/auth/login", new LoginRequest(email, password))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await setupClient.GetAsync("/api/auth/2fa/setup")).StatusCode.Should().Be(HttpStatusCode.OK);

        var totp1 = await GenerateTotpCodeAsync(user.Id);
        (await SendWithCsrfAsync(setupClient, HttpMethod.Post, "/api/auth/2fa/enable", new EnableTwoFactorRequest(password, totp1))).StatusCode.Should().Be(HttpStatusCode.OK);

        var mfaClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        (await SendWithCsrfAsync(mfaClient, HttpMethod.Post, "/api/auth/login", new LoginRequest(email, password))).StatusCode.Should().Be(HttpStatusCode.OK);

        var totp2 = await GenerateTotpCodeAsync(user.Id);
        (await SendWithCsrfAsync(mfaClient, HttpMethod.Post, "/api/auth/2fa/challenge", new TwoFactorChallengeRequest(totp2))).StatusCode.Should().Be(HttpStatusCode.OK);

        return mfaClient;
    }

    private async Task<string> GenerateTotpCodeAsync(Guid userId)
    {
        using var scope = _factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByIdAsync(userId.ToString());
        user.Should().NotBeNull();
        var key = await userManager.GetAuthenticatorKeyAsync(user!);
        key.Should().NotBeNullOrWhiteSpace();
        return ComputeTotp(key!);
    }

    private static string ComputeTotp(string base32Secret)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var cleanInput = base32Secret.Trim().TrimEnd('=').ToUpperInvariant();
        var keyBytesList = new List<byte>();
        int buffer = 0;
        int bitsLeft = 0;
        foreach (char c in cleanInput)
        {
            int val = alphabet.IndexOf(c);
            if (val < 0) continue;
            buffer = (buffer << 5) | val;
            bitsLeft += 5;
            if (bitsLeft >= 8)
            {
                keyBytesList.Add((byte)(buffer >> (bitsLeft - 8)));
                bitsLeft -= 8;
            }
        }

        long timeStep = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;
        var timeBytes = BitConverter.GetBytes(IPAddress.HostToNetworkOrder(timeStep));
        using var hmac = new HMACSHA1(keyBytesList.ToArray());
        var hash = hmac.ComputeHash(timeBytes);
        int offset = hash[^1] & 0x0F;
        int binaryCode = ((hash[offset] & 0x7F) << 24)
                       | ((hash[offset + 1] & 0xFF) << 16)
                       | ((hash[offset + 2] & 0xFF) << 8)
                       | (hash[offset + 3] & 0xFF);
        return (binaryCode % 1_000_000).ToString("D6");
    }

    private async Task<BuildingDto> CreateBuildingAsync(HttpClient adminClient, string name)
    {
        var code = $"BLD-{Guid.NewGuid():N}"[..10].ToUpperInvariant();
        var resp = await SendWithCsrfAsync(adminClient, HttpMethod.Post, "/api/buildings", new CreateBuildingRequest(name, code));
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await resp.Content.ReadFromJsonAsync<BuildingDto>())!;
    }

    private async Task<VenueDto> CreateVenueAsync(
        HttpClient adminClient,
        string name,
        int capacity,
        string type = "Departmental",
        Guid? buildingId = null,
        int setupMinutes = 15,
        int cleanupMinutes = 15,
        bool requiresEventApproval = false,
        int minNoticeHours = 24)
    {
        var code = $"VREC-{Guid.NewGuid():N}"[..12].ToUpperInvariant();
        var resp = await SendWithCsrfAsync(adminClient, HttpMethod.Post, "/api/venues", new CreateVenueRequest(
            name,
            code,
            type,
            "Recommendation Test Dept",
            capacity,
            "08:00",
            "20:00",
            minNoticeHours,
            setupMinutes,
            cleanupMinutes,
            8,
            requiresEventApproval,
            GeneralRules: "Standard rules apply.",
            BuildingId: buildingId
        ));
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await resp.Content.ReadFromJsonAsync<VenueDto>())!;
    }

    private async Task<EquipmentTypeDto> CreateEquipmentAsync(HttpClient adminClient, string name)
    {
        var code = $"EQ-{Guid.NewGuid():N}"[..10].ToUpperInvariant();
        var resp = await SendWithCsrfAsync(adminClient, HttpMethod.Post, "/api/equipment-types", new CreateEquipmentTypeRequest(name, code));
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await resp.Content.ReadFromJsonAsync<EquipmentTypeDto>())!;
    }

    private async Task<AccessibilityFeatureDto> CreateAccessibilityAsync(HttpClient adminClient, string name)
    {
        var code = $"AC-{Guid.NewGuid():N}"[..10].ToUpperInvariant();
        var resp = await SendWithCsrfAsync(adminClient, HttpMethod.Post, "/api/accessibility-features", new CreateAccessibilityFeatureRequest(name, code));
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await resp.Content.ReadFromJsonAsync<AccessibilityFeatureDto>())!;
    }

    private async Task AssignManagerAsync(HttpClient adminClient, Guid venueId, Guid userId)
    {
        var resp = await SendWithCsrfAsync(adminClient, HttpMethod.Post, $"/api/venues/{venueId}/managers", new AssignVenueManagerRequest(userId));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private async Task AddCoverageAsync(HttpClient adminClient, Guid venueId, DateTime fromUtc, DateTime toUtc)
    {
        var resp = await SendWithCsrfAsync(adminClient, HttpMethod.Post, $"/api/venues/{venueId}/calendar-coverages",
            new CreateCoverageRequest("Integration Test Timetable", "TERM-2026", fromUtc, toUtc, Notes: null));
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Recommendations_Authorization_Enforces401Anonymous_DraftMediaIsolation_AndInactiveExclusion()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var adminEmail = $"rec-admin-{suffix}@campus.internal";
        var assignedFacEmail = $"rec-fac-assigned-{suffix}@campus.internal";
        var unassignedFacEmail = $"rec-fac-other-{suffix}@campus.internal";
        var coordEmail = $"rec-coord-{suffix}@campus.internal";
        var participantEmail = $"rec-part-{suffix}@campus.internal";
        var noMfaAdminEmail = $"rec-admin-nomfa-{suffix}@campus.internal";
        const string pwd = "StrongPassword!123";

        var adminClient = await CreateAdminWithMfaClientAsync(adminEmail, pwd);
        var assignedFacUser = await EnsureUserWithRoleAsync(assignedFacEmail, pwd, CampusRoles.FacilityAdmin);
        var assignedFacClient = await CreateAuthenticatedClientAsync(assignedFacEmail, pwd, CampusRoles.FacilityAdmin);
        var unassignedFacClient = await CreateAuthenticatedClientAsync(unassignedFacEmail, pwd, CampusRoles.FacilityAdmin);
        var coordClient = await CreateAuthenticatedClientAsync(coordEmail, pwd, CampusRoles.EventCoordinator);
        var participantClient = await CreateAuthenticatedClientAsync(participantEmail, pwd, CampusRoles.Participant);
        var noMfaAdminClient = await CreateAuthenticatedClientAsync(noMfaAdminEmail, pwd, CampusRoles.UniversityAdmin);

        var markerEq = await CreateEquipmentAsync(adminClient, $"Auth Marker Eq {suffix}");
        var activeVenue = await CreateVenueAsync(adminClient, $"Auth Active Hall {suffix}", 150);
        var inactiveVenue = await CreateVenueAsync(adminClient, $"Auth Inactive Hall {suffix}", 150);

        await AssignManagerAsync(adminClient, activeVenue.Id, assignedFacUser.Id);
        await SendWithCsrfAsync(adminClient, HttpMethod.Post, $"/api/venues/{activeVenue.Id}/equipment",
            new AssignVenueEquipmentRequest(markerEq.Id, 1));
        await SendWithCsrfAsync(adminClient, HttpMethod.Post, $"/api/venues/{inactiveVenue.Id}/equipment",
            new AssignVenueEquipmentRequest(markerEq.Id, 1));

        // Deactivate second venue
        var deactivateResp = await SendWithCsrfAsync(adminClient, HttpMethod.Put, $"/api/venues/{inactiveVenue.Id}",
            new UpdateVenueRequest(inactiveVenue.Name, inactiveVenue.Type, inactiveVenue.ManagingUnit, inactiveVenue.Capacity,
                inactiveVenue.OperatingHoursStart, inactiveVenue.OperatingHoursEnd, inactiveVenue.MinNoticeHours,
                inactiveVenue.DefaultSetupMinutes, inactiveVenue.DefaultCleanupMinutes, inactiveVenue.MaxBookingHours,
                inactiveVenue.RequiresEventApproval, IsActive: false));
        deactivateResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var targetDate = DateTime.UtcNow.Date.AddDays(10);
        await AddCoverageAsync(adminClient, activeVenue.Id, targetDate.AddDays(-2), targetDate.AddDays(20));
        await AddCoverageAsync(adminClient, inactiveVenue.Id, targetDate.AddDays(-2), targetDate.AddDays(20));

        // Upload 1 Published + 1 Draft photo on activeVenue
        var pngBytes = CloudflareR2MediaStorageTests.CreateValidPng(160, 120);
        using (var pubContent = new MultipartFormDataContent())
        {
            var fc = new ByteArrayContent(pngBytes);
            fc.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
            pubContent.Add(fc, "files", "published.png");
            pubContent.Add(new StringContent("Published"), "publicationStatus");
            var req = new HttpRequestMessage(HttpMethod.Post, $"/api/venues/{activeVenue.Id}/media") { Content = pubContent };
            req.Headers.Add("X-XSRF-TOKEN", await GetAntiforgeryTokenAsync(adminClient));
            (await adminClient.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.Created);
        }

        using (var draftContent = new MultipartFormDataContent())
        {
            var fc = new ByteArrayContent(pngBytes);
            fc.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
            draftContent.Add(fc, "files", "draft.png");
            draftContent.Add(new StringContent("Draft"), "publicationStatus");
            var req = new HttpRequestMessage(HttpMethod.Post, $"/api/venues/{activeVenue.Id}/media") { Content = draftContent };
            req.Headers.Add("X-XSRF-TOKEN", await GetAntiforgeryTokenAsync(adminClient));
            (await adminClient.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.Created);
        }

        var query = new RecommendVenuesRequest(
            EventStartUtc: targetDate.AddHours(4).AddMinutes(30),
            EventEndUtc: targetDate.AddHours(6).AddMinutes(30),
            ExpectedAttendance: 100,
            RequiredEquipment: [new RequiredEquipmentItem(markerEq.Id, 1)]
        );

        // 1. Anonymous caller -> strictly 401 Unauthorized without redirect
        var anonClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var anonResp = await anonClient.PostAsJsonAsync("/api/venues/recommendations", query);
        anonResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2. Participant: 200 OK, inactive excluded, Draft photo hidden, CanRequestBooking == false
        var partResp = await participantClient.PostAsJsonAsync("/api/venues/recommendations", query);
        partResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var partBody = (await partResp.Content.ReadFromJsonAsync<RecommendVenuesResponse>())!;
        partBody.RecommendedVenues.Should().ContainSingle(v => v.Venue.Id == activeVenue.Id);
        partBody.RecommendedVenues[0].CanRequestBooking.Should().BeFalse();
        partBody.RecommendedVenues[0].Venue.Media.Should().ContainSingle(m => m.PublicationStatus == VenueMediaPublicationStatuses.Published);
        partBody.RejectedVenues.Should().NotContain(v => v.Venue.Id == inactiveVenue.Id);

        // 3. EventCoordinator: Draft photo hidden, CanRequestBooking == true
        var coordResp = await coordClient.PostAsJsonAsync("/api/venues/recommendations", query);
        coordResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var coordBody = (await coordResp.Content.ReadFromJsonAsync<RecommendVenuesResponse>())!;
        coordBody.RecommendedVenues[0].CanRequestBooking.Should().BeTrue();
        coordBody.RecommendedVenues[0].Venue.Media.Should().ContainSingle(m => m.PublicationStatus == VenueMediaPublicationStatuses.Published);

        // 4. Unassigned FacilityAdmin & UniversityAdmin without MFA: Draft photo hidden
        var unassignedResp = await unassignedFacClient.PostAsJsonAsync("/api/venues/recommendations", query);
        unassignedResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await unassignedResp.Content.ReadFromJsonAsync<RecommendVenuesResponse>())!
            .RecommendedVenues[0].Venue.Media.Should().HaveCount(1);

        var noMfaResp = await noMfaAdminClient.PostAsJsonAsync("/api/venues/recommendations", query);
        noMfaResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await noMfaResp.Content.ReadFromJsonAsync<RecommendVenuesResponse>())!
            .RecommendedVenues[0].Venue.Media.Should().HaveCount(1);

        // 5. Assigned FacilityAdmin & MFA-verified UniversityAdmin: Draft photo visible, inactive still excluded
        var assignedResp = await assignedFacClient.PostAsJsonAsync("/api/venues/recommendations", query);
        assignedResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var assignedBody = (await assignedResp.Content.ReadFromJsonAsync<RecommendVenuesResponse>())!;
        assignedBody.RecommendedVenues[0].Venue.Media.Should().HaveCount(2);
        assignedBody.RecommendedVenues[0].CanRequestBooking.Should().BeFalse(); // FacilityAdmin cannot submit booking requests

        var mfaResp = await adminClient.PostAsJsonAsync("/api/venues/recommendations", query);
        mfaResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var mfaBody = (await mfaResp.Content.ReadFromJsonAsync<RecommendVenuesResponse>())!;
        mfaBody.RecommendedVenues[0].Venue.Media.Should().HaveCount(2);
        mfaBody.RecommendedVenues[0].CanRequestBooking.Should().BeTrue();
        mfaBody.RecommendedVenues.Should().NotContain(v => v.Venue.Id == inactiveVenue.Id);
        mfaBody.RejectedVenues.Should().NotContain(v => v.Venue.Id == inactiveVenue.Id);
    }

    [Fact]
    public async Task Recommendations_Validation_RejectsInvalidInputsAndUnknownCatalogIdsWith400()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var adminClient = await CreateAdminWithMfaClientAsync($"rec-val-admin-{suffix}@campus.internal", "StrongPassword!123");
        var coordClient = await CreateAuthenticatedClientAsync($"rec-val-coord-{suffix}@campus.internal", "StrongPassword!123", CampusRoles.EventCoordinator);

        var inactiveEq = await CreateEquipmentAsync(adminClient, $"Retired Mic {suffix}");
        (await SendWithCsrfAsync(adminClient, HttpMethod.Put, $"/api/equipment-types/{inactiveEq.Id}",
            new UpdateEquipmentTypeRequest(inactiveEq.Name, inactiveEq.Code, null, IsActive: false))).StatusCode.Should().Be(HttpStatusCode.OK);

        var start = DateTime.UtcNow.Date.AddDays(10).AddHours(5);
        var end = start.AddHours(2);

        // End <= Start
        (await coordClient.PostAsJsonAsync("/api/venues/recommendations",
            new RecommendVenuesRequest(end, start, 50))).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Attendance <= 0
        (await coordClient.PostAsJsonAsync("/api/venues/recommendations",
            new RecommendVenuesRequest(start, end, 0))).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Negative setup buffer
        (await coordClient.PostAsJsonAsync("/api/venues/recommendations",
            new RecommendVenuesRequest(start, end, 50, SetupMinutes: -10))).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Unknown building
        (await coordClient.PostAsJsonAsync("/api/venues/recommendations",
            new RecommendVenuesRequest(start, end, 50, PreferredBuildingId: Guid.NewGuid()))).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Inactive equipment type
        (await coordClient.PostAsJsonAsync("/api/venues/recommendations",
            new RecommendVenuesRequest(start, end, 50, RequiredEquipment: [new RequiredEquipmentItem(inactiveEq.Id, 1)])))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Unknown accessibility feature
        (await coordClient.PostAsJsonAsync("/api/venues/recommendations",
            new RecommendVenuesRequest(start, end, 50, RequiredAccessibilityFeatureIds: [Guid.NewGuid()])))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Recommendations_EvaluatesPostgreSqlAvailabilityBlocksReservationsAndCapabilitiesEndToEnd()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var adminClient = await CreateAdminWithMfaClientAsync($"rec-e2e-admin-{suffix}@campus.internal", "StrongPassword!123");
        var facUser = await EnsureUserWithRoleAsync($"rec-e2e-fac-{suffix}@campus.internal", "StrongPassword!123", CampusRoles.FacilityAdmin);
        var coordUser = await EnsureUserWithRoleAsync($"rec-e2e-coord-{suffix}@campus.internal", "StrongPassword!123", CampusRoles.EventCoordinator);
        var coordClient = await CreateAuthenticatedClientAsync($"rec-e2e-coord-{suffix}@campus.internal", "StrongPassword!123", CampusRoles.EventCoordinator);

        var bldEng = await CreateBuildingAsync(adminClient, $"Engineering Complex {suffix}");
        var bldBus = await CreateBuildingAsync(adminClient, $"Business Building {suffix}");

        var eqProj = await CreateEquipmentAsync(adminClient, $"Laser Projector {suffix}");
        var eqMic = await CreateEquipmentAsync(adminClient, $"Wireless Mic {suffix}");
        var accRamp = await CreateAccessibilityAsync(adminClient, $"Step-Free Ramp {suffix}");

        var targetDate = DateTime.UtcNow.Date.AddDays(12);
        var eventStart = targetDate.AddHours(4).AddMinutes(30); // 10:00 SLT
        var eventEnd = targetDate.AddHours(6).AddMinutes(30);   // 12:00 SLT

        // 1. Ideal Seminar Room: Cap 100, has Proj x2, Mic x2, Ramp, in preferred building, free
        var idealVenue = await CreateVenueAsync(adminClient, $"Ideal Room {suffix}", 100, "Departmental", bldEng.Id, 15, 15, false);
        await AssignManagerAsync(adminClient, idealVenue.Id, facUser.Id);
        await AddCoverageAsync(adminClient, idealVenue.Id, targetDate.AddDays(-2), targetDate.AddDays(10));
        await SendWithCsrfAsync(adminClient, HttpMethod.Put, $"/api/venues/{idealVenue.Id}/capabilities",
            new ReplaceVenueCapabilitiesRequest(
                [new(eqProj.Id, 2), new(eqMic.Id, 2)],
                [new(accRamp.Id)]
            ));

        // 2. Oversized Central Hall: Cap 600, has Proj x1, Ramp, free -> eligible, lower score
        var bigVenue = await CreateVenueAsync(adminClient, $"Grand Hall {suffix}", 600, "Central", bldBus.Id, 45, 30, true);
        await AssignManagerAsync(adminClient, bigVenue.Id, facUser.Id);
        await AddCoverageAsync(adminClient, bigVenue.Id, targetDate.AddDays(-2), targetDate.AddDays(10));
        await SendWithCsrfAsync(adminClient, HttpMethod.Put, $"/api/venues/{bigVenue.Id}/capabilities",
            new ReplaceVenueCapabilitiesRequest(
                [new(eqProj.Id, 1)],
                [new(accRamp.Id)]
            ));

        // 3. Buffer Conflict Hall: Cap 110, capabilities match, event free, but 30m setup buffer overlaps morning block
        var bufferVenue = await CreateVenueAsync(adminClient, $"Buffer Hall {suffix}", 110, "Departmental", bldEng.Id, 30, 15, false);
        await AssignManagerAsync(adminClient, bufferVenue.Id, facUser.Id);
        await AddCoverageAsync(adminClient, bufferVenue.Id, targetDate.AddDays(-2), targetDate.AddDays(10));
        await SendWithCsrfAsync(adminClient, HttpMethod.Put, $"/api/venues/{bufferVenue.Id}/capabilities",
            new ReplaceVenueCapabilitiesRequest(
                [new(eqProj.Id, 1)],
                [new(accRamp.Id)]
            ));
        await SendWithCsrfAsync(adminClient, HttpMethod.Post, $"/api/venues/{bufferVenue.Id}/calendar-blocks",
            new CreateBlockRequest("Morning Lecture", "Class", eventStart.AddHours(-2), eventStart.AddMinutes(-15)));

        // 4. Confirmed Reservation Conflict Hall: Cap 110, capabilities match, confirmed reservation overlaps
        var reservedVenue = await CreateVenueAsync(adminClient, $"Reserved Hall {suffix}", 110, "Departmental", bldEng.Id, 15, 15, false);
        await AssignManagerAsync(adminClient, reservedVenue.Id, facUser.Id);
        await AddCoverageAsync(adminClient, reservedVenue.Id, targetDate.AddDays(-2), targetDate.AddDays(10));
        await SendWithCsrfAsync(adminClient, HttpMethod.Put, $"/api/venues/{reservedVenue.Id}/capabilities",
            new ReplaceVenueCapabilitiesRequest(
                [new(eqProj.Id, 1)],
                [new(accRamp.Id)]
            ));
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CampusVenueDbContext>();
            var reqId = Guid.NewGuid();
            db.VenueBookingRequests.Add(new VenueBookingRequest
            {
                Id = reqId,
                VenueId = reservedVenue.Id,
                RequesterId = coordUser.Id,
                EventTitle = "Confirmed Research Forum",
                ExpectedAttendance = 80,
                EventStartUtc = eventStart,
                EventEndUtc = eventEnd,
                SetupMinutes = 15,
                CleanupMinutes = 15,
                Status = BookingRequestStatus.Confirmed,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            });
            var occStart = eventStart.AddMinutes(-15);
            var occEnd = eventEnd.AddMinutes(15);
            db.ConfirmedReservations.Add(new ConfirmedReservation
            {
                Id = Guid.NewGuid(),
                BookingRequestId = reqId,
                VenueId = reservedVenue.Id,
                ReservationReference = $"RES-REC-{suffix.ToUpperInvariant()}",
                EventTitle = "Confirmed Research Forum",
                EventStartUtc = eventStart,
                EventEndUtc = eventEnd,
                SetupMinutes = 15,
                CleanupMinutes = 15,
                OccupiedStartUtc = occStart,
                OccupiedEndUtc = occEnd,
                OccupiedRange = new NpgsqlRange<DateTime>(occStart, true, occEnd, false),
                ConfirmedByUserId = coordUser.Id,
                ConfirmedAtUtc = DateTime.UtcNow,
                CreatedAtUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        // 5. Unverified + Missing Accessibility + Too Small Hall
        var unverifiedVenue = await CreateVenueAsync(adminClient, $"Unverified Small {suffix}", 40, "Departmental", bldBus.Id, 15, 15, false);
        await SendWithCsrfAsync(adminClient, HttpMethod.Put, $"/api/venues/{unverifiedVenue.Id}/capabilities",
            new ReplaceVenueCapabilitiesRequest(
                [new(eqProj.Id, 1)],
                []
            ));

        // Execute recommendation query requiring eqProj x1 and accRamp, preferring bldEng
        var recResp = await coordClient.PostAsJsonAsync("/api/venues/recommendations", new RecommendVenuesRequest(
            EventStartUtc: eventStart,
            EventEndUtc: eventEnd,
            ExpectedAttendance: 80,
            SetupMinutes: null,
            CleanupMinutes: null,
            RequiredEquipment: [new RequiredEquipmentItem(eqProj.Id, 1)],
            RequiredAccessibilityFeatureIds: [accRamp.Id],
            PreferredBuildingId: bldEng.Id
        ));

        recResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var recBody = (await recResp.Content.ReadFromJsonAsync<RecommendVenuesResponse>())!;

        // Only idealVenue and bigVenue pass both equipment + accessibility + availability + capacity
        recBody.RecommendedVenues.Select(v => v.Venue.Id).Should().Equal(idealVenue.Id, bigVenue.Id);

        var rank1 = recBody.RecommendedVenues[0];
        var rank2 = recBody.RecommendedVenues[1];

        rank1.Rank.Should().Be(1);
        rank1.Venue.Id.Should().Be(idealVenue.Id);
        rank1.PreferredBuildingMatched.Should().BeTrue();
        rank1.CanRequestBooking.Should().BeTrue();
        rank1.Availability.SetupMinutes.Should().Be(15); // Venue default applied when null
        rank1.ScoreBreakdown.Sum(s => s.Score).Should().Be(rank1.TotalScore);
        rank1.TotalScore.Should().BeGreaterThan(rank2.TotalScore);

        rank2.Rank.Should().Be(2);
        rank2.Venue.Id.Should().Be(bigVenue.Id);
        rank2.Availability.SetupMinutes.Should().Be(45); // Big venue's own default applied when null

        // Check rejected venues have accurate, explainable reasons
        var rejectedBuffer = recBody.RejectedVenues.Single(r => r.Venue.Id == bufferVenue.Id);
        rejectedBuffer.RejectionReasons.Should().ContainSingle(rr =>
            rr.Category == RecommendationRejectionCategories.BufferConflict &&
            rr.Detail.Contains("Morning Lecture"));

        var rejectedReserved = recBody.RejectedVenues.Single(r => r.Venue.Id == reservedVenue.Id);
        rejectedReserved.RejectionReasons.Should().ContainSingle(rr =>
            rr.Category == RecommendationRejectionCategories.SlotUnavailable &&
            rr.Detail.Contains($"RES-REC-{suffix.ToUpperInvariant()}"));

        var rejectedUnverified = recBody.RejectedVenues.Single(r => r.Venue.Id == unverifiedVenue.Id);
        rejectedUnverified.RejectionReasons.Should().Contain(rr => rr.Category == RecommendationRejectionCategories.InsufficientCapacity);
        rejectedUnverified.RejectionReasons.Should().Contain(rr => rr.Category == RecommendationRejectionCategories.AvailabilityUnverified);
        rejectedUnverified.RejectionReasons.Should().Contain(rr => rr.Category == RecommendationRejectionCategories.MissingAccessibilityFeature);

        // Verify coordinator can seamlessly submit a booking request for the #1 recommended venue
        var bookingResp = await SendWithCsrfAsync(coordClient, HttpMethod.Post, $"/api/venues/{rank1.Venue.Id}/booking-requests",
            new CreateBookingRequest(
                EventTitle: $"Recommended Workshop {suffix}",
                Description: "Booked via Phase 5 recommendations",
                ExpectedAttendance: 80,
                EventStartUtc: rank1.Availability.EventStartUtc,
                EventEndUtc: rank1.Availability.EventEndUtc,
                SetupMinutes: rank1.Availability.SetupMinutes,
                CleanupMinutes: rank1.Availability.CleanupMinutes,
                IdempotencyKey: $"rec-book-{suffix}"
            ));
        bookingResp.StatusCode.Should().Be(HttpStatusCode.Created);
    }
}
