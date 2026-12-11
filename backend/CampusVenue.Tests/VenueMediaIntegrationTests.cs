using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Infrastructure.Storage;
using CampusVenue.Api.Modules.Facilities.Domain;
using CampusVenue.Api.Modules.Facilities.Features.Media;
using CampusVenue.Api.Modules.Facilities.Features.Venues;
using CampusVenue.Api.Modules.Identity.Domain;
using CampusVenue.Api.Modules.Identity.Features.Auth;
using CampusVenue.Api.Modules.Identity.Features.TwoFactor;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Xunit;

namespace CampusVenue.Tests;

public class VenueMediaIntegrationTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;

    public VenueMediaIntegrationTests(TestWebApplicationFactory factory)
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

    private async Task<HttpResponseMessage> SendMultipartWithCsrfAsync(
        HttpClient client,
        HttpMethod method,
        string url,
        params (string FieldName, string FileName, string ContentType, byte[] Bytes)[] files)
    {
        var csrf = await GetAntiforgeryTokenAsync(client);
        using var form = new MultipartFormDataContent();
        foreach (var (fieldName, fileName, contentType, bytes) in files)
        {
            var fileContent = new ByteArrayContent(bytes);
            fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
            form.Add(fileContent, fieldName, fileName);
        }

        var request = new HttpRequestMessage(method, url)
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

        var createResult = await userManager.CreateAsync(user, password);
        createResult.Succeeded.Should().BeTrue();
        var roleResult = await userManager.AddToRoleAsync(user, role);
        roleResult.Succeeded.Should().BeTrue();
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

        var loginResp = await SendWithCsrfAsync(client, HttpMethod.Post, "/api/auth/login", new LoginRequest(email, password));
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        return client;
    }

    private async Task<HttpClient> CreateAdminWithMfaClientAsync(string email, string password)
    {
        var user = await EnsureUserWithRoleAsync(email, password, CampusRoles.UniversityAdmin);

        var setupClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        var loginResp1 = await SendWithCsrfAsync(setupClient, HttpMethod.Post, "/api/auth/login", new LoginRequest(email, password));
        loginResp1.StatusCode.Should().Be(HttpStatusCode.OK);

        var setupResp = await setupClient.GetAsync("/api/auth/2fa/setup");
        setupResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var totpCode1 = await GenerateTotpCodeAsync(user.Id);
        var enableResp = await SendWithCsrfAsync(setupClient, HttpMethod.Post, "/api/auth/2fa/enable", new EnableTwoFactorRequest(password, totpCode1));
        enableResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var mfaClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        var loginResp2 = await SendWithCsrfAsync(mfaClient, HttpMethod.Post, "/api/auth/login", new LoginRequest(email, password));
        loginResp2.StatusCode.Should().Be(HttpStatusCode.OK);

        var totpCode2 = await GenerateTotpCodeAsync(user.Id);
        var challengeResp = await SendWithCsrfAsync(mfaClient, HttpMethod.Post, "/api/auth/2fa/challenge", new TwoFactorChallengeRequest(totpCode2));
        challengeResp.StatusCode.Should().Be(HttpStatusCode.OK);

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

    private async Task<VenueDto> CreateVenueAsync(HttpClient adminClient, string namePrefix = "Media Venue", bool isActive = true)
    {
        var code = $"VMED-{Guid.NewGuid():N}"[..12].ToUpperInvariant();
        var resp = await SendWithCsrfAsync(adminClient, HttpMethod.Post, "/api/venues", new CreateVenueRequest(
            $"{namePrefix} {code}",
            code,
            "Central",
            "Facilities Division",
            250,
            "08:00",
            "20:00",
            24,
            30,
            30,
            8,
            false
        ));
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var venue = await resp.Content.ReadFromJsonAsync<VenueDto>();
        venue.Should().NotBeNull();

        if (!isActive)
        {
            var updateResp = await SendWithCsrfAsync(adminClient, HttpMethod.Put, $"/api/venues/{venue!.Id}", new UpdateVenueRequest(
                venue.Name,
                venue.Type,
                venue.ManagingUnit,
                venue.Capacity,
                venue.OperatingHoursStart,
                venue.OperatingHoursEnd,
                venue.MinNoticeHours,
                venue.DefaultSetupMinutes,
                venue.DefaultCleanupMinutes,
                venue.MaxBookingHours,
                venue.RequiresEventApproval,
                false,
                venue.GeneralRules,
                venue.BuildingId
            ));
            updateResp.StatusCode.Should().Be(HttpStatusCode.OK);
            venue = await updateResp.Content.ReadFromJsonAsync<VenueDto>();
        }

        return venue!;
    }

    private static byte[] CreateValidPng(int width = 120, int height = 80)
    {
        var bytes = new byte[33];
        // PNG signature
        byte[] sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        sig.CopyTo(bytes, 0);
        // IHDR length = 13
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(8, 4), 13);
        // IHDR chunk type
        bytes[12] = (byte)'I';
        bytes[13] = (byte)'H';
        bytes[14] = (byte)'D';
        bytes[15] = (byte)'R';
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20, 4), height);
        bytes[24] = 8; // bit depth
        bytes[25] = 2; // color type RGB
        return bytes;
    }

    private static byte[] CreateValidJpeg(int width = 320, int height = 240)
    {
        // SOI + APP0 (minimal) + SOF0 (length 11: 2 len + 1 prec + 2 h + 2 w + 1 comp + 3 params) + EOI
        var bytes = new byte[22];
        bytes[0] = 0xFF;
        bytes[1] = 0xD8; // SOI
        bytes[2] = 0xFF;
        bytes[3] = 0xE0; // APP0
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(4, 2), 2);
        bytes[6] = 0xFF;
        bytes[7] = 0xC0; // SOF0
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(8, 2), 11);
        bytes[10] = 8; // precision
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(11, 2), (ushort)height);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(13, 2), (ushort)width);
        bytes[15] = 1; // components
        bytes[20] = 0xFF;
        bytes[21] = 0xD9; // EOI
        return bytes;
    }

    private static byte[] CreateValidWebp(int width = 200, int height = 150)
    {
        var bytes = new byte[30];
        Encoding.ASCII.GetBytes("RIFF").CopyTo(bytes, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4, 4), 22);
        Encoding.ASCII.GetBytes("WEBP").CopyTo(bytes, 8);
        Encoding.ASCII.GetBytes("VP8 ").CopyTo(bytes, 12);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(16, 4), 10);
        bytes[23] = 0x9D;
        bytes[24] = 0x01;
        bytes[25] = 0x2A;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(26, 2), (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(28, 2), (ushort)height);
        return bytes;
    }

    [Fact]
    public async Task UploadAndListMedia_ValidatesSignaturesAndMetadata_AndNeverExposesPaths()
    {
        var adminClient = await CreateAdminWithMfaClientAsync($"admin-med1-{Guid.NewGuid():N}@campus.internal", "P@ssword123!");
        var participantClient = await CreateAuthenticatedClientAsync($"part-med1-{Guid.NewGuid():N}@campus.internal", "P@ssword123!", CampusRoles.Participant);
        var venue = await CreateVenueAsync(adminClient);

        var pngBytes = CreateValidPng(640, 480);
        var jpgBytes = CreateValidJpeg(1024, 768);
        var webpBytes = CreateValidWebp(800, 600);

        // Intentionally supply spoofed client ContentType & weird path prefix on filename to verify server sanitization & signature detection
        var uploadResp = await SendMultipartWithCsrfAsync(
            adminClient,
            HttpMethod.Post,
            $"/api/venues/{venue.Id}/media",
            ("files", "../../hall-front.png", "application/octet-stream", pngBytes),
            ("files", "stage-view.jpg", "image/jpeg", jpgBytes),
            ("files", "lobby.webp", "text/plain", webpBytes));

        uploadResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var uploaded = await uploadResp.Content.ReadFromJsonAsync<List<VenueMediaDto>>();
        uploaded.Should().NotBeNull();
        uploaded!.Should().HaveCount(3);

        uploaded[0].OriginalFileName.Should().Be("hall-front.png");
        uploaded[0].ContentType.Should().Be("image/png");
        uploaded[0].Width.Should().Be(640);
        uploaded[0].Height.Should().Be(480);
        uploaded[0].SortOrder.Should().Be(0);
        uploaded[0].IsCover.Should().BeTrue();
        uploaded[0].ContentUrl.Should().Be($"/api/venues/{venue.Id}/media/{uploaded[0].Id}/content");

        uploaded[1].ContentType.Should().Be("image/jpeg");
        uploaded[1].Width.Should().Be(1024);
        uploaded[1].Height.Should().Be(768);
        uploaded[1].SortOrder.Should().Be(1);
        uploaded[1].IsCover.Should().BeFalse();

        uploaded[2].ContentType.Should().Be("image/webp");
        uploaded[2].Width.Should().Be(800);
        uploaded[2].Height.Should().Be(600);
        uploaded[2].SortOrder.Should().Be(2);
        uploaded[2].IsCover.Should().BeFalse();

        // Ensure StorageKey or filesystem paths never appear in JSON response
        var rawJson = await uploadResp.Content.ReadAsStringAsync();
        rawJson.Should().NotContain("storageKey");
        rawJson.Should().NotContain("campusvenue_media_test");

        // Permitted participant can list published venue photographs and view binary content
        var listResp = await participantClient.GetAsync($"/api/venues/{venue.Id}/media");
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var listed = await listResp.Content.ReadFromJsonAsync<List<VenueMediaDto>>();
        listed.Should().HaveCount(3);

        var contentResp = await participantClient.GetAsync(uploaded[0].ContentUrl);
        contentResp.StatusCode.Should().Be(HttpStatusCode.OK);
        contentResp.Content.Headers.ContentType?.MediaType.Should().Be("image/png");
        contentResp.Headers.GetValues("X-Content-Type-Options").Should().Contain("nosniff");
        var downloadedBytes = await contentResp.Content.ReadAsByteArrayAsync();
        downloadedBytes.Should().Equal(pngBytes);

        // Venue detail endpoint includes ordered media
        var venueResp = await participantClient.GetAsync($"/api/venues/{venue.Id}");
        venueResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var venueDto = await venueResp.Content.ReadFromJsonAsync<VenueDto>();
        venueDto!.Media.Should().HaveCount(3);
        venueDto.Media!.Select(m => m.Id).Should().ContainInOrder(uploaded.Select(u => u.Id));
    }

    [Fact]
    public async Task UploadMedia_RejectsInvalidSpoofedAndTooSmallFiles()
    {
        var adminClient = await CreateAdminWithMfaClientAsync($"admin-med2-{Guid.NewGuid():N}@campus.internal", "P@ssword123!");
        var venue = await CreateVenueAsync(adminClient);

        // 1. Empty file -> 400 Bad Request
        var emptyResp = await SendMultipartWithCsrfAsync(
            adminClient,
            HttpMethod.Post,
            $"/api/venues/{venue.Id}/media",
            ("files", "empty.png", "image/png", []));
        emptyResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 2. Spoofed extension & content-type (SVG/text pretending to be JPEG) -> 415 Unsupported Media Type
        var svgBytes = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>");
        var spoofedResp = await SendMultipartWithCsrfAsync(
            adminClient,
            HttpMethod.Post,
            $"/api/venues/{venue.Id}/media",
            ("files", "evil.jpg", "image/jpeg", svgBytes));
        spoofedResp.StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);

        // 3. Explicit SVG content type -> 415 Unsupported Media Type
        var svgResp = await SendMultipartWithCsrfAsync(
            adminClient,
            HttpMethod.Post,
            $"/api/venues/{venue.Id}/media",
            ("files", "diagram.svg", "image/svg+xml", svgBytes));
        svgResp.StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);

        // 4. Corrupted PNG header -> 400 Bad Request
        byte[] badPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x01];
        var corruptResp = await SendMultipartWithCsrfAsync(
            adminClient,
            HttpMethod.Post,
            $"/api/venues/{venue.Id}/media",
            ("files", "corrupt.png", "image/png", badPng));
        corruptResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 5. Dimensions below configured minimum (4x4 < 16x16) -> 422 Unprocessable Entity
        var tinyPng = CreateValidPng(4, 4);
        var tinyResp = await SendMultipartWithCsrfAsync(
            adminClient,
            HttpMethod.Post,
            $"/api/venues/{venue.Id}/media",
            ("files", "tiny.png", "image/png", tinyPng));
        tinyResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Confirm zero media rows created
        var listResp = await adminClient.GetAsync($"/api/venues/{venue.Id}/media");
        var media = await listResp.Content.ReadFromJsonAsync<List<VenueMediaDto>>();
        media.Should().BeEmpty();
    }

    [Fact]
    public async Task UploadMedia_RejectsOversizedFile_WithNoOrphanedFiles()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cv_media_size_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            using var customFactory = _factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["VenueMediaStorage:Provider"] = "Local",
                        ["VenueMediaStorage:RootPath"] = tempDir,
                        ["VenueMediaStorage:MaxFileSizeBytes"] = "1024"
                    });
                });
            });

            var adminClient = await CreateAdminWithMfaClientForFactoryAsync(customFactory, $"admin-size-{Guid.NewGuid():N}@campus.internal");
            var venue = await CreateVenueAsync(adminClient);

            var oversizedPng = new byte[2048];
            CreateValidPng(100, 100).CopyTo(oversizedPng, 0);

            var resp = await SendMultipartWithCsrfAsync(
                adminClient,
                HttpMethod.Post,
                $"/api/venues/{venue.Id}/media",
                ("files", "large.png", "image/png", oversizedPng));

            resp.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
            Directory.GetFiles(tempDir, "*", SearchOption.AllDirectories).Should().BeEmpty();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task Authorization_EnforcesMfaAdmin_AssignedFacilityAdmin_AndPublishedVenueVisibility()
    {
        var adminClient = await CreateAdminWithMfaClientAsync($"admin-auth-{Guid.NewGuid():N}@campus.internal", "P@ssword123!");
        var venueA = await CreateVenueAsync(adminClient, "Assigned Venue");
        var venueB = await CreateVenueAsync(adminClient, "Unassigned Venue");
        var unpublishedVenue = await CreateVenueAsync(adminClient, "Draft Venue", isActive: false);

        var facilityEmail = $"fac-med-{Guid.NewGuid():N}@campus.internal";
        var facilityUser = await EnsureUserWithRoleAsync(facilityEmail, "P@ssword123!", CampusRoles.FacilityAdmin);
        var facilityClient = await CreateAuthenticatedClientAsync(facilityEmail, "P@ssword123!", CampusRoles.FacilityAdmin);
        var coordClient = await CreateAuthenticatedClientAsync($"coord-med-{Guid.NewGuid():N}@campus.internal", "P@ssword123!", CampusRoles.EventCoordinator);
        var uniAdminNoMfaClient = await CreateAuthenticatedClientAsync($"admin-nomfa-{Guid.NewGuid():N}@campus.internal", "P@ssword123!", CampusRoles.UniversityAdmin);

        // Assign facilityUser ONLY to venueA
        var assignResp = await SendWithCsrfAsync(adminClient, HttpMethod.Post, $"/api/venues/{venueA.Id}/managers", new AssignVenueManagerRequest(facilityUser.Id));
        assignResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Unauthenticated -> 401
        var anonClient = _factory.CreateClient();
        var anonGet = await anonClient.GetAsync($"/api/venues/{venueA.Id}/media");
        anonGet.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // EventCoordinator, UniversityAdmin without MFA, and unassigned FacilityAdmin cannot upload -> 403
        (await SendMultipartWithCsrfAsync(coordClient, HttpMethod.Post, $"/api/venues/{venueA.Id}/media", ("files", "a.png", "image/png", CreateValidPng())))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await SendMultipartWithCsrfAsync(uniAdminNoMfaClient, HttpMethod.Post, $"/api/venues/{venueA.Id}/media", ("files", "a.png", "image/png", CreateValidPng())))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await SendMultipartWithCsrfAsync(facilityClient, HttpMethod.Post, $"/api/venues/{venueB.Id}/media", ("files", "b.png", "image/png", CreateValidPng())))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Assigned FacilityAdmin CAN upload to venueA
        var facUpload = await SendMultipartWithCsrfAsync(facilityClient, HttpMethod.Post, $"/api/venues/{venueA.Id}/media",
            ("files", "assigned1.png", "image/png", CreateValidPng()),
            ("files", "assigned2.png", "image/png", CreateValidPng()));
        facUpload.StatusCode.Should().Be(HttpStatusCode.Created);
        var mediaA = await facUpload.Content.ReadFromJsonAsync<List<VenueMediaDto>>();
        mediaA.Should().HaveCount(2);

        // Admin uploads to venueB; unassigned FacilityAdmin cannot set cover, reorder, replace, or delete venueB media
        var adminUploadB = await SendMultipartWithCsrfAsync(adminClient, HttpMethod.Post, $"/api/venues/{venueB.Id}/media",
            ("files", "b1.png", "image/png", CreateValidPng()),
            ("files", "b2.png", "image/png", CreateValidPng()));
        adminUploadB.StatusCode.Should().Be(HttpStatusCode.Created);
        var mediaB = (await adminUploadB.Content.ReadFromJsonAsync<List<VenueMediaDto>>())!;

        (await SendWithCsrfAsync(facilityClient, HttpMethod.Put, $"/api/venues/{venueB.Id}/media/{mediaB[1].Id}/cover"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendWithCsrfAsync(facilityClient, HttpMethod.Put, $"/api/venues/{venueB.Id}/media/reorder", new ReorderVenueMediaRequest([mediaB[1].Id, mediaB[0].Id])))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendMultipartWithCsrfAsync(facilityClient, HttpMethod.Put, $"/api/venues/{venueB.Id}/media/{mediaB[0].Id}", ("file", "rep.png", "image/png", CreateValidPng())))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendWithCsrfAsync(facilityClient, HttpMethod.Delete, $"/api/venues/{venueB.Id}/media/{mediaB[0].Id}"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Unpublished (inactive) venue media: admin can upload and view, coordinator cannot view
        var draftUpload = await SendMultipartWithCsrfAsync(adminClient, HttpMethod.Post, $"/api/venues/{unpublishedVenue.Id}/media", ("files", "draft.png", "image/png", CreateValidPng()));
        draftUpload.StatusCode.Should().Be(HttpStatusCode.Created);
        var draftMedia = (await draftUpload.Content.ReadFromJsonAsync<List<VenueMediaDto>>())!;

        (await coordClient.GetAsync($"/api/venues/{unpublishedVenue.Id}/media")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await coordClient.GetAsync(draftMedia[0].ContentUrl)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await adminClient.GetAsync($"/api/venues/{unpublishedVenue.Id}/media")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task CoverSelection_Reordering_Replacement_AndDeletion_EnforceDbInvariantsAndCleanupStorage()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cv_media_crud_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            using var customFactory = _factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["VenueMediaStorage:Provider"] = "Local",
                        ["VenueMediaStorage:RootPath"] = tempDir
                    });
                });
            });

            var adminClient = await CreateAdminWithMfaClientForFactoryAsync(customFactory, $"admin-crud-{Guid.NewGuid():N}@campus.internal");
            var venue = await CreateVenueAsync(adminClient);

            var png1 = CreateValidPng(100, 100);
            var png2 = CreateValidPng(200, 100);
            var png3 = CreateValidPng(300, 100);

            var uploadResp = await SendMultipartWithCsrfAsync(
                adminClient,
                HttpMethod.Post,
                $"/api/venues/{venue.Id}/media",
                ("files", "first.png", "image/png", png1),
                ("files", "second.png", "image/png", png2),
                ("files", "third.png", "image/png", png3));
            uploadResp.StatusCode.Should().Be(HttpStatusCode.Created);
            var initial = (await uploadResp.Content.ReadFromJsonAsync<List<VenueMediaDto>>())!;

            Directory.GetFiles(tempDir, "*", SearchOption.AllDirectories).Should().HaveCount(3);

            // 1. Set Cover to 2nd image
            var coverResp = await SendWithCsrfAsync(adminClient, HttpMethod.Put, $"/api/venues/{venue.Id}/media/{initial[1].Id}/cover");
            coverResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var afterCover = (await coverResp.Content.ReadFromJsonAsync<List<VenueMediaDto>>())!;
            afterCover.Count(m => m.IsCover).Should().Be(1);
            afterCover.Single(m => m.IsCover).Id.Should().Be(initial[1].Id);

            // Verify partial unique index ux_venue_media_venue_cover rejects duplicate cover in PostgreSQL
            using (var scope = customFactory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<CampusVenueDbContext>();
                var thirdRow = await db.VenueMedia.FirstAsync(m => m.Id == initial[2].Id);
                thirdRow.IsCover = true;
                Func<Task> act = async () => await db.SaveChangesAsync();
                await act.Should().ThrowAsync<DbUpdateException>();
            }

            // 2. Reorder: [third, first, second]
            var reorderResp = await SendWithCsrfAsync(
                adminClient,
                HttpMethod.Put,
                $"/api/venues/{venue.Id}/media/reorder",
                new ReorderVenueMediaRequest([initial[2].Id, initial[0].Id, initial[1].Id]));
            reorderResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var reordered = (await reorderResp.Content.ReadFromJsonAsync<List<VenueMediaDto>>())!;
            reordered.Select(m => m.Id).Should().ContainInOrder(initial[2].Id, initial[0].Id, initial[1].Id);
            reordered.Select(m => m.SortOrder).Should().ContainInOrder(0, 1, 2);

            // Invalid reorder (duplicate / missing) -> 400
            var badReorder = await SendWithCsrfAsync(
                adminClient,
                HttpMethod.Put,
                $"/api/venues/{venue.Id}/media/reorder",
                new ReorderVenueMediaRequest([initial[2].Id, initial[0].Id]));
            badReorder.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            // 3. Replace current cover (initial[1]) with a JPEG -> preserves Id, SortOrder=2, IsCover=true; deletes old file
            var replacementJpg = CreateValidJpeg(1280, 720);
            var replaceResp = await SendMultipartWithCsrfAsync(
                adminClient,
                HttpMethod.Put,
                $"/api/venues/{venue.Id}/media/{initial[1].Id}",
                ("file", "replaced-cover.jpg", "image/jpeg", replacementJpg));
            replaceResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var replaced = (await replaceResp.Content.ReadFromJsonAsync<VenueMediaDto>())!;
            replaced.Id.Should().Be(initial[1].Id);
            replaced.SortOrder.Should().Be(2);
            replaced.IsCover.Should().BeTrue();
            replaced.ContentType.Should().Be("image/jpeg");
            replaced.Width.Should().Be(1280);
            replaced.Height.Should().Be(720);

            Directory.GetFiles(tempDir, "*", SearchOption.AllDirectories).Should().HaveCount(3);
            var fetchedReplacedBytes = await adminClient.GetByteArrayAsync(replaced.ContentUrl);
            fetchedReplacedBytes.Should().Equal(replacementJpg);

            // 4. Delete current cover (initial[1]) -> deletes file from disk, compacts sort orders [0, 1], promotes first remaining to cover
            var deleteResp = await SendWithCsrfAsync(adminClient, HttpMethod.Delete, $"/api/venues/{venue.Id}/media/{initial[1].Id}");
            deleteResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

            Directory.GetFiles(tempDir, "*", SearchOption.AllDirectories).Should().HaveCount(2);

            var afterDelete = (await adminClient.GetFromJsonAsync<List<VenueMediaDto>>($"/api/venues/{venue.Id}/media"))!;
            afterDelete.Should().HaveCount(2);
            afterDelete.Select(m => m.Id).Should().ContainInOrder(initial[2].Id, initial[0].Id);
            afterDelete.Select(m => m.SortOrder).Should().ContainInOrder(0, 1);
            afterDelete.Count(m => m.IsCover).Should().Be(1);
            afterDelete[0].IsCover.Should().BeTrue();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task StorageFailureDuringMultiUpload_CleansUpPartialFiles_LeavingZeroOrphans()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cv_media_fail_storage_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            using var customFactory = _factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["VenueMediaStorage:Provider"] = "Local",
                        ["VenueMediaStorage:RootPath"] = tempDir
                    });
                });
                builder.ConfigureTestServices(services =>
                {
                    var storageDescriptor = services.Single(d => d.ServiceType == typeof(IMediaStorage));
                    services.Remove(storageDescriptor);

                    services.AddSingleton<IMediaStorage>(sp =>
                    {
                        var inner = new LocalFileMediaStorage(
                            sp.GetRequiredService<IOptions<MediaStorageOptions>>(),
                            sp.GetRequiredService<IHostEnvironment>(),
                            NullLogger<LocalFileMediaStorage>.Instance);
                        return new FailOnNthSaveMediaStorage(inner, failOnSaveCallNumber: 2);
                    });
                });
            });

            var adminClient = await CreateAdminWithMfaClientForFactoryAsync(customFactory, $"admin-stfail-{Guid.NewGuid():N}@campus.internal");
            var venue = await CreateVenueAsync(adminClient);

            var resp = await SendMultipartWithCsrfAsync(
                adminClient,
                HttpMethod.Post,
                $"/api/venues/{venue.Id}/media",
                ("files", "one.png", "image/png", CreateValidPng()),
                ("files", "two.png", "image/png", CreateValidPng()));

            resp.StatusCode.Should().Be(HttpStatusCode.InternalServerError);

            // First file written before second failed MUST have been cleaned up
            Directory.GetFiles(tempDir, "*", SearchOption.AllDirectories).Should().BeEmpty();

            var list = await adminClient.GetFromJsonAsync<List<VenueMediaDto>>($"/api/venues/{venue.Id}/media");
            list.Should().BeEmpty();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task DatabaseFailureDuringUpload_RollsBackStorageFiles_LeavingZeroOrphans()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cv_media_fail_db_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var interceptor = new ThrowOnVenueMediaInsertInterceptor();

            using var customFactory = _factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["VenueMediaStorage:Provider"] = "Local",
                        ["VenueMediaStorage:RootPath"] = tempDir
                    });
                });
                builder.ConfigureTestServices(services =>
                {
                    var descriptors = services.Where(d =>
                        d.ServiceType == typeof(DbContextOptions<CampusVenueDbContext>) ||
                        d.ServiceType == typeof(CampusVenueDbContext)).ToList();
                    foreach (var d in descriptors)
                    {
                        services.Remove(d);
                    }

                    services.AddDbContext<CampusVenueDbContext>(options =>
                    {
                        options.UseNpgsql(TestDatabaseHelper.ConnectionString)
                            .AddInterceptors(interceptor);
                    });
                });
            });

            var adminClient = await CreateAdminWithMfaClientForFactoryAsync(customFactory, $"admin-dbfail-{Guid.NewGuid():N}@campus.internal");
            var venue = await CreateVenueAsync(adminClient);

            interceptor.ShouldThrowOnVenueMediaInsert = true;

            var resp = await SendMultipartWithCsrfAsync(
                adminClient,
                HttpMethod.Post,
                $"/api/venues/{venue.Id}/media",
                ("files", "db-fail.png", "image/png", CreateValidPng()));

            resp.StatusCode.Should().Be(HttpStatusCode.InternalServerError);

            // Files written to storage before DB failure MUST be removed
            Directory.GetFiles(tempDir, "*", SearchOption.AllDirectories).Should().BeEmpty();

            interceptor.ShouldThrowOnVenueMediaInsert = false;
            var list = await adminClient.GetFromJsonAsync<List<VenueMediaDto>>($"/api/venues/{venue.Id}/media");
            list.Should().BeEmpty();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task LocalFileMediaStorage_BlocksPathTraversalKeys()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cv_media_traversal_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            using var scope = _factory.Services.CreateScope();
            var env = scope.ServiceProvider.GetRequiredService<IHostEnvironment>();
            IMediaStorage storage = new LocalFileMediaStorage(
                Options.Create(new MediaStorageOptions { RootPath = tempDir }),
                env,
                NullLogger<LocalFileMediaStorage>.Instance);

            string[] badKeys =
            [
                "../outside.png",
                "venues/../../secret.txt",
                "venues\\sub\\img.png",
                "/etc/passwd",
                "C:/Windows/System32/cmd.exe"
            ];

            foreach (var badKey in badKeys)
            {
                Func<Task> readAct = () => storage.OpenReadAsync(badKey);
                Func<Task> saveAct = () => storage.SaveAsync(badKey, new MemoryStream([1, 2, 3]), "image/png", 3);
                Func<Task> deleteAct = () => storage.DeleteAsync(badKey);

                await readAct.Should().ThrowAsync<ArgumentException>();
                await saveAct.Should().ThrowAsync<ArgumentException>();
                await deleteAct.Should().ThrowAsync<ArgumentException>();
            }
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task MetadataEditingAndDraftVisibility_EnforcePersistenceAndAuthorization()
    {
        var adminClient = await CreateAdminWithMfaClientAsync($"admin-meta-{Guid.NewGuid():N}@campus.internal", "P@ssword123!");
        var coordClient = await CreateAuthenticatedClientAsync($"coord-meta-{Guid.NewGuid():N}@campus.internal", "P@ssword123!", CampusRoles.EventCoordinator);
        var unassignedFacilityClient = await CreateAuthenticatedClientAsync($"fac-meta-{Guid.NewGuid():N}@campus.internal", "P@ssword123!", CampusRoles.FacilityAdmin);
        var venue = await CreateVenueAsync(adminClient, "Metadata Venue");

        var uploadResp = await SendMultipartWithCsrfAsync(
            adminClient,
            HttpMethod.Post,
            $"/api/venues/{venue.Id}/media",
            ("files", "first-stage.png", "image/png", CreateValidPng(320, 240)),
            ("files", "second-seating.png", "image/png", CreateValidPng(320, 240)));
        uploadResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var items = (await uploadResp.Content.ReadFromJsonAsync<List<VenueMediaDto>>())!;
        items[0].Category.Should().Be(VenueMediaCategories.Interior);
        items[0].PublicationStatus.Should().Be(VenueMediaPublicationStatuses.Published);
        items[0].IsCover.Should().BeTrue();

        // Update second photo to Draft with caption, alt text, and Seating category
        var updateDraftResp = await SendWithCsrfAsync(
            adminClient,
            HttpMethod.Put,
            $"/api/venues/{venue.Id}/media/{items[1].Id}/metadata",
            new UpdateVenueMediaMetadataRequest(
                "Main tiered balcony seating",
                "Wide shot of tiered auditorium seating",
                "Seating",
                "Draft"));
        updateDraftResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updatedDraft = (await updateDraftResp.Content.ReadFromJsonAsync<VenueMediaDto>())!;
        updatedDraft.Caption.Should().Be("Main tiered balcony seating");
        updatedDraft.AltText.Should().Be("Wide shot of tiered auditorium seating");
        updatedDraft.Category.Should().Be("Seating");
        updatedDraft.PublicationStatus.Should().Be("Draft");

        // Invalid category or status -> 400 Bad Request
        (await SendWithCsrfAsync(
            adminClient,
            HttpMethod.Put,
            $"/api/venues/{venue.Id}/media/{items[1].Id}/metadata",
            new UpdateVenueMediaMetadataRequest(null, null, "InvalidCat", "Published")))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Cannot set Draft photo as cover -> 400 Bad Request
        (await SendWithCsrfAsync(
            adminClient,
            HttpMethod.Put,
            $"/api/venues/{venue.Id}/media/{items[1].Id}/cover"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Non-managers (Coordinator, unassigned FacilityAdmin) cannot see Draft photo in listings, VenueDto, or /content
        var coordMediaList = (await coordClient.GetFromJsonAsync<List<VenueMediaDto>>($"/api/venues/{venue.Id}/media"))!;
        coordMediaList.Should().ContainSingle(m => m.Id == items[0].Id);
        (await coordClient.GetAsync(items[1].ContentUrl)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var coordVenue = (await coordClient.GetFromJsonAsync<VenueDto>($"/api/venues/{venue.Id}"))!;
        coordVenue.Media.Should().ContainSingle(m => m.Id == items[0].Id);

        (await unassignedFacilityClient.GetAsync(items[1].ContentUrl)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Unassigned FacilityAdmin explicitly rejected with 403 when CSRF & valid payload provided
        (await SendWithCsrfAsync(
            unassignedFacilityClient,
            HttpMethod.Put,
            $"/api/venues/{venue.Id}/media/{items[0].Id}/metadata",
            new UpdateVenueMediaMetadataRequest("Hack", null, "General", "Published")))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Admin CAN see both Published & Draft photos
        var adminMediaList = (await adminClient.GetFromJsonAsync<List<VenueMediaDto>>($"/api/venues/{venue.Id}/media"))!;
        adminMediaList.Should().HaveCount(2);
        (await adminClient.GetAsync(items[1].ContentUrl)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Publish second photo, make it cover, then unpublish it -> cover automatically clears/promotes items[0]
        (await SendWithCsrfAsync(
            adminClient,
            HttpMethod.Put,
            $"/api/venues/{venue.Id}/media/{items[1].Id}/metadata",
            new UpdateVenueMediaMetadataRequest("Ready seating", "Balcony seating", "Seating", "Published")))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        (await SendWithCsrfAsync(adminClient, HttpMethod.Put, $"/api/venues/{venue.Id}/media/{items[1].Id}/cover"))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var unpublishCoverResp = await SendWithCsrfAsync(
            adminClient,
            HttpMethod.Put,
            $"/api/venues/{venue.Id}/media/{items[1].Id}/metadata",
            new UpdateVenueMediaMetadataRequest("Back to draft", "Balcony seating", "Seating", "Draft"));
        unpublishCoverResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await unpublishCoverResp.Content.ReadFromJsonAsync<VenueMediaDto>())!.IsCover.Should().BeFalse();

        var afterDemote = (await adminClient.GetFromJsonAsync<List<VenueMediaDto>>($"/api/venues/{venue.Id}/media"))!;
        afterDemote.Single(m => m.Id == items[0].Id).IsCover.Should().BeTrue();
    }

    [Fact]
    public async Task FailedStorageDeletion_IsTrackedInOutbox_AndRetriedIdempotently()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cv_media_retry_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var toggleStorage = new ToggleDeleteFailureMediaStorage(
                new LocalFileMediaStorage(
                    Options.Create(new MediaStorageOptions { RootPath = tempDir }),
                    new SimpleHostEnv(tempDir),
                    NullLogger<LocalFileMediaStorage>.Instance));

            using var customFactory = _factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["VenueMediaStorage:Provider"] = "Local",
                        ["VenueMediaStorage:RootPath"] = tempDir
                    });
                });
                builder.ConfigureTestServices(services =>
                {
                    var storageDescriptor = services.Single(d => d.ServiceType == typeof(IMediaStorage));
                    services.Remove(storageDescriptor);
                    services.AddSingleton<IMediaStorage>(toggleStorage);
                });
            });

            var adminClient = await CreateAdminWithMfaClientForFactoryAsync(customFactory, $"admin-retry-{Guid.NewGuid():N}@campus.internal");
            var venue = await CreateVenueAsync(adminClient, "Retry Venue");

            var uploadResp = await SendMultipartWithCsrfAsync(
                adminClient,
                HttpMethod.Post,
                $"/api/venues/{venue.Id}/media",
                ("files", "retry-target.png", "image/png", CreateValidPng()));
            uploadResp.StatusCode.Should().Be(HttpStatusCode.Created);
            var uploaded = (await uploadResp.Content.ReadFromJsonAsync<List<VenueMediaDto>>())!;
            Directory.GetFiles(tempDir, "*", SearchOption.AllDirectories).Should().HaveCount(1);

            // Simulate storage deletion outage
            toggleStorage.FailDeletes = true;

            var deleteResp = await SendWithCsrfAsync(adminClient, HttpMethod.Delete, $"/api/venues/{venue.Id}/media/{uploaded[0].Id}");
            deleteResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

            // Metadata is deleted, physical file still on disk, and durable outbox row exists
            Directory.GetFiles(tempDir, "*", SearchOption.AllDirectories).Should().HaveCount(1);
            var pendingList = (await adminClient.GetFromJsonAsync<List<PendingMediaDeletionDto>>("/api/media/pending-deletions"))!;
            pendingList.Should().Contain(p => p.Reason == "Deleted" && p.AttemptCount >= 1 && !string.IsNullOrEmpty(p.LastError));

            // Recover storage and trigger admin retry
            toggleStorage.FailDeletes = false;
            var retryResp = await SendWithCsrfAsync(adminClient, HttpMethod.Post, "/api/media/pending-deletions/retry");
            retryResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var retryResult = (await retryResp.Content.ReadFromJsonAsync<RetryPendingDeletionsResponse>())!;
            retryResult.SucceededCount.Should().BeGreaterThanOrEqualTo(1);
            retryResult.FailedCount.Should().Be(0);

            Directory.GetFiles(tempDir, "*", SearchOption.AllDirectories).Should().BeEmpty();
            var pendingAfter = (await adminClient.GetFromJsonAsync<List<PendingMediaDeletionDto>>("/api/media/pending-deletions"))!;
            pendingAfter.Should().BeEmpty();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ConcurrentOutboxWorkers_ClaimDisjointEntriesWithoutDuplicateDeletesOrConcurrencyErrors()
    {
        var keyPrefix = $"venues/00112233445566778899aabbccddeeff/concurrent-{Guid.NewGuid():N}";
        string[] expectedKeys = [$"{keyPrefix}-1.png", $"{keyPrefix}-2.png", $"{keyPrefix}-3.png"];
        var deletedKeys = new ConcurrentQueue<string>();
        var firstWorkerEnteredDelete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstWorkerDelete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var callNumber = 0;

        var coordinatedStorage = new DelegateDeleteMediaStorage(async (key, ct) =>
        {
            if (key.StartsWith(keyPrefix, StringComparison.Ordinal))
            {
                if (Interlocked.Increment(ref callNumber) == 1)
                {
                    firstWorkerEnteredDelete.TrySetResult();
                    await releaseFirstWorkerDelete.Task.WaitAsync(ct);
                }

                deletedKeys.Enqueue(key);
            }
        });

        using var customFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                var storageDescriptor = services.Single(d => d.ServiceType == typeof(IMediaStorage));
                services.Remove(storageDescriptor);
                services.AddSingleton<IMediaStorage>(coordinatedStorage);
            });
        });

        var baseTime = DateTime.UtcNow.AddMinutes(-5);
        await using (var seedScope = customFactory.Services.CreateAsyncScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<CampusVenueDbContext>();
            for (var i = 0; i < expectedKeys.Length; i++)
            {
                var entry = MediaDeletionService.CreateOutboxEntry(expectedKeys[i], "Deleted");
                entry.NextRetryAtUtc = baseTime.AddSeconds(i);
                db.PendingMediaDeletions.Add(entry);
            }

            await db.SaveChangesAsync();
        }

        using var scope1 = customFactory.Services.CreateScope();
        using var scope2 = customFactory.Services.CreateScope();
        var worker1 = scope1.ServiceProvider.GetRequiredService<MediaDeletionService>();
        var worker2 = scope2.ServiceProvider.GetRequiredService<MediaDeletionService>();

        var worker1Task = worker1.RetryPendingDeletionsAsync(forceAll: false, batchSize: 10);
        await firstWorkerEnteredDelete.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // While worker 1 holds the FOR UPDATE lock on entry #1, worker 2 skips it and drains entries #2 and #3
        var worker2Result = await worker2.RetryPendingDeletionsAsync(forceAll: false, batchSize: 10);
        releaseFirstWorkerDelete.TrySetResult();
        var worker1Result = await worker1Task;

        worker1Result.FailedCount.Should().Be(0);
        worker2Result.FailedCount.Should().Be(0);
        (worker1Result.SucceededCount + worker2Result.SucceededCount).Should().BeGreaterThanOrEqualTo(expectedKeys.Length);

        var ourDeletions = deletedKeys.Where(k => expectedKeys.Contains(k)).ToList();
        ourDeletions.Should().HaveCount(expectedKeys.Length);
        ourDeletions.Should().BeEquivalentTo(expectedKeys);

        await using (var verifyScope = customFactory.Services.CreateAsyncScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<CampusVenueDbContext>();
            var remaining = await db.PendingMediaDeletions
                .Where(p => expectedKeys.Contains(p.StorageKey))
                .ToListAsync();
            remaining.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task ConcurrentDeleteRequests_AndLocalRangeRequest_MaintainConsistencyAndPartialContentSupport()
    {
        var adminClient1 = await CreateAdminWithMfaClientAsync($"admin-concdel1-{Guid.NewGuid():N}@campus.internal", "P@ssword123!");
        var adminClient2 = await CreateAdminWithMfaClientAsync($"admin-concdel2-{Guid.NewGuid():N}@campus.internal", "P@ssword123!");
        var venue = await CreateVenueAsync(adminClient1, "Concurrency Range Venue");
        var pngBytes = CreateValidPng(320, 240);

        var uploadResp = await SendMultipartWithCsrfAsync(
            adminClient1,
            HttpMethod.Post,
            $"/api/venues/{venue.Id}/media",
            ("files", "range-target.png", "image/png", pngBytes));
        uploadResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var uploaded = (await uploadResp.Content.ReadFromJsonAsync<List<VenueMediaDto>>())!;
        var media = uploaded[0];

        // Local filesystem media supports HTTP Range requests (206 Partial Content)
        var rangeReq = new HttpRequestMessage(HttpMethod.Get, media.ContentUrl);
        rangeReq.Headers.Range = new RangeHeaderValue(0, 9);
        var rangeResp = await adminClient1.SendAsync(rangeReq);
        rangeResp.StatusCode.Should().Be(HttpStatusCode.PartialContent);
        rangeResp.Content.Headers.ContentRange.Should().NotBeNull();
        rangeResp.Content.Headers.ContentRange!.From.Should().Be(0);
        rangeResp.Content.Headers.ContentRange.To.Should().Be(9);
        rangeResp.Content.Headers.ContentRange.Length.Should().Be(pngBytes.Length);
        (await rangeResp.Content.ReadAsByteArrayAsync()).Should().Equal(pngBytes[..10]);

        // Concurrent DELETE requests for the same media item -> one 204 NoContent, one 404 NotFound, zero 500s
        var deleteTask1 = SendWithCsrfAsync(adminClient1, HttpMethod.Delete, $"/api/venues/{venue.Id}/media/{media.Id}");
        var deleteTask2 = SendWithCsrfAsync(adminClient2, HttpMethod.Delete, $"/api/venues/{venue.Id}/media/{media.Id}");
        var responses = await Task.WhenAll(deleteTask1, deleteTask2);

        responses.Select(r => r.StatusCode).Should().BeEquivalentTo([HttpStatusCode.NoContent, HttpStatusCode.NotFound]);

        var remaining = await adminClient1.GetFromJsonAsync<List<VenueMediaDto>>($"/api/venues/{venue.Id}/media");
        remaining.Should().BeEmpty();
    }

    private async Task<HttpClient> CreateAdminWithMfaClientForFactoryAsync(
        WebApplicationFactory<Program> factory,
        string email)
    {
        const string password = "P@ssword123!";
        ApplicationUser user;
        using (var scope = factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var existing = await userManager.FindByEmailAsync(email);
            if (existing == null)
            {
                user = new ApplicationUser
                {
                    Id = Guid.NewGuid(),
                    UserName = email,
                    Email = email,
                    EmailConfirmed = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                (await userManager.CreateAsync(user, password)).Succeeded.Should().BeTrue();
                (await userManager.AddToRoleAsync(user, CampusRoles.UniversityAdmin)).Succeeded.Should().BeTrue();
            }
            else
            {
                user = existing;
            }
        }

        var setupClient = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        (await SendWithCsrfAsync(setupClient, HttpMethod.Post, "/api/auth/login", new LoginRequest(email, password)))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        (await setupClient.GetAsync("/api/auth/2fa/setup")).StatusCode.Should().Be(HttpStatusCode.OK);

        string totp1;
        using (var scope = factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var loaded = await userManager.FindByIdAsync(user.Id.ToString());
            var key = await userManager.GetAuthenticatorKeyAsync(loaded!);
            totp1 = ComputeTotp(key!);
        }

        (await SendWithCsrfAsync(setupClient, HttpMethod.Post, "/api/auth/2fa/enable", new EnableTwoFactorRequest(password, totp1)))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var mfaClient = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        (await SendWithCsrfAsync(mfaClient, HttpMethod.Post, "/api/auth/login", new LoginRequest(email, password)))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        string totp2;
        using (var scope = factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var loaded = await userManager.FindByIdAsync(user.Id.ToString());
            var key = await userManager.GetAuthenticatorKeyAsync(loaded!);
            totp2 = ComputeTotp(key!);
        }

        (await SendWithCsrfAsync(mfaClient, HttpMethod.Post, "/api/auth/2fa/challenge", new TwoFactorChallengeRequest(totp2)))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        return mfaClient;
    }

    private sealed class FailOnNthSaveMediaStorage : IMediaStorage
    {
        private readonly IMediaStorage _inner;
        private readonly int _failOnSaveCallNumber;
        private int _callCount;

        public FailOnNthSaveMediaStorage(IMediaStorage inner, int failOnSaveCallNumber)
        {
            _inner = inner;
            _failOnSaveCallNumber = failOnSaveCallNumber;
        }

        public async Task SaveAsync(string storageKey, Stream content, string contentType, long? contentLength = null, CancellationToken cancellationToken = default)
        {
            var current = Interlocked.Increment(ref _callCount);
            if (current == _failOnSaveCallNumber)
            {
                throw new IOException("Simulated storage write failure.");
            }

            await _inner.SaveAsync(storageKey, content, contentType, contentLength, cancellationToken);
        }

        public Task<MediaFileStreamResult?> OpenReadAsync(string storageKey, CancellationToken cancellationToken = default) =>
            _inner.OpenReadAsync(storageKey, cancellationToken);

        public Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default) =>
            _inner.DeleteAsync(storageKey, cancellationToken);
    }

    private sealed class ThrowOnVenueMediaInsertInterceptor : SaveChangesInterceptor
    {
        public bool ShouldThrowOnVenueMediaInsert { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (ShouldThrowOnVenueMediaInsert &&
                eventData.Context is CampusVenueDbContext ctx &&
                ctx.ChangeTracker.Entries<VenueMedia>().Any(e => e.State == EntityState.Added))
            {
                throw new InvalidOperationException("Simulated PostgreSQL persistence failure.");
            }

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class ToggleDeleteFailureMediaStorage : IMediaStorage
    {
        private readonly IMediaStorage _inner;
        public bool FailDeletes { get; set; }

        public ToggleDeleteFailureMediaStorage(IMediaStorage inner)
        {
            _inner = inner;
        }

        public Task SaveAsync(string storageKey, Stream content, string contentType, long? contentLength = null, CancellationToken cancellationToken = default) =>
            _inner.SaveAsync(storageKey, content, contentType, contentLength, cancellationToken);

        public Task<MediaFileStreamResult?> OpenReadAsync(string storageKey, CancellationToken cancellationToken = default) =>
            _inner.OpenReadAsync(storageKey, cancellationToken);

        public Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default)
        {
            if (FailDeletes)
            {
                throw new IOException("Simulated transient deletion failure.");
            }
            return _inner.DeleteAsync(storageKey, cancellationToken);
        }
    }

    private sealed class DelegateDeleteMediaStorage : IMediaStorage
    {
        private readonly Func<string, CancellationToken, Task> _onDelete;

        public DelegateDeleteMediaStorage(Func<string, CancellationToken, Task> onDelete)
        {
            _onDelete = onDelete;
        }

        public Task SaveAsync(string storageKey, Stream content, string contentType, long? contentLength = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<MediaFileStreamResult?> OpenReadAsync(string storageKey, CancellationToken cancellationToken = default) =>
            Task.FromResult<MediaFileStreamResult?>(null);

        public Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default) =>
            _onDelete(storageKey, cancellationToken);
    }

    private sealed class SimpleHostEnv : IHostEnvironment
    {
        public SimpleHostEnv(string contentRootPath)
        {
            ContentRootPath = contentRootPath;
            ContentRootFileProvider = new Microsoft.Extensions.FileProviders.NullFileProvider();
        }

        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "CampusVenue.Tests";
        public string ContentRootPath { get; set; }
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; }
    }
}
