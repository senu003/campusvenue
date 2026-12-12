using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Infrastructure.Storage;
using CampusVenue.Api.Modules.Events.Domain;
using CampusVenue.Api.Modules.Events.Features.Banners;
using CampusVenue.Api.Modules.Events.Features.Management;
using CampusVenue.Api.Modules.Events.Features.PublicCatalog;
using CampusVenue.Api.Modules.Facilities.Domain;
using CampusVenue.Api.Modules.Identity.Domain;
using CampusVenue.Api.Modules.Identity.Features.Auth;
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
public class EventBannerAndPublicCatalogIntegrationTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;

    public EventBannerAndPublicCatalogIntegrationTests(TestWebApplicationFactory factory)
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

    private async Task<HttpResponseMessage> SendBannerUploadWithCsrfAsync(
        HttpClient client,
        string url,
        string fileName,
        string contentType,
        byte[] bytes,
        string? altText = null)
    {
        var csrf = await GetAntiforgeryTokenAsync(client);
        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        form.Add(fileContent, "file", fileName);
        if (altText != null)
        {
            form.Add(new StringContent(altText), "altText");
        }

        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = form
        };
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

    private async Task<(Building Building, Venue Venue, ConfirmedReservation Reservation)> SeedBuildingVenueAndConfirmedReservationAsync(
        Guid requesterId,
        DateTime eventStartUtc,
        DateTime eventEndUtc,
        string suffix)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CampusVenueDbContext>();
        var now = DateTime.UtcNow;

        var building = new Building
        {
            Id = Guid.NewGuid(),
            Name = $"Academic Complex {suffix}",
            Code = $"BLD-{suffix}",
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        db.Buildings.Add(building);

        var venue = new Venue
        {
            Id = Guid.NewGuid(),
            BuildingId = building.Id,
            Name = $"Grand Seminar Hall {suffix}",
            Code = $"PUB-{suffix}",
            Type = "Central",
            ManagingUnit = "Academic Affairs",
            Capacity = 300,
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
            EventTitle = $"Public Program {suffix}",
            ExpectedAttendance = 180,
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
        return (building, venue, reservation);
    }

    private static byte[] CreateMinimalPng(int width, int height)
    {
        var bytes = new byte[32];
        byte[] sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        Buffer.BlockCopy(sig, 0, bytes, 0, sig.Length);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(8, 4), 13);
        bytes[12] = (byte)'I';
        bytes[13] = (byte)'H';
        bytes[14] = (byte)'D';
        bytes[15] = (byte)'R';
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20, 4), height);
        bytes[24] = 8;
        bytes[25] = 2;
        return bytes;
    }

    private static byte[] CreateMinimalJpeg(int width, int height)
    {
        // SOI + SOF0 segment + EOI
        var bytes = new byte[21];
        bytes[0] = 0xFF;
        bytes[1] = 0xD8;
        bytes[2] = 0xFF;
        bytes[3] = 0xC0;
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(4, 2), 11);
        bytes[6] = 8;
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(7, 2), (ushort)height);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(9, 2), (ushort)width);
        bytes[11] = 3;
        bytes[19] = 0xFF;
        bytes[20] = 0xD9;
        return bytes;
    }

    [Fact]
    public async Task EventBanners_EnforceValidationStorageLifecycleAndDraftIsolation()
    {
        const string pwd = "BannerPass2026!";
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

        var coord = await EnsureUserWithRoleAsync($"banner-coord-{suffix}@campus.internal", pwd, CampusRoles.EventCoordinator);
        var coordClient = await CreateAuthenticatedClientAsync($"banner-coord-{suffix}@campus.internal", pwd, CampusRoles.EventCoordinator);
        var otherCoordClient = await CreateAuthenticatedClientAsync($"banner-other-{suffix}@campus.internal", pwd, CampusRoles.EventCoordinator);
        var anonClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var startUtc = DateTime.UtcNow.Date.AddDays(16).AddHours(4);
        var endUtc = startUtc.AddHours(4);
        var (_, _, res) = await SeedBuildingVenueAndConfirmedReservationAsync(coord.Id, startUtc, endUtc, suffix);

        var createResp = await SendWithCsrfAsync(coordClient, HttpMethod.Post, "/api/events",
            new CreateEventRequest(res.Id, $"Banner Gala {suffix}", "Visual showcase", EventCategory.Cultural, "Arts Society"));
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var ev = (await createResp.Content.ReadFromJsonAsync<ManagedEventDto>())!;

        // 1. Reject invalid SVG disguised as PNG (415 Unsupported Media Type)
        var svgBytes = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"></svg>");
        var svgResp = await SendBannerUploadWithCsrfAsync(coordClient, $"/api/events/{ev.Id}/banner", "fake.png", "image/png", svgBytes);
        svgResp.StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);

        // 2. Reject tiny image dimensions < 16x16 (422 Unprocessable Entity)
        var tinyPng = CreateMinimalPng(8, 8);
        var tinyResp = await SendBannerUploadWithCsrfAsync(coordClient, $"/api/events/{ev.Id}/banner", "tiny.png", "image/png", tinyPng);
        tinyResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // 3. Reject non-owner coordinator upload (403 Forbidden)
        var validPng = CreateMinimalPng(1200, 630);
        var foreignUpload = await SendBannerUploadWithCsrfAsync(otherCoordClient, $"/api/events/{ev.Id}/banner", "banner.png", "image/png", validPng);
        foreignUpload.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 4. Upload valid PNG banner as coordinator owner
        var uploadResp = await SendBannerUploadWithCsrfAsync(
            coordClient,
            $"/api/events/{ev.Id}/banner",
            "symposium-banner.png",
            "image/png",
            validPng,
            "Annual Gala Poster");
        uploadResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var bannerDto = (await uploadResp.Content.ReadFromJsonAsync<EventBannerDto>())!;
        bannerDto.ContentType.Should().Be("image/png");
        bannerDto.Width.Should().Be(1200);
        bannerDto.Height.Should().Be(630);
        bannerDto.AltText.Should().Be("Annual Gala Poster");
        bannerDto.ContentUrl.Should().Be($"/api/events/{ev.Id}/banner");

        string firstStorageKey;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CampusVenueDbContext>();
            var entity = await db.Events.AsNoTracking().FirstAsync(e => e.Id == ev.Id);
            firstStorageKey = entity.BannerStorageKey!;
            firstStorageKey.Should().StartWith($"events/{ev.Id:N}/");

            var storage = scope.ServiceProvider.GetRequiredService<IMediaStorage>();
            await using var read = (await storage.OpenReadAsync(firstStorageKey))!.Stream;
            read.Length.Should().Be(validPng.Length);
        }

        // 5. Draft banner isolation: anonymous -> 401, other user -> 403, owner -> 200 (no-store + nosniff)
        (await anonClient.GetAsync($"/api/events/{ev.Id}/banner")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await otherCoordClient.GetAsync($"/api/events/{ev.Id}/banner")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var ownerBannerResp = await coordClient.GetAsync($"/api/events/{ev.Id}/banner");
        ownerBannerResp.StatusCode.Should().Be(HttpStatusCode.OK);
        ownerBannerResp.Headers.GetValues("X-Content-Type-Options").Should().Contain("nosniff");
        ownerBannerResp.Headers.CacheControl!.NoStore.Should().BeTrue();
        var downloadedBytes = await ownerBannerResp.Content.ReadAsByteArrayAsync();
        downloadedBytes.Should().Equal(validPng);

        // 6. Replace banner with JPEG -> old storage object deleted via IMediaStorage / outbox, new object stored
        var validJpeg = CreateMinimalJpeg(1600, 900);
        var replaceResp = await SendBannerUploadWithCsrfAsync(
            coordClient,
            $"/api/events/{ev.Id}/banner",
            "new-banner.jpg",
            "image/jpeg",
            validJpeg);
        replaceResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var replacedDto = (await replaceResp.Content.ReadFromJsonAsync<EventBannerDto>())!;
        replacedDto.ContentType.Should().Be("image/jpeg");
        replacedDto.Width.Should().Be(1600);
        replacedDto.Height.Should().Be(900);
        replacedDto.AltText.Should().Be("Annual Gala Poster");

        using (var scope = _factory.Services.CreateScope())
        {
            var storage = scope.ServiceProvider.GetRequiredService<IMediaStorage>();
            (await storage.OpenReadAsync(firstStorageKey)).Should().BeNull();
        }

        // 7. Update alt text metadata
        var metaResp = await SendWithCsrfAsync(coordClient, HttpMethod.Put, $"/api/events/{ev.Id}/banner/metadata",
            new UpdateEventBannerMetadataRequest("Updated Gala Banner Alt Text"));
        metaResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await metaResp.Content.ReadFromJsonAsync<EventBannerDto>())!.AltText.Should().Be("Updated Gala Banner Alt Text");

        // 8. Publish event -> anonymous visitor can fetch banner with public cache header
        (await SendWithCsrfAsync(coordClient, HttpMethod.Post, $"/api/events/{ev.Id}/publish")).StatusCode.Should().Be(HttpStatusCode.OK);

        var pubBannerResp = await anonClient.GetAsync($"/api/events/{ev.Id}/banner");
        pubBannerResp.StatusCode.Should().Be(HttpStatusCode.OK);
        pubBannerResp.Headers.CacheControl!.Public.Should().BeTrue();
        (await pubBannerResp.Content.ReadAsByteArrayAsync()).Should().Equal(validJpeg);

        // 9. Delete banner -> 204 No Content and 404 thereafter
        (await SendWithCsrfAsync(coordClient, HttpMethod.Delete, $"/api/events/{ev.Id}/banner")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await anonClient.GetAsync($"/api/events/{ev.Id}/banner")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 10. Upload banner again, unpublish & delete Draft event -> banner object cleaned up from storage
        (await SendBannerUploadWithCsrfAsync(coordClient, $"/api/events/{ev.Id}/banner", "final.png", "image/png", validPng)).StatusCode.Should().Be(HttpStatusCode.OK);
        string thirdKey;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CampusVenueDbContext>();
            thirdKey = (await db.Events.AsNoTracking().FirstAsync(e => e.Id == ev.Id)).BannerStorageKey!;
        }

        (await SendWithCsrfAsync(coordClient, HttpMethod.Post, $"/api/events/{ev.Id}/unpublish")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await SendWithCsrfAsync(coordClient, HttpMethod.Delete, $"/api/events/{ev.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        using (var scope = _factory.Services.CreateScope())
        {
            var storage = scope.ServiceProvider.GetRequiredService<IMediaStorage>();
            (await storage.OpenReadAsync(thirdKey)).Should().BeNull();
        }
    }

    [Fact]
    public async Task PublicListingAndCalendar_IsolatesDrafts_FiltersMultiSessions_AndProtectsPii()
    {
        const string pwd = "PublicCalPass2026!";
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

        var coordEmail = $"pub-coord-{suffix}@campus.internal";
        var coord = await EnsureUserWithRoleAsync(coordEmail, pwd, CampusRoles.EventCoordinator);
        var coordClient = await CreateAuthenticatedClientAsync(coordEmail, pwd, CampusRoles.EventCoordinator);
        var otherClient = await CreateAuthenticatedClientAsync($"pub-viewer-{suffix}@campus.internal", pwd, CampusRoles.Participant);
        var anonClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var day1Start = DateTime.UtcNow.Date.AddDays(20).AddHours(4);
        var day1End = day1Start.AddHours(6);
        var day2Start = DateTime.UtcNow.Date.AddDays(22).AddHours(5);
        var day2End = day2Start.AddHours(4);

        var (bld1, venue1, res1) = await SeedBuildingVenueAndConfirmedReservationAsync(coord.Id, day1Start, day1End, $"P1{suffix}");
        var (_, _, res2) = await SeedBuildingVenueAndConfirmedReservationAsync(coord.Id, day2Start, day2End, $"P2{suffix}");
        var (_, _, resDraft) = await SeedBuildingVenueAndConfirmedReservationAsync(coord.Id, day1Start.AddDays(5), day1Start.AddDays(5).AddHours(3), $"DR{suffix}");

        // Create Event 1 (multi-session across 2 days & 2 venues) and publish
        var pubCreate = await SendWithCsrfAsync(coordClient, HttpMethod.Post, "/api/events",
            new CreateEventRequest(
                res1.Id,
                $"Global AI Forum {suffix}",
                "Keynotes and workshops",
                EventCategory.Conference,
                "Faculty of Computing",
                [
                    new CreateEventSessionInput("Opening Address", "Day 1 Keynote", day1Start, day1Start.AddHours(2), res1.Id),
                    new CreateEventSessionInput("Research Colloquium", "Day 1 Afternoon", day1Start.AddHours(3), day1Start.AddHours(5), res1.Id),
                    new CreateEventSessionInput("Hands-on Lab", "Day 2 Workshop", day2Start, day2End, res2.Id)
                ]));
        pubCreate.StatusCode.Should().Be(HttpStatusCode.Created);
        var pubEvent = (await pubCreate.Content.ReadFromJsonAsync<ManagedEventDto>())!;

        // Create Event 2 and keep as Draft
        var draftCreate = await SendWithCsrfAsync(coordClient, HttpMethod.Post, "/api/events",
            new CreateEventRequest(
                resDraft.Id,
                $"Secret Draft Event {suffix}",
                "Must never appear publicly",
                EventCategory.Workshop,
                "Stealth Lab"));
        draftCreate.StatusCode.Should().Be(HttpStatusCode.Created);
        var draftEvent = (await draftCreate.Content.ReadFromJsonAsync<ManagedEventDto>())!;

        // 1. Draft event never appears in public list/calendar/filters, and detail returns 401/403
        (await anonClient.GetAsync($"/api/events/{draftEvent.Id}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await otherClient.GetAsync($"/api/events/{draftEvent.Id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await coordClient.GetAsync($"/api/events/{draftEvent.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Publish Event 1 (leave Event 2 in Draft)
        (await SendWithCsrfAsync(coordClient, HttpMethod.Post, $"/api/events/{pubEvent.Id}/publish")).StatusCode.Should().Be(HttpStatusCode.OK);

        // 2. Public listing (anonymous) returns Published Event 1 and excludes Draft Event 2
        var listResp = await anonClient.GetAsync($"/api/events?search={Uri.EscapeDataString(suffix)}");
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var rawListJson = await listResp.Content.ReadAsStringAsync();

        // Zero PII / internal reservation reference exposure on public endpoints
        rawListJson.Should().NotContain(coordEmail);
        rawListJson.Should().NotContain(res1.ReservationReference);
        rawListJson.Should().NotContain(draftEvent.Title);

        var paged = JsonSerializer.Deserialize<PagedPublicEventsResponse>(rawListJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        paged.TotalCount.Should().Be(1);
        paged.Items.Should().ContainSingle(e => e.Id == pubEvent.Id && e.SessionCount == 3);

        // 3. Filtering by category, venueId, and buildingId matches accurately
        var byBuildingResp = await anonClient.GetFromJsonAsync<PagedPublicEventsResponse>(
            $"/api/events?buildingId={bld1.Id}&category=Conference");
        byBuildingResp!.Items.Should().Contain(e => e.Id == pubEvent.Id);

        var wrongCategoryResp = await anonClient.GetFromJsonAsync<PagedPublicEventsResponse>(
            $"/api/events?search={Uri.EscapeDataString(suffix)}&category=Sports");
        wrongCategoryResp!.Items.Should().BeEmpty();

        // 4. Public filters endpoint exposes published venues
        var filters = await anonClient.GetFromJsonAsync<PublicEventFiltersResponse>("/api/events/filters");
        filters!.Categories.Should().Contain(EventCategory.Conference);
        filters.Venues.Should().Contain(v => v.VenueId == venue1.Id);

        // 5. Public detail endpoint works anonymously for Published event without leaking PII
        var detailResp = await anonClient.GetAsync($"/api/events/{pubEvent.Id}");
        detailResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var rawDetailJson = await detailResp.Content.ReadAsStringAsync();
        rawDetailJson.Should().NotContain(coordEmail);
        rawDetailJson.Should().NotContain(res1.ReservationReference);
        var detail = JsonSerializer.Deserialize<PublicEventDetailDto>(rawDetailJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        detail.Sessions.Should().HaveCount(3);

        // 6. Public calendar returns all 3 sessions across both days, and excludes Draft sessions
        var calFrom = day1Start.Date.AddDays(-1);
        var calTo = day2Start.Date.AddDays(2);
        var calResp = await anonClient.GetFromJsonAsync<PublicCalendarResponse>(
            $"/api/events/calendar?fromUtc={Uri.EscapeDataString(calFrom.ToString("O"))}&toUtc={Uri.EscapeDataString(calTo.ToString("O"))}&search={Uri.EscapeDataString(suffix)}");

        calResp!.Sessions.Should().HaveCount(3);
        calResp.Sessions.Select(s => s.SessionTitle).Should().ContainInOrder("Opening Address", "Research Colloquium", "Hands-on Lab");

        // Reject calendar query exceeding 93 days
        var tooLongCal = await anonClient.GetAsync(
            $"/api/events/calendar?fromUtc={Uri.EscapeDataString(calFrom.ToString("O"))}&toUtc={Uri.EscapeDataString(calFrom.AddDays(120).ToString("O"))}");
        tooLongCal.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 7. Unpublishing immediately removes event & sessions from public list and calendar
        (await SendWithCsrfAsync(coordClient, HttpMethod.Post, $"/api/events/{pubEvent.Id}/unpublish")).StatusCode.Should().Be(HttpStatusCode.OK);

        var listAfterUnpub = await anonClient.GetFromJsonAsync<PagedPublicEventsResponse>(
            $"/api/events?search={Uri.EscapeDataString(suffix)}");
        listAfterUnpub!.Items.Should().BeEmpty();

        var calAfterUnpub = await anonClient.GetFromJsonAsync<PublicCalendarResponse>(
            $"/api/events/calendar?fromUtc={Uri.EscapeDataString(calFrom.ToString("O"))}&toUtc={Uri.EscapeDataString(calTo.ToString("O"))}&search={Uri.EscapeDataString(suffix)}");
        calAfterUnpub!.Sessions.Should().BeEmpty();
    }
}
