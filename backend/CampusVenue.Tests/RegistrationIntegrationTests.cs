using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Modules.Events.Domain;
using CampusVenue.Api.Modules.Events.Features.Management;
using CampusVenue.Api.Modules.Events.Features.PublicCatalog;
using CampusVenue.Api.Modules.Events.Features.Sessions;
using CampusVenue.Api.Modules.Facilities.Domain;
using CampusVenue.Api.Modules.Identity.Domain;
using CampusVenue.Api.Modules.Identity.Features.Auth;
using CampusVenue.Api.Modules.Identity.Features.TwoFactor;
using CampusVenue.Api.Modules.Registrations.Domain;
using CampusVenue.Api.Modules.Registrations.Features.Availability;
using CampusVenue.Api.Modules.Registrations.Features.CoordinatorManagement;
using CampusVenue.Api.Modules.Registrations.Features.MyRegistrations;
using CampusVenue.Api.Modules.Registrations.Features.Register;
using CampusVenue.Api.Modules.Registrations.Features.Tickets;
using CampusVenue.Api.Modules.Registrations.Services;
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
public class RegistrationIntegrationTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;

    public RegistrationIntegrationTests(TestWebApplicationFactory factory)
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

    private async Task<ApplicationUser> EnsureUserAsync(
        string email,
        string password,
        string? explicitRole = null)
    {
        using var scope = _factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();

        if (!string.IsNullOrWhiteSpace(explicitRole) && !await roleManager.RoleExistsAsync(explicitRole))
        {
            await roleManager.CreateAsync(new ApplicationRole
            {
                Id = Guid.NewGuid(),
                Name = explicitRole,
                NormalizedName = explicitRole.ToUpperInvariant(),
                Description = CampusRoles.GetDescription(explicitRole),
                CreatedAtUtc = DateTime.UtcNow
            });
        }

        var user = await userManager.FindByEmailAsync(email);
        if (user != null)
        {
            user.EmailConfirmed = true;
            await userManager.UpdateAsync(user);
            if (!string.IsNullOrWhiteSpace(explicitRole) && !await userManager.IsInRoleAsync(user, explicitRole))
            {
                await userManager.AddToRoleAsync(user, explicitRole);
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
        if (!string.IsNullOrWhiteSpace(explicitRole))
        {
            (await userManager.AddToRoleAsync(user, explicitRole)).Succeeded.Should().BeTrue();
        }
        return user;
    }

    private async Task<(ApplicationUser User, HttpClient Client)> CreateAuthenticatedUserClientAsync(
        string email,
        string password,
        string? explicitRole = null)
    {
        var user = await EnsureUserAsync(email, password, explicitRole);
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        var resp = await SendWithCsrfAsync(client, HttpMethod.Post, "/api/auth/login", new LoginRequest(email, password));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        return (user, client);
    }

    private async Task<HttpClient> CreateAdminWithMfaClientAsync(string email, string password)
    {
        var user = await EnsureUserAsync(email, password, CampusRoles.UniversityAdmin);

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
        int venueCapacity = 100,
        string? suffixOverride = null)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CampusVenueDbContext>();

        var suffix = suffixOverride ?? Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var now = DateTime.UtcNow;

        var venue = new Venue
        {
            Id = Guid.NewGuid(),
            Name = $"Reg Test Hall {suffix}",
            Code = $"REG-{suffix}",
            Type = "Central",
            ManagingUnit = "University Administration",
            Capacity = venueCapacity,
            OperatingHoursStart = new TimeOnly(8, 0),
            OperatingHoursEnd = new TimeOnly(20, 0),
            MinNoticeHours = 12,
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
            EventTitle = $"Registration Event {suffix}",
            ExpectedAttendance = Math.Min(venueCapacity, 50),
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

    private async Task<ManagedEventDto> CreateAndOptionallyPublishEventAsync(
        HttpClient coordClient,
        Guid reservationId,
        string title,
        string admissionMode,
        DateTime? opensAtUtc,
        DateTime? closesAtUtc,
        int? maxCapacity,
        bool publish = true)
    {
        var createResp = await SendWithCsrfAsync(coordClient, HttpMethod.Post, "/api/events",
            new CreateEventRequest(
                reservationId,
                title,
                "Integration test event",
                EventCategory.Conference,
                "Computer Science",
                null,
                admissionMode,
                opensAtUtc,
                closesAtUtc,
                maxCapacity));

        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await createResp.Content.ReadFromJsonAsync<ManagedEventDto>())!;

        if (publish)
        {
            var pubResp = await SendWithCsrfAsync(coordClient, HttpMethod.Post, $"/api/events/{created.Id}/publish");
            pubResp.StatusCode.Should().Be(HttpStatusCode.OK);
            created = (await pubResp.Content.ReadFromJsonAsync<ManagedEventDto>())!;
        }

        return created;
    }

    [Fact]
    public async Task AdmissionConfiguration_AndCoordinatorGovernance_EnforcesCapacityModeLocksAndBoundaries()
    {
        const string pwd = "RegGovPass2026!";
        var suffix = Guid.NewGuid().ToString("N")[..6];

        var (coord, coordClient) = await CreateAuthenticatedUserClientAsync($"reg-coord-{suffix}@campus.internal", pwd, CampusRoles.EventCoordinator);
        var (_, otherCoordClient) = await CreateAuthenticatedUserClientAsync($"reg-coord2-{suffix}@campus.internal", pwd, CampusRoles.EventCoordinator);
        var (participant, partClient) = await CreateAuthenticatedUserClientAsync($"reg-part-{suffix}@campus.internal", pwd, null); // implicit Participant
        var (_, pwdAdminClient) = await CreateAuthenticatedUserClientAsync($"reg-pwdadmin-{suffix}@campus.internal", pwd, CampusRoles.UniversityAdmin);
        var mfaAdminClient = await CreateAdminWithMfaClientAsync($"reg-mfaadmin-{suffix}@campus.internal", pwd);
        var anonClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var startUtc = DateTime.UtcNow.AddDays(10);
        var endUtc = startUtc.AddHours(4);
        var (_, resBig) = await SeedVenueAndConfirmedReservationAsync(coord.Id, startUtc, endUtc, venueCapacity: 80, suffixOverride: $"B{suffix}".ToUpperInvariant());
        var (_, resSmall) = await SeedVenueAndConfirmedReservationAsync(coord.Id, startUtc.AddDays(1), startUtc.AddDays(1).AddHours(4), venueCapacity: 20, suffixOverride: $"S{suffix}".ToUpperInvariant());

        var opensAt = DateTime.UtcNow.AddHours(-1);
        var closesAt = startUtc.AddHours(-1);

        // 1. Reject capacity exceeding venue capacity (81 > 80) -> 400
        var overCapResp = await SendWithCsrfAsync(coordClient, HttpMethod.Post, "/api/events",
            new CreateEventRequest(resBig.Id, "Too Big Event", null, EventCategory.Seminar, "CSE", null, EventAdmissionMode.GeneralAdmission, opensAt, closesAt, 81));
        overCapResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 2. Reject registration closing time >= first session start -> 400
        var lateCloseResp = await SendWithCsrfAsync(coordClient, HttpMethod.Post, "/api/events",
            new CreateEventRequest(resBig.Id, "Late Close Event", null, EventCategory.Seminar, "CSE", null, EventAdmissionMode.GeneralAdmission, opensAt, startUtc, 40));
        lateCloseResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 3. Create valid GeneralAdmission event with capacity 30 and publish
        var ev = await CreateAndOptionallyPublishEventAsync(
            coordClient, resBig.Id, $"Governed Conference {suffix}", EventAdmissionMode.GeneralAdmission, opensAt, closesAt, 30, publish: true);
        ev.AdmissionMode.Should().Be(EventAdmissionMode.GeneralAdmission);
        ev.MaxRegistrationCapacity.Should().Be(30);
        ev.AvailableVenueCapacity.Should().Be(80);
        ev.RemainingCapacity.Should().Be(30);

        // 4. Adding a session on a smaller venue (20 < 30) is rejected with 400
        var smallSessionResp = await SendWithCsrfAsync(coordClient, HttpMethod.Post, $"/api/events/{ev.Id}/sessions",
            new AddEventSessionRequest("Small Lab Track", null, startUtc.AddDays(1), startUtc.AddDays(1).AddHours(2), resSmall.Id));
        smallSessionResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 5. Participant registers -> 201 Confirmed
        var reg1Resp = await SendWithCsrfAsync(partClient, HttpMethod.Post, $"/api/events/{ev.Id}/registrations");
        reg1Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var reg2Resp = await SendWithCsrfAsync(coordClient, HttpMethod.Post, $"/api/events/{ev.Id}/registrations");
        reg2Resp.StatusCode.Should().Be(HttpStatusCode.Created);

        // Now active count = 2. Reducing capacity below 2 (to 1) -> 409 Conflict
        var reduceBelowResp = await SendWithCsrfAsync(coordClient, HttpMethod.Put, $"/api/events/{ev.Id}",
            new UpdateEventRequest(ev.Title, ev.Description, ev.Category, ev.OrganizingUnit, EventAdmissionMode.GeneralAdmission, opensAt, closesAt, 1));
        reduceBelowResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Changing admission mode while active registrations exist -> 409 Conflict
        var modeSwitchResp = await SendWithCsrfAsync(coordClient, HttpMethod.Put, $"/api/events/{ev.Id}",
            new UpdateEventRequest(ev.Title, ev.Description, ev.Category, ev.OrganizingUnit, EventAdmissionMode.AssignedSeating, opensAt, closesAt, 30));
        modeSwitchResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Reducing capacity down to exact active count (2) succeeds -> 200 OK
        var reduceExactResp = await SendWithCsrfAsync(coordClient, HttpMethod.Put, $"/api/events/{ev.Id}",
            new UpdateEventRequest(ev.Title, ev.Description, ev.Category, ev.OrganizingUnit, EventAdmissionMode.GeneralAdmission, opensAt, closesAt, 2));
        reduceExactResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updatedEv = (await reduceExactResp.Content.ReadFromJsonAsync<ManagedEventDto>())!;
        updatedEv.RemainingCapacity.Should().Be(0);

        // 6. Unpublish back to Draft, attempt to delete Draft event that has registrations -> 409 Conflict
        (await SendWithCsrfAsync(coordClient, HttpMethod.Post, $"/api/events/{ev.Id}/unpublish")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await SendWithCsrfAsync(coordClient, HttpMethod.Delete, $"/api/events/{ev.Id}")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await SendWithCsrfAsync(coordClient, HttpMethod.Post, $"/api/events/{ev.Id}/publish")).StatusCode.Should().Be(HttpStatusCode.OK);

        // 7. Attendee list and summary authorization:
        (await anonClient.GetAsync($"/api/events/{ev.Id}/registrations")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonClient.GetAsync($"/api/events/{ev.Id}/registrations/summary")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await partClient.GetAsync($"/api/events/{ev.Id}/registrations")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await otherCoordClient.GetAsync($"/api/events/{ev.Id}/registrations")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await pwdAdminClient.GetAsync($"/api/events/{ev.Id}/registrations")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await pwdAdminClient.GetAsync($"/api/events/{ev.Id}/registrations/summary")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var ownerAttendeesResp = await coordClient.GetAsync($"/api/events/{ev.Id}/registrations");
        ownerAttendeesResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var attendees = (await ownerAttendeesResp.Content.ReadFromJsonAsync<EventAttendeesResponse>())!;
        attendees.Summary.ActiveRegistrationCount.Should().Be(2);
        attendees.Summary.ConfirmedCount.Should().Be(2);
        attendees.Summary.ValidTicketsCount.Should().Be(2);
        attendees.Items.Should().HaveCount(2);
        attendees.Items.Should().Contain(a => a.ParticipantEmail == participant.Email);

        // MFA-verified UniversityAdmin can also inspect summary & attendee list
        var adminSummaryResp = await mfaAdminClient.GetAsync($"/api/events/{ev.Id}/registrations/summary");
        adminSummaryResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Public endpoints MUST NOT leak attendee email addresses
        var publicListRaw = await (await anonClient.GetAsync($"/api/events?search={Uri.EscapeDataString(suffix)}")).Content.ReadAsStringAsync();
        publicListRaw.Should().NotContain(participant.Email!);
        var publicAvailRaw = await (await anonClient.GetAsync($"/api/events/{ev.Id}/registration-availability")).Content.ReadAsStringAsync();
        publicAvailRaw.Should().NotContain(participant.Email!);
    }

    [Fact]
    public async Task RegistrationWorkflow_EnforcesModesWindowDuplicatesTicketSecurityAndCancellation()
    {
        const string pwd = "RegFlowPass2026!";
        var suffix = Guid.NewGuid().ToString("N")[..6];

        var (coord, coordClient) = await CreateAuthenticatedUserClientAsync($"flow-coord-{suffix}@campus.internal", pwd, CampusRoles.EventCoordinator);
        var (p1, p1Client) = await CreateAuthenticatedUserClientAsync($"flow-p1-{suffix}@campus.internal", pwd, null);
        var (p2, p2Client) = await CreateAuthenticatedUserClientAsync($"flow-p2-{suffix}@campus.internal", pwd, CampusRoles.FacilityAdmin);
        var mfaAdminClient = await CreateAdminWithMfaClientAsync($"flow-mfa-{suffix}@campus.internal", pwd);
        var pwdAdminClient = await CreateAuthenticatedUserClientAsync($"flow-pwdadm-{suffix}@campus.internal", pwd, CampusRoles.UniversityAdmin);
        var anonClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var start1 = DateTime.UtcNow.AddDays(12);
        var (_, resGa) = await SeedVenueAndConfirmedReservationAsync(coord.Id, start1, start1.AddHours(3), 50, $"G{suffix}".ToUpperInvariant());
        var (_, resAs) = await SeedVenueAndConfirmedReservationAsync(coord.Id, start1.AddDays(1), start1.AddDays(1).AddHours(3), 50, $"A{suffix}".ToUpperInvariant());
        var (_, resOpen) = await SeedVenueAndConfirmedReservationAsync(coord.Id, start1.AddDays(2), start1.AddDays(2).AddHours(3), 50, $"O{suffix}".ToUpperInvariant());
        var (_, resDraft) = await SeedVenueAndConfirmedReservationAsync(coord.Id, start1.AddDays(3), start1.AddDays(3).AddHours(3), 50, $"D{suffix}".ToUpperInvariant());
        var (_, resFuture) = await SeedVenueAndConfirmedReservationAsync(coord.Id, start1.AddDays(4), start1.AddDays(4).AddHours(3), 50, $"F{suffix}".ToUpperInvariant());
        var (_, resClosed) = await SeedVenueAndConfirmedReservationAsync(coord.Id, start1.AddDays(5), start1.AddDays(5).AddHours(3), 50, $"C{suffix}".ToUpperInvariant());

        var openNow = DateTime.UtcNow.AddHours(-2);
        var closeLater = start1.AddHours(-1);

        var gaEvent = await CreateAndOptionallyPublishEventAsync(coordClient, resGa.Id, $"GA Event {suffix}", EventAdmissionMode.GeneralAdmission, openNow, closeLater, 2, publish: true);
        var asEvent = await CreateAndOptionallyPublishEventAsync(coordClient, resAs.Id, $"Seating Event {suffix}", EventAdmissionMode.AssignedSeating, openNow, start1.AddDays(1).AddHours(-1), 5, publish: true);
        var openEvent = await CreateAndOptionallyPublishEventAsync(coordClient, resOpen.Id, $"Open Event {suffix}", EventAdmissionMode.Open, null, null, null, publish: true);
        var draftEvent = await CreateAndOptionallyPublishEventAsync(coordClient, resDraft.Id, $"Draft GA {suffix}", EventAdmissionMode.GeneralAdmission, openNow, start1.AddDays(3).AddHours(-1), 10, publish: false);
        var futureEvent = await CreateAndOptionallyPublishEventAsync(coordClient, resFuture.Id, $"Future Window {suffix}", EventAdmissionMode.GeneralAdmission, DateTime.UtcNow.AddDays(1), start1.AddDays(4).AddHours(-1), 10, publish: true);
        var closedEvent = await CreateAndOptionallyPublishEventAsync(coordClient, resClosed.Id, $"Closed Window {suffix}", EventAdmissionMode.GeneralAdmission, DateTime.UtcNow.AddDays(-2), DateTime.UtcNow.AddMinutes(-5), 10, publish: true);

        // 1. Anonymous & CSRF checks
        (await anonClient.PostAsync($"/api/events/{gaEvent.Id}/registrations", null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonClient.GetAsync("/api/registrations/my")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonClient.GetAsync("/api/tickets/my")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await p1Client.PostAsync($"/api/events/{gaEvent.Id}/registrations", null)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 2. Draft, Open, NotYetOpen, and Closed window rejections
        (await SendWithCsrfAsync(p1Client, HttpMethod.Post, $"/api/events/{draftEvent.Id}/registrations")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await anonClient.GetAsync($"/api/events/{draftEvent.Id}/registration-availability")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await p1Client.GetAsync($"/api/events/{draftEvent.Id}/registration-availability")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var openAvail = await anonClient.GetFromJsonAsync<EventRegistrationAvailabilityDto>($"/api/events/{openEvent.Id}/registration-availability");
        openAvail!.RegistrationRequired.Should().BeFalse();
        openAvail.CanRegister.Should().BeFalse();
        openAvail.UnavailableReason.Should().Contain("No registration required");
        (await SendWithCsrfAsync(p1Client, HttpMethod.Post, $"/api/events/{openEvent.Id}/registrations")).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var futureAvail = await p1Client.GetFromJsonAsync<EventRegistrationAvailabilityDto>($"/api/events/{futureEvent.Id}/registration-availability");
        futureAvail!.WindowStatus.Should().Be(RegistrationWindowStatus.NotYetOpen);
        futureAvail.CanRegister.Should().BeFalse();
        (await SendWithCsrfAsync(p1Client, HttpMethod.Post, $"/api/events/{futureEvent.Id}/registrations")).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var closedAvail = await p1Client.GetFromJsonAsync<EventRegistrationAvailabilityDto>($"/api/events/{closedEvent.Id}/registration-availability");
        closedAvail!.WindowStatus.Should().Be(RegistrationWindowStatus.Closed);
        closedAvail.CanRegister.Should().BeFalse();
        (await SendWithCsrfAsync(p1Client, HttpMethod.Post, $"/api/events/{closedEvent.Id}/registrations")).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 3. AssignedSeating reserves place as AwaitingSeatSelection with NO ticket
        var asRegResp = await SendWithCsrfAsync(p1Client, HttpMethod.Post, $"/api/events/{asEvent.Id}/registrations");
        asRegResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var asReg = (await asRegResp.Content.ReadFromJsonAsync<RegistrationDetailDto>())!;
        asReg.Status.Should().Be(RegistrationStatus.AwaitingSeatSelection);
        asReg.SeatSelectionPending.Should().BeTrue();
        asReg.Ticket.Should().BeNull();
        asReg.AdmissionNotice.Should().Contain("later phase");

        var myTicketsBeforeGa = await p1Client.GetFromJsonAsync<List<TicketSummaryDto>>("/api/tickets/my");
        myTicketsBeforeGa.Should().BeEmpty();

        // 4. GeneralAdmission registers P1, issues Valid digital ticket with protected QR code
        var gaRegResp = await SendWithCsrfAsync(p1Client, HttpMethod.Post, $"/api/events/{gaEvent.Id}/registrations");
        gaRegResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var gaReg = (await gaRegResp.Content.ReadFromJsonAsync<RegistrationDetailDto>())!;
        gaReg.Status.Should().Be(RegistrationStatus.Confirmed);
        gaReg.Ticket.Should().NotBeNull();
        gaReg.Ticket!.Status.Should().Be(TicketStatus.Valid);
        gaReg.Ticket.TicketReference.Should().StartWith("TKT-");

        // Duplicate registration by P1 -> 409 Conflict
        (await SendWithCsrfAsync(p1Client, HttpMethod.Post, $"/api/events/{gaEvent.Id}/registrations")).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Verify partial unique index at DB level rejects duplicate active row directly
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CampusVenueDbContext>();
            db.EventRegistrations.Add(new EventRegistration
            {
                Id = Guid.NewGuid(),
                EventId = gaEvent.Id,
                ParticipantUserId = p1.Id,
                AdmissionModeSnapshot = EventAdmissionMode.GeneralAdmission,
                Status = RegistrationStatus.Confirmed,
                RegisteredAtUtc = DateTime.UtcNow,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            });
            var act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }

        // 5. Ticket ownership & QR payload security
        var p1TicketResp = await p1Client.GetAsync($"/api/tickets/{gaReg.Ticket.TicketReference}");
        p1TicketResp.StatusCode.Should().Be(HttpStatusCode.OK);
        p1TicketResp.Headers.CacheControl!.NoStore.Should().BeTrue();
        var p1Ticket = (await p1TicketResp.Content.ReadFromJsonAsync<TicketDetailDto>())!;
        p1Ticket.Status.Should().Be(TicketStatus.Valid);
        p1Ticket.QrPayload.Should().StartWith("CV1.");
        p1Ticket.QrPayload.Should().NotContain(p1.Email!);
        p1Ticket.QrPayload.Should().NotContain(p1.Id.ToString());
        p1Ticket.QrPayload.Should().NotContain(gaReg.Id.ToString());
        p1Ticket.QrPayload.Should().NotContain(gaReg.Ticket.TicketReference);
        p1Ticket.QrCodeSvg.Should().Contain("<svg");
        p1Ticket.QrCodeSvg.Should().NotContain(p1.Email!);
        p1Ticket.QrCodeDataUrl.Should().StartWith("data:image/svg+xml;utf8,");

        // Verify server ITicketQrCodeService decrypts payload validly
        using (var scope = _factory.Services.CreateScope())
        {
            var qrSvc = scope.ServiceProvider.GetRequiredService<ITicketQrCodeService>();
            qrSvc.TryUnprotectPayload(p1Ticket.QrPayload!, out var decoded).Should().BeTrue();
            decoded!.Ref.Should().Be(gaReg.Ticket.TicketReference);
        }

        // Non-owners (another participant, event coordinator, and even MFA admin!) get 403 Forbidden
        (await p2Client.GetAsync($"/api/tickets/{gaReg.Ticket.TicketReference}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await coordClient.GetAsync($"/api/tickets/{gaReg.Ticket.TicketReference}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await mfaAdminClient.GetAsync($"/api/tickets/{gaReg.Ticket.TicketReference}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await anonClient.GetAsync($"/api/tickets/{gaReg.Ticket.TicketReference}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 6. Fill capacity (2/2) with P2, then P3 is rejected with 409 Full
        (await SendWithCsrfAsync(p2Client, HttpMethod.Post, $"/api/events/{gaEvent.Id}/registrations")).StatusCode.Should().Be(HttpStatusCode.Created);
        var (_, p3Client) = await CreateAuthenticatedUserClientAsync($"flow-p3-{suffix}@campus.internal", pwd, null);
        var fullResp = await SendWithCsrfAsync(p3Client, HttpMethod.Post, $"/api/events/{gaEvent.Id}/registrations");
        fullResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 7. Non-owner / password-only admin cannot cancel P1's registration -> 403 Forbidden
        (await SendWithCsrfAsync(p2Client, HttpMethod.Post, $"/api/registrations/{gaReg.Id}/cancel")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendWithCsrfAsync(pwdAdminClient.Client, HttpMethod.Post, $"/api/registrations/{gaReg.Id}/cancel")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 8. P1 cancels registration -> ticket revoked, QR withheld, capacity restored so P3 can register
        var cancelResp = await SendWithCsrfAsync(p1Client, HttpMethod.Post, $"/api/registrations/{gaReg.Id}/cancel");
        cancelResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var cancelledReg = (await cancelResp.Content.ReadFromJsonAsync<RegistrationDetailDto>())!;
        cancelledReg.Status.Should().Be(RegistrationStatus.Cancelled);
        cancelledReg.CancelledAtUtc.Should().NotBeNull();
        cancelledReg.Ticket!.Status.Should().Be(TicketStatus.Revoked);
        cancelledReg.Ticket.RevokedAtUtc.Should().NotBeNull();

        // Double cancel rejected with 409
        (await SendWithCsrfAsync(p1Client, HttpMethod.Post, $"/api/registrations/{gaReg.Id}/cancel")).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Revoked ticket reflects revocation and withholds active QR code
        var revokedTicket = await p1Client.GetFromJsonAsync<TicketDetailDto>($"/api/tickets/{gaReg.Ticket.TicketReference}");
        revokedTicket!.Status.Should().Be(TicketStatus.Revoked);
        revokedTicket.QrPayload.Should().BeNull();
        revokedTicket.QrCodeSvg.Should().BeNull();
        revokedTicket.QrCodeDataUrl.Should().BeNull();

        // Freed spot now allows P3 to register!
        var p3RegResp = await SendWithCsrfAsync(p3Client, HttpMethod.Post, $"/api/events/{gaEvent.Id}/registrations");
        p3RegResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var p3Reg = (await p3RegResp.Content.ReadFromJsonAsync<RegistrationDetailDto>())!;

        // 9. MFA-verified UniversityAdmin can perform administrative cancellation override
        var adminCancelResp = await SendWithCsrfAsync(mfaAdminClient, HttpMethod.Post, $"/api/registrations/{p3Reg.Id}/cancel");
        adminCancelResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var adminCancelled = (await adminCancelResp.Content.ReadFromJsonAsync<RegistrationDetailDto>())!;
        adminCancelled.Status.Should().Be(RegistrationStatus.Cancelled);
        adminCancelled.Ticket!.RevocationReason.Should().Contain("administrator");

        // 10. P1 can re-register after prior cancellation (partial unique index ignores Cancelled)
        var reregResp = await SendWithCsrfAsync(p1Client, HttpMethod.Post, $"/api/events/{gaEvent.Id}/registrations");
        reregResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var myRegs = await p1Client.GetFromJsonAsync<List<MyRegistrationDto>>("/api/registrations/my");
        myRegs.Should().HaveCount(3); // 1 AwaitingSeatSelection + 1 Cancelled GA + 1 new Confirmed GA
        myRegs!.Count(r => r.EventId == gaEvent.Id && r.Status == RegistrationStatus.Cancelled).Should().Be(1);
        myRegs.Count(r => r.EventId == gaEvent.Id && r.Status == RegistrationStatus.Confirmed).Should().Be(1);

        // Also check p2 holds valid ticket
        var p2Tickets = await p2Client.GetFromJsonAsync<List<TicketSummaryDto>>("/api/tickets/my");
        p2Tickets.Should().ContainSingle(t => t.EventId == gaEvent.Id && t.Status == TicketStatus.Valid);
        _ = p2.Id;
    }

    [Fact]
    public async Task ConcurrentRegistration_AgainstFinalAvailablePlace_AllowsExactlyOneWinnerAndPreventsOverbooking()
    {
        const string pwd = "RacePass2026!";
        var suffix = Guid.NewGuid().ToString("N")[..6];

        var (coord, coordClient) = await CreateAuthenticatedUserClientAsync($"race-coord-{suffix}@campus.internal", pwd, CampusRoles.EventCoordinator);
        var startUtc = DateTime.UtcNow.AddDays(15);
        var (_, res) = await SeedVenueAndConfirmedReservationAsync(coord.Id, startUtc, startUtc.AddHours(4), 100, $"RC{suffix}".ToUpperInvariant());

        // Event capacity = 2; pre-fill 1 place so exactly 1 final place remains
        var ev = await CreateAndOptionallyPublishEventAsync(
            coordClient,
            res.Id,
            $"Final Spot Race {suffix}",
            EventAdmissionMode.GeneralAdmission,
            DateTime.UtcNow.AddHours(-1),
            startUtc.AddHours(-1),
            maxCapacity: 2,
            publish: true);

        var (_, seedClient) = await CreateAuthenticatedUserClientAsync($"race-seed-{suffix}@campus.internal", pwd, null);
        (await SendWithCsrfAsync(seedClient, HttpMethod.Post, $"/api/events/{ev.Id}/registrations")).StatusCode.Should().Be(HttpStatusCode.Created);

        // Launch 6 simultaneous participant requests competing for the single remaining place
        const int contenderCount = 6;
        var contenders = new List<(HttpClient Client, string Csrf)>(contenderCount);
        for (var i = 0; i < contenderCount; i++)
        {
            var (_, c) = await CreateAuthenticatedUserClientAsync($"race-u{i}-{suffix}@campus.internal", pwd, null);
            var csrf = await GetAntiforgeryTokenAsync(c);
            contenders.Add((c, csrf));
        }

        var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = contenders.Select(async item =>
        {
            await startGate.Task;
            var req = new HttpRequestMessage(HttpMethod.Post, $"/api/events/{ev.Id}/registrations");
            req.Headers.Add("X-XSRF-TOKEN", item.Csrf);
            return await item.Client.SendAsync(req);
        }).ToList();

        startGate.SetResult();
        var responses = await Task.WhenAll(tasks);

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).Should().Be(contenderCount - 1);

        // Verify PostgreSQL state directly: quota active_count == 2, active registrations == 2, valid tickets == 2
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CampusVenueDbContext>();
            var quota = await db.EventRegistrationQuotas.AsNoTracking().FirstAsync(q => q.EventId == ev.Id);
            quota.MaxCapacity.Should().Be(2);
            quota.ActiveCount.Should().Be(2);

            var activeRegs = await db.EventRegistrations.AsNoTracking()
                .CountAsync(r => r.EventId == ev.Id && r.Status != RegistrationStatus.Cancelled);
            activeRegs.Should().Be(2);

            var validTickets = await db.EventTickets.AsNoTracking()
                .CountAsync(t => t.EventId == ev.Id && t.Status == TicketStatus.Valid);
            validTickets.Should().Be(2);

            // Also verify PostgreSQL check constraint rejects direct over-capacity quota update
            var updateQuota = async () => await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE event_registration_quotas SET active_count = 3 WHERE event_id = {ev.Id}");
            await updateQuota.Should().ThrowAsync<Npgsql.PostgresException>();
        }

        // Also test simultaneous duplicate requests by the SAME user against an open event
        var (_, resDup) = await SeedVenueAndConfirmedReservationAsync(coord.Id, startUtc.AddDays(1), startUtc.AddDays(1).AddHours(4), 50, $"DP{suffix}".ToUpperInvariant());
        var dupEvent = await CreateAndOptionallyPublishEventAsync(
            coordClient,
            resDup.Id,
            $"Duplicate Race {suffix}",
            EventAdmissionMode.GeneralAdmission,
            DateTime.UtcNow.AddHours(-1),
            startUtc.AddDays(1).AddHours(-1),
            maxCapacity: 10,
            publish: true);

        const int dupAttempts = 4;
        var sameUserClients = new List<(HttpClient Client, string Csrf)>(dupAttempts);
        for (var i = 0; i < dupAttempts; i++)
        {
            var (_, c) = await CreateAuthenticatedUserClientAsync($"race-same-{suffix}@campus.internal", pwd, null);
            var csrf = await GetAntiforgeryTokenAsync(c);
            sameUserClients.Add((c, csrf));
        }

        var dupGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var dupTasks = sameUserClients.Select(async item =>
        {
            await dupGate.Task;
            var req = new HttpRequestMessage(HttpMethod.Post, $"/api/events/{dupEvent.Id}/registrations");
            req.Headers.Add("X-XSRF-TOKEN", item.Csrf);
            return await item.Client.SendAsync(req);
        }).ToList();

        dupGate.SetResult();
        var dupResponses = await Task.WhenAll(dupTasks);

        dupResponses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(1);
        dupResponses.Count(r => r.StatusCode == HttpStatusCode.Conflict).Should().Be(dupAttempts - 1);
    }
}
