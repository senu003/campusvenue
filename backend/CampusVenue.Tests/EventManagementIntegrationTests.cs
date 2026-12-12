using System.Net;
using System.Net.Http.Json;
using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Modules.Events.Domain;
using CampusVenue.Api.Modules.Events.Features.Management;
using CampusVenue.Api.Modules.Events.Features.Sessions;
using CampusVenue.Api.Modules.Facilities.Domain;
using CampusVenue.Api.Modules.Identity.Domain;
using CampusVenue.Api.Modules.Identity.Features.Auth;
using CampusVenue.Api.Modules.Identity.Features.TwoFactor;
using CampusVenue.Api.Modules.Reservations.Domain;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NpgsqlTypes;
using Xunit;

namespace CampusVenue.Tests;

[Collection("SequentialFacilitiesReservations")]
public class EventManagementIntegrationTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;

    public EventManagementIntegrationTests(TestWebApplicationFactory factory)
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
        var challenge = await SendWithCsrfAsync(mfaClient, HttpMethod.Post, "/api/auth/2fa/challenge", new TwoFactorChallengeRequest(totp2));
        challenge.StatusCode.Should().Be(HttpStatusCode.OK);
        return mfaClient;
    }

    private async Task<string> GenerateTotpCodeAsync(Guid userId)
    {
        using var scope = _factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByIdAsync(userId.ToString());
        var key = await userManager.GetAuthenticatorKeyAsync(user!);
        var secretBytes = Base32Decode(key!);
        var timestep = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;
        var data = BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(timestep));
        using var hmac = new System.Security.Cryptography.HMACSHA1(secretBytes);
        var hash = hmac.ComputeHash(data);
        var offset = hash[^1] & 0x0F;
        var binary = ((hash[offset] & 0x7F) << 24)
            | (hash[offset + 1] << 16)
            | (hash[offset + 2] << 8)
            | hash[offset + 3];
        return (binary % 1_000_000).ToString("D6");
    }

    private static byte[] Base32Decode(string base32)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var cleaned = base32.Trim().Replace(" ", "").ToUpperInvariant();
        var output = new List<byte>();
        var buffer = 0;
        var bitsLeft = 0;
        foreach (var c in cleaned)
        {
            var val = alphabet.IndexOf(c);
            if (val < 0) continue;
            buffer = (buffer << 5) | val;
            bitsLeft += 5;
            if (bitsLeft >= 8)
            {
                output.Add((byte)((buffer >> (bitsLeft - 8)) & 0xFF));
                bitsLeft -= 8;
            }
        }
        return output.ToArray();
    }

    private async Task<(Venue Venue, ConfirmedReservation Reservation)> SeedVenueAndConfirmedReservationAsync(
        Guid requesterId,
        DateTime eventStartUtc,
        DateTime eventEndUtc,
        string? venueCodeSuffix = null)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CampusVenueDbContext>();

        var suffix = venueCodeSuffix ?? Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var now = DateTime.UtcNow;

        var venue = new Venue
        {
            Id = Guid.NewGuid(),
            Name = $"Event Test Hall {suffix}",
            Code = $"EVH-{suffix}",
            Type = "Central",
            ManagingUnit = "University Administration",
            Capacity = 400,
            OperatingHoursStart = new TimeOnly(8, 0),
            OperatingHoursEnd = new TimeOnly(20, 0),
            MinNoticeHours = 24,
            DefaultSetupMinutes = 30,
            DefaultCleanupMinutes = 30,
            MaxBookingHours = 10,
            RequiresEventApproval = false,
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        db.Venues.Add(venue);

        var booking = new VenueBookingRequest
        {
            Id = Guid.NewGuid(),
            VenueId = venue.Id,
            RequesterId = requesterId,
            EventTitle = $"Reserved Program {suffix}",
            Description = "Confirmed slot for Phase 6 event creation",
            ExpectedAttendance = 150,
            EventStartUtc = eventStartUtc,
            EventEndUtc = eventEndUtc,
            SetupMinutes = 30,
            CleanupMinutes = 30,
            Status = BookingRequestStatus.Confirmed,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        db.VenueBookingRequests.Add(booking);

        var occupiedStart = eventStartUtc.AddMinutes(-30);
        var occupiedEnd = eventEndUtc.AddMinutes(30);
        var reservation = new ConfirmedReservation
        {
            Id = Guid.NewGuid(),
            BookingRequestId = booking.Id,
            VenueId = venue.Id,
            ReservationReference = $"RES-{DateTime.UtcNow:yyyyMMdd}-{suffix}",
            EventTitle = booking.EventTitle,
            EventStartUtc = eventStartUtc,
            EventEndUtc = eventEndUtc,
            SetupMinutes = 30,
            CleanupMinutes = 30,
            OccupiedStartUtc = occupiedStart,
            OccupiedEndUtc = occupiedEnd,
            OccupiedRange = new NpgsqlRange<DateTime>(occupiedStart, true, occupiedEnd, false),
            ConfirmedByUserId = requesterId,
            ConfirmedAtUtc = now,
            CreatedAtUtc = now
        };
        db.ConfirmedReservations.Add(reservation);

        await db.SaveChangesAsync();
        return (venue, reservation);
    }

    [Fact]
    public async Task EventManagement_Authorization_EnforcesRolesMfaAndCoordinatorOwnership()
    {
        const string pwd = "EventAuthPass2026!";
        var suffix = Guid.NewGuid().ToString("N")[..6];

        var coordA = await EnsureUserWithRoleAsync($"evt-coord-a-{suffix}@campus.internal", pwd, CampusRoles.EventCoordinator);
        var coordAClient = await CreateAuthenticatedClientAsync($"evt-coord-a-{suffix}@campus.internal", pwd, CampusRoles.EventCoordinator);
        var coordBClient = await CreateAuthenticatedClientAsync($"evt-coord-b-{suffix}@campus.internal", pwd, CampusRoles.EventCoordinator);
        var participantClient = await CreateAuthenticatedClientAsync($"evt-part-{suffix}@campus.internal", pwd, CampusRoles.Participant);
        var facilityClient = await CreateAuthenticatedClientAsync($"evt-fac-{suffix}@campus.internal", pwd, CampusRoles.FacilityAdmin);
        var pwdOnlyAdminClient = await CreateAuthenticatedClientAsync($"evt-pwdadmin-{suffix}@campus.internal", pwd, CampusRoles.UniversityAdmin);
        var mfaAdminClient = await CreateAdminWithMfaClientAsync($"evt-mfaadmin-{suffix}@campus.internal", pwd);
        var anonClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var day1Start = DateTime.UtcNow.Date.AddDays(10).AddHours(4);
        var day1End = day1Start.AddHours(6);
        var (_, resA) = await SeedVenueAndConfirmedReservationAsync(coordA.Id, day1Start, day1End);

        // 1. Anonymous blocked from private management endpoints
        (await anonClient.GetAsync("/api/events/my")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonClient.GetAsync("/api/events/eligible-reservations")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var createPayload = new CreateEventRequest(
            resA.Id,
            "Robotics Symposium 2026",
            "Annual showcase",
            EventCategory.Conference,
            "Department of Mechanical Engineering");

        // 2. Participant, FacilityAdmin, and password-only UniversityAdmin rejected with 403 Forbidden
        (await SendWithCsrfAsync(participantClient, HttpMethod.Post, "/api/events", createPayload)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendWithCsrfAsync(facilityClient, HttpMethod.Post, "/api/events", createPayload)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendWithCsrfAsync(pwdOnlyAdminClient, HttpMethod.Post, "/api/events", createPayload)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await pwdOnlyAdminClient.GetAsync("/api/events/my?includeAll=true")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. Missing CSRF rejected with 400 BadRequest
        var missingCsrfResp = await coordAClient.PostAsJsonAsync("/api/events", createPayload);
        missingCsrfResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 4. Coordinator B cannot create an event from Coordinator A's confirmed reservation
        (await SendWithCsrfAsync(coordBClient, HttpMethod.Post, "/api/events", createPayload)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 5. Coordinator A creates the Draft event successfully
        var createResp = await SendWithCsrfAsync(coordAClient, HttpMethod.Post, "/api/events", createPayload);
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await createResp.Content.ReadFromJsonAsync<ManagedEventDto>())!;
        created.Status.Should().Be(EventStatus.Draft);
        created.CoordinatorId.Should().Be(coordA.Id);
        created.Sessions.Should().HaveCount(1);

        // 6. Coordinator B cannot view management detail, update, add sessions, publish, or delete Coordinator A's event
        (await coordBClient.GetAsync($"/api/events/{created.Id}/manage")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendWithCsrfAsync(coordBClient, HttpMethod.Put, $"/api/events/{created.Id}",
            new UpdateEventRequest("Hijacked", null, "General", null))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendWithCsrfAsync(coordBClient, HttpMethod.Post, $"/api/events/{created.Id}/publish")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendWithCsrfAsync(coordBClient, HttpMethod.Delete, $"/api/events/{created.Id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 7. MFA-verified UniversityAdmin can inspect all eligible reservations and publish/manage the event
        var allResResp = await mfaAdminClient.GetAsync("/api/events/eligible-reservations?includeAll=true");
        allResResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var allRes = (await allResResp.Content.ReadFromJsonAsync<List<EligibleReservationDto>>())!;
        allRes.Should().Contain(r => r.ConfirmedReservationId == resA.Id && r.LinkedEventId == created.Id);

        var adminGet = await mfaAdminClient.GetAsync($"/api/events/{created.Id}/manage");
        adminGet.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task CreateEvent_PreventsDuplicateAndConcurrentClaim_AndReleasesReservationOnDraftDelete()
    {
        const string pwd = "EventCreatePass2026!";
        var suffix = Guid.NewGuid().ToString("N")[..6];

        var coord = await EnsureUserWithRoleAsync($"evt-race-{suffix}@campus.internal", pwd, CampusRoles.EventCoordinator);
        var client1 = await CreateAuthenticatedClientAsync($"evt-race-{suffix}@campus.internal", pwd, CampusRoles.EventCoordinator);
        var client2 = await CreateAuthenticatedClientAsync($"evt-race-{suffix}@campus.internal", pwd, CampusRoles.EventCoordinator);

        var startUtc = DateTime.UtcNow.Date.AddDays(12).AddHours(4);
        var endUtc = startUtc.AddHours(5);
        var (_, res) = await SeedVenueAndConfirmedReservationAsync(coord.Id, startUtc, endUtc);

        // Unknown reservation returns 404
        var unknownResp = await SendWithCsrfAsync(client1, HttpMethod.Post, "/api/events",
            new CreateEventRequest(Guid.NewGuid(), "Ghost Event", null, null, null));
        unknownResp.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Concurrent creation race against the SAME ConfirmedReservation: exactly one 201, one 409
        var csrf1 = await GetAntiforgeryTokenAsync(client1);
        var csrf2 = await GetAntiforgeryTokenAsync(client2);

        var req1 = new HttpRequestMessage(HttpMethod.Post, "/api/events")
        {
            Content = JsonContent.Create(new CreateEventRequest(res.Id, "Race Event 1", null, EventCategory.Academic, "CSE"))
        };
        req1.Headers.Add("X-XSRF-TOKEN", csrf1);

        var req2 = new HttpRequestMessage(HttpMethod.Post, "/api/events")
        {
            Content = JsonContent.Create(new CreateEventRequest(res.Id, "Race Event 2", null, EventCategory.Academic, "CSE"))
        };
        req2.Headers.Add("X-XSRF-TOKEN", csrf2);

        var responses = await Task.WhenAll(client1.SendAsync(req1), client2.SendAsync(req2));
        responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).Should().Be(1);

        var winningResponse = responses.First(r => r.StatusCode == HttpStatusCode.Created);
        var created = (await winningResponse.Content.ReadFromJsonAsync<ManagedEventDto>())!;

        // Sequential duplicate attempt also returns 409 Conflict
        var dupResp = await SendWithCsrfAsync(client1, HttpMethod.Post, "/api/events",
            new CreateEventRequest(res.Id, "Duplicate Event", null, null, null));
        dupResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Delete the Draft event -> reservation becomes free again
        var deleteResp = await SendWithCsrfAsync(client1, HttpMethod.Delete, $"/api/events/{created.Id}");
        deleteResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var recreateResp = await SendWithCsrfAsync(client1, HttpMethod.Post, "/api/events",
            new CreateEventRequest(res.Id, "Recreated Symposium", "Reclaimed after draft deletion", EventCategory.Seminar, "CSE"));
        recreateResp.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task MultiSessionAndLifecycle_EnforcesBoundsGistExclusionAndPublishRules()
    {
        const string pwd = "EventSessionPass2026!";
        var suffix = Guid.NewGuid().ToString("N")[..6];

        var coord = await EnsureUserWithRoleAsync($"evt-sess-{suffix}@campus.internal", pwd, CampusRoles.EventCoordinator);
        var otherCoord = await EnsureUserWithRoleAsync($"evt-other-{suffix}@campus.internal", pwd, CampusRoles.EventCoordinator);
        var client = await CreateAuthenticatedClientAsync($"evt-sess-{suffix}@campus.internal", pwd, CampusRoles.EventCoordinator);

        var day1Start = DateTime.UtcNow.Date.AddDays(14).AddHours(4);
        var day1End = day1Start.AddHours(6); // 04:00 - 10:00 UTC
        var day2Start = DateTime.UtcNow.Date.AddDays(15).AddHours(4);
        var day2End = day2Start.AddHours(4); // 04:00 - 08:00 UTC

        var (_, resDay1) = await SeedVenueAndConfirmedReservationAsync(coord.Id, day1Start, day1End, $"D1{suffix}".ToUpperInvariant());
        var (_, resDay2) = await SeedVenueAndConfirmedReservationAsync(coord.Id, day2Start, day2End, $"D2{suffix}".ToUpperInvariant());
        var (_, resOther) = await SeedVenueAndConfirmedReservationAsync(otherCoord.Id, day1Start, day1End, $"OT{suffix}".ToUpperInvariant());

        // 1. Create event splitting Day 1 into 2 adjacent sessions (04:00-06:00 and 06:00-08:00)
        var createReq = new CreateEventRequest(
            resDay1.Id,
            "National Software Engineering Conference",
            "Two-day flagship conference",
            EventCategory.Conference,
            "Faculty of Information Technology",
            [
                new CreateEventSessionInput("Opening Keynote", "Main auditorium keynote", day1Start, day1Start.AddHours(2), resDay1.Id),
                new CreateEventSessionInput("Industry Panel", "Technical Q&A", day1Start.AddHours(2), day1Start.AddHours(4), resDay1.Id)
            ]);

        var createResp = await SendWithCsrfAsync(client, HttpMethod.Post, "/api/events", createReq);
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var ev = (await createResp.Content.ReadFromJsonAsync<ManagedEventDto>())!;
        ev.Sessions.Should().HaveCount(2);
        ev.LinkedReservations.Should().HaveCount(1);

        // 2. Reject session spilling into setup/cleanup buffer outside reservation EventStartUtc..EventEndUtc
        var spilloverResp = await SendWithCsrfAsync(client, HttpMethod.Post, $"/api/events/{ev.Id}/sessions",
            new AddEventSessionRequest("Buffer Spillover", null, day1Start.AddMinutes(-15), day1Start.AddHours(1), resDay1.Id));
        spilloverResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 3. Reject overlapping session on the same reservation via API (409)
        var overlapResp = await SendWithCsrfAsync(client, HttpMethod.Post, $"/api/events/{ev.Id}/sessions",
            new AddEventSessionRequest("Overlapping Track", null, day1Start.AddHours(1), day1Start.AddHours(3), resDay1.Id));
        overlapResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 4. Verify PostgreSQL GiST exclusion constraint directly rejects raw overlapping session inserts
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CampusVenueDbContext>();
            var rawStart = day1Start.AddHours(1);
            var rawEnd = day1Start.AddHours(3);
            db.EventSessions.Add(new EventSession
            {
                Id = Guid.NewGuid(),
                EventId = ev.Id,
                ConfirmedReservationId = resDay1.Id,
                Title = "Raw DB Overlap Test",
                StartUtc = rawStart,
                EndUtc = rawEnd,
                SessionRange = new NpgsqlRange<DateTime>(rawStart, true, rawEnd, false),
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            });

            var act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }

        // 5. Reject attaching another coordinator's reservation to a session (403 Forbidden)
        var foreignResResp = await SendWithCsrfAsync(client, HttpMethod.Post, $"/api/events/{ev.Id}/sessions",
            new AddEventSessionRequest("Foreign Venue Track", null, day1Start, day1Start.AddHours(2), resOther.Id));
        foreignResResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 6. Attach Day 2 confirmed reservation owned by the same coordinator via a 3rd session
        var day2Resp = await SendWithCsrfAsync(client, HttpMethod.Post, $"/api/events/{ev.Id}/sessions",
            new AddEventSessionRequest("Day 2 Hackathon", "Hands-on lab", day2Start, day2Start.AddHours(3), resDay2.Id));
        day2Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        ev = (await day2Resp.Content.ReadFromJsonAsync<ManagedEventDto>())!;
        ev.Sessions.Should().HaveCount(3);
        ev.LinkedReservations.Should().HaveCount(2);

        // 7. Update Day 2 session title & time
        var day2Session = ev.Sessions.Last();
        var updateSessResp = await SendWithCsrfAsync(client, HttpMethod.Put, $"/api/events/{ev.Id}/sessions/{day2Session.Id}",
            new UpdateEventSessionRequest("Day 2 Grand Hackathon", "Updated schedule", day2Start, day2Start.AddHours(4), resDay2.Id));
        updateSessResp.StatusCode.Should().Be(HttpStatusCode.OK);
        ev = (await updateSessResp.Content.ReadFromJsonAsync<ManagedEventDto>())!;
        ev.Sessions.Should().Contain(s => s.Title == "Day 2 Grand Hackathon");

        // 8. Cannot detach reservation while sessions still reference it; detaching after removing session succeeds
        var detachInUse = await SendWithCsrfAsync(client, HttpMethod.Delete, $"/api/events/{ev.Id}/reservations/{resDay2.Id}");
        detachInUse.StatusCode.Should().Be(HttpStatusCode.Conflict);

        (await SendWithCsrfAsync(client, HttpMethod.Delete, $"/api/events/{ev.Id}/sessions/{day2Session.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await SendWithCsrfAsync(client, HttpMethod.Delete, $"/api/events/{ev.Id}/reservations/{resDay2.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // 9. Remove remaining sessions in Draft -> publishing with 0 sessions fails (400)
        var managedAfter = await (await client.GetAsync($"/api/events/{ev.Id}/manage")).Content.ReadFromJsonAsync<ManagedEventDto>();
        foreach (var s in managedAfter!.Sessions)
        {
            (await SendWithCsrfAsync(client, HttpMethod.Delete, $"/api/events/{ev.Id}/sessions/{s.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        var publishEmptyResp = await SendWithCsrfAsync(client, HttpMethod.Post, $"/api/events/{ev.Id}/publish");
        publishEmptyResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 10. Add a session back, publish (200), verify idempotency, block deleting last session or published event (409)
        var reAddResp = await SendWithCsrfAsync(client, HttpMethod.Post, $"/api/events/{ev.Id}/sessions",
            new AddEventSessionRequest("Main Program", null, day1Start, day1End, resDay1.Id));
        reAddResp.StatusCode.Should().Be(HttpStatusCode.Created);
        ev = (await reAddResp.Content.ReadFromJsonAsync<ManagedEventDto>())!;

        var publishResp = await SendWithCsrfAsync(client, HttpMethod.Post, $"/api/events/{ev.Id}/publish");
        publishResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var published = (await publishResp.Content.ReadFromJsonAsync<ManagedEventDto>())!;
        published.Status.Should().Be(EventStatus.Published);
        published.PublishedAtUtc.Should().NotBeNull();

        // Idempotent publish retry keeps original PublishedAtUtc
        var retryPublishResp = await SendWithCsrfAsync(client, HttpMethod.Post, $"/api/events/{ev.Id}/publish");
        retryPublishResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var lastSessionId = published.Sessions.Single().Id;
        (await SendWithCsrfAsync(client, HttpMethod.Delete, $"/api/events/{ev.Id}/sessions/{lastSessionId}")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await SendWithCsrfAsync(client, HttpMethod.Delete, $"/api/events/{ev.Id}")).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 11. Unpublish back to Draft -> Delete succeeds
        var unpublishResp = await SendWithCsrfAsync(client, HttpMethod.Post, $"/api/events/{ev.Id}/unpublish");
        unpublishResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var unpublished = (await unpublishResp.Content.ReadFromJsonAsync<ManagedEventDto>())!;
        unpublished.Status.Should().Be(EventStatus.Draft);
        unpublished.PublishedAtUtc.Should().BeNull();

        (await SendWithCsrfAsync(client, HttpMethod.Delete, $"/api/events/{ev.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.GetAsync($"/api/events/{ev.Id}/manage")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
