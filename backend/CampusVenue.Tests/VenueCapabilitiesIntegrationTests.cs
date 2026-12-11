using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Modules.Facilities.Domain;
using CampusVenue.Api.Modules.Facilities.Features.Availability;
using CampusVenue.Api.Modules.Facilities.Features.Calendar;
using CampusVenue.Api.Modules.Facilities.Features.Capabilities;
using CampusVenue.Api.Modules.Facilities.Features.Venues;
using CampusVenue.Api.Modules.Identity.Domain;
using CampusVenue.Api.Modules.Identity.Features.Auth;
using CampusVenue.Api.Modules.Identity.Features.TwoFactor;
using CampusVenue.Api.Modules.Reservations.Features.BookingRequests;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace CampusVenue.Tests;

[Collection("SequentialFacilitiesReservations")]
public class VenueCapabilitiesIntegrationTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;

    public VenueCapabilitiesIntegrationTests(TestWebApplicationFactory factory)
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

    private async Task<VenueDto> CreateVenueAsync(HttpClient adminClient, string namePrefix = "Cap Venue")
    {
        var code = $"VCAP-{Guid.NewGuid():N}"[..12].ToUpperInvariant();
        var resp = await SendWithCsrfAsync(adminClient, HttpMethod.Post, "/api/venues", new CreateVenueRequest(
            $"{namePrefix} {code}",
            code,
            "Departmental",
            "Engineering",
            120,
            "08:00",
            "20:00",
            0,
            30,
            30,
            8,
            false
        ));
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var venue = await resp.Content.ReadFromJsonAsync<VenueDto>();
        venue.Should().NotBeNull();
        return venue!;
    }

    private async Task<EquipmentTypeDto> CreateEquipmentTypeAsync(HttpClient adminClient, string name, string code, string? description = null)
    {
        var resp = await SendWithCsrfAsync(adminClient, HttpMethod.Post, "/api/equipment-types", new CreateEquipmentTypeRequest(name, code, description));
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var dto = await resp.Content.ReadFromJsonAsync<EquipmentTypeDto>();
        dto.Should().NotBeNull();
        return dto!;
    }

    private async Task<AccessibilityFeatureDto> CreateAccessibilityFeatureAsync(HttpClient adminClient, string name, string code, string? description = null)
    {
        var resp = await SendWithCsrfAsync(adminClient, HttpMethod.Post, "/api/accessibility-features", new CreateAccessibilityFeatureRequest(name, code, description));
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var dto = await resp.Content.ReadFromJsonAsync<AccessibilityFeatureDto>();
        dto.Should().NotBeNull();
        return dto!;
    }

    [Fact]
    public async Task CatalogCreationAndRetrieval_NormalizesCodes_AndPermitsAuthenticatedReads()
    {
        var adminClient = await CreateAdminWithMfaClientAsync($"admin-cat-{Guid.NewGuid():N}@campus.internal", "P@ssword123!");
        var coordClient = await CreateAuthenticatedClientAsync($"coord-cat-{Guid.NewGuid():N}@campus.internal", "P@ssword123!", CampusRoles.EventCoordinator);

        var eqCodeRaw = $"  proj-{Guid.NewGuid():N}"[..12].ToLowerInvariant();
        var accCodeRaw = $"  acc-{Guid.NewGuid():N}"[..12].ToLowerInvariant();

        var createdEq = await CreateEquipmentTypeAsync(adminClient, "4K Laser Projector", eqCodeRaw, "Ceiling-mounted 4K laser projection");
        var createdAcc = await CreateAccessibilityFeatureAsync(adminClient, "Wheelchair Step-Free Access", accCodeRaw, "Step-free ramp and wide doorway");

        createdEq.Code.Should().Be(eqCodeRaw.Trim().ToUpperInvariant());
        createdEq.IsActive.Should().BeTrue();
        createdEq.CreatedAtUtc.Kind.Should().Be(DateTimeKind.Utc);

        createdAcc.Code.Should().Be(accCodeRaw.Trim().ToUpperInvariant());
        createdAcc.IsActive.Should().BeTrue();

        var listEqResp = await coordClient.GetAsync("/api/equipment-types");
        listEqResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var eqList = await listEqResp.Content.ReadFromJsonAsync<List<EquipmentTypeDto>>();
        eqList.Should().Contain(x => x.Id == createdEq.Id && x.Code == createdEq.Code);

        var getAccResp = await coordClient.GetAsync($"/api/accessibility-features/{createdAcc.Id}");
        getAccResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var fetchedAcc = await getAccResp.Content.ReadFromJsonAsync<AccessibilityFeatureDto>();
        fetchedAcc!.Name.Should().Be("Wheelchair Step-Free Access");
    }

    [Fact]
    public async Task CatalogCreation_DuplicateNormalizedCodes_Returns409Conflict()
    {
        var adminClient = await CreateAdminWithMfaClientAsync($"admin-dup-{Guid.NewGuid():N}@campus.internal", "P@ssword123!");

        var eqCode = $"MIC-{Guid.NewGuid():N}"[..10].ToUpperInvariant();
        await CreateEquipmentTypeAsync(adminClient, "Wireless Microphone", eqCode);

        var dupEqResp = await SendWithCsrfAsync(adminClient, HttpMethod.Post, "/api/equipment-types",
            new CreateEquipmentTypeRequest("Duplicate Mic", $"  {eqCode.ToLowerInvariant()}  "));
        dupEqResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var accCode = $"LOOP-{Guid.NewGuid():N}"[..10].ToUpperInvariant();
        await CreateAccessibilityFeatureAsync(adminClient, "Hearing Loop", accCode);

        var dupAccResp = await SendWithCsrfAsync(adminClient, HttpMethod.Post, "/api/accessibility-features",
            new CreateAccessibilityFeatureRequest("Duplicate Loop", $" {accCode.ToLowerInvariant()} "));
        dupAccResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task CatalogDeactivationAndSafeDeletion_BlocksDeletingInUseItem_AllowsDeletingUnusedItem()
    {
        var adminClient = await CreateAdminWithMfaClientAsync($"admin-del-{Guid.NewGuid():N}@campus.internal", "P@ssword123!");
        var venue = await CreateVenueAsync(adminClient, "SafeDelete Hall");

        var usedEq = await CreateEquipmentTypeAsync(adminClient, "Podium Mic", $"POD-{Guid.NewGuid():N}"[..10]);
        var unusedEq = await CreateEquipmentTypeAsync(adminClient, "Unused Mixer", $"MIX-{Guid.NewGuid():N}"[..10]);

        var usedAcc = await CreateAccessibilityFeatureAsync(adminClient, "Elevator Access", $"ELV-{Guid.NewGuid():N}"[..10]);
        var unusedAcc = await CreateAccessibilityFeatureAsync(adminClient, "Braille Signage", $"BRL-{Guid.NewGuid():N}"[..10]);

        var assignEqResp = await SendWithCsrfAsync(adminClient, HttpMethod.Post, $"/api/venues/{venue.Id}/equipment",
            new AssignVenueEquipmentRequest(usedEq.Id, 2));
        assignEqResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var assignAccResp = await SendWithCsrfAsync(adminClient, HttpMethod.Post, $"/api/venues/{venue.Id}/accessibility-features",
            new AssignVenueAccessibilityFeatureRequest(usedAcc.Id));
        assignAccResp.StatusCode.Should().Be(HttpStatusCode.Created);

        // Deleting in-use items must return 409 Conflict
        var delUsedEqResp = await SendWithCsrfAsync(adminClient, HttpMethod.Delete, $"/api/equipment-types/{usedEq.Id}");
        delUsedEqResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var delUsedAccResp = await SendWithCsrfAsync(adminClient, HttpMethod.Delete, $"/api/accessibility-features/{usedAcc.Id}");
        delUsedAccResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Deactivate in-use equipment instead
        var deactivateResp = await SendWithCsrfAsync(adminClient, HttpMethod.Put, $"/api/equipment-types/{usedEq.Id}",
            new UpdateEquipmentTypeRequest(usedEq.Name, usedEq.Code, usedEq.Description, IsActive: false));
        deactivateResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var activeList = await adminClient.GetFromJsonAsync<List<EquipmentTypeDto>>("/api/equipment-types");
        activeList.Should().NotContain(x => x.Id == usedEq.Id);

        var allList = await adminClient.GetFromJsonAsync<List<EquipmentTypeDto>>("/api/equipment-types?includeInactive=true");
        allList.Should().Contain(x => x.Id == usedEq.Id && !x.IsActive);

        // Deleting unused items succeeds with 204 No Content
        var delUnusedEqResp = await SendWithCsrfAsync(adminClient, HttpMethod.Delete, $"/api/equipment-types/{unusedEq.Id}");
        delUnusedEqResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var delUnusedAccResp = await SendWithCsrfAsync(adminClient, HttpMethod.Delete, $"/api/accessibility-features/{unusedAcc.Id}");
        delUnusedAccResp.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task VenueCapabilitiesValidation_RejectsInvalidQuantitiesUnknownIdsAndInactiveReferences()
    {
        var adminClient = await CreateAdminWithMfaClientAsync($"admin-val-{Guid.NewGuid():N}@campus.internal", "P@ssword123!");
        var venue = await CreateVenueAsync(adminClient, "Validation Hall");
        var activeEq = await CreateEquipmentTypeAsync(adminClient, "Speaker", $"SPK-{Guid.NewGuid():N}"[..10]);
        var inactiveEq = await CreateEquipmentTypeAsync(adminClient, "Old CRT", $"CRT-{Guid.NewGuid():N}"[..10]);
        var inactiveAcc = await CreateAccessibilityFeatureAsync(adminClient, "Retired Tag", $"RET-{Guid.NewGuid():N}"[..10]);

        await SendWithCsrfAsync(adminClient, HttpMethod.Put, $"/api/equipment-types/{inactiveEq.Id}",
            new UpdateEquipmentTypeRequest(inactiveEq.Name, inactiveEq.Code, null, IsActive: false));
        await SendWithCsrfAsync(adminClient, HttpMethod.Put, $"/api/accessibility-features/{inactiveAcc.Id}",
            new UpdateAccessibilityFeatureRequest(inactiveAcc.Name, inactiveAcc.Code, null, IsActive: false));

        // 1. Zero and negative quantities -> 400
        (await SendWithCsrfAsync(adminClient, HttpMethod.Post, $"/api/venues/{venue.Id}/equipment",
            new AssignVenueEquipmentRequest(activeEq.Id, 0))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await SendWithCsrfAsync(adminClient, HttpMethod.Post, $"/api/venues/{venue.Id}/equipment",
            new AssignVenueEquipmentRequest(activeEq.Id, -2))).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 2. Unknown catalog IDs -> 400
        (await SendWithCsrfAsync(adminClient, HttpMethod.Post, $"/api/venues/{venue.Id}/equipment",
            new AssignVenueEquipmentRequest(Guid.NewGuid(), 1))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await SendWithCsrfAsync(adminClient, HttpMethod.Post, $"/api/venues/{venue.Id}/accessibility-features",
            new AssignVenueAccessibilityFeatureRequest(Guid.NewGuid()))).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 3. Inactive catalog references -> 400
        (await SendWithCsrfAsync(adminClient, HttpMethod.Post, $"/api/venues/{venue.Id}/equipment",
            new AssignVenueEquipmentRequest(inactiveEq.Id, 1))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await SendWithCsrfAsync(adminClient, HttpMethod.Post, $"/api/venues/{venue.Id}/accessibility-features",
            new AssignVenueAccessibilityFeatureRequest(inactiveAcc.Id))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await SendWithCsrfAsync(adminClient, HttpMethod.Put, $"/api/venues/{venue.Id}/capabilities",
            new ReplaceVenueCapabilitiesRequest(
                [new VenueEquipmentAssignmentItem(inactiveEq.Id, 1)],
                []
            ))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task VenueCapabilities_DuplicateVenueAssignments_Returns409Conflict()
    {
        var adminClient = await CreateAdminWithMfaClientAsync($"admin-vdup-{Guid.NewGuid():N}@campus.internal", "P@ssword123!");
        var venue = await CreateVenueAsync(adminClient, "Dup Assignment Hall");
        var eq = await CreateEquipmentTypeAsync(adminClient, "Document Camera", $"DOC-{Guid.NewGuid():N}"[..10]);
        var acc = await CreateAccessibilityFeatureAsync(adminClient, "Accessible Restroom", $"RST-{Guid.NewGuid():N}"[..10]);

        (await SendWithCsrfAsync(adminClient, HttpMethod.Post, $"/api/venues/{venue.Id}/equipment",
            new AssignVenueEquipmentRequest(eq.Id, 1))).StatusCode.Should().Be(HttpStatusCode.Created);
        (await SendWithCsrfAsync(adminClient, HttpMethod.Post, $"/api/venues/{venue.Id}/equipment",
            new AssignVenueEquipmentRequest(eq.Id, 2))).StatusCode.Should().Be(HttpStatusCode.Conflict);

        (await SendWithCsrfAsync(adminClient, HttpMethod.Post, $"/api/venues/{venue.Id}/accessibility-features",
            new AssignVenueAccessibilityFeatureRequest(acc.Id))).StatusCode.Should().Be(HttpStatusCode.Created);
        (await SendWithCsrfAsync(adminClient, HttpMethod.Post, $"/api/venues/{venue.Id}/accessibility-features",
            new AssignVenueAccessibilityFeatureRequest(acc.Id))).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task CapabilitiesAuthorization_EnforcesAuthenticationMfaAndFacilityAdminScope()
    {
        var adminClient = await CreateAdminWithMfaClientAsync($"admin-authz-{Guid.NewGuid():N}@campus.internal", "P@ssword123!");
        var assignedVenue = await CreateVenueAsync(adminClient, "Assigned Cap Venue");
        var unassignedVenue = await CreateVenueAsync(adminClient, "Unassigned Cap Venue");
        var eq = await CreateEquipmentTypeAsync(adminClient, "Audio Mixer", $"AUD-{Guid.NewGuid():N}"[..10]);

        var facilityEmail = $"fac-cap-{Guid.NewGuid():N}@campus.internal";
        var facilityUser = await EnsureUserWithRoleAsync(facilityEmail, "P@ssword123!", CampusRoles.FacilityAdmin);
        await SendWithCsrfAsync(adminClient, HttpMethod.Post, $"/api/venues/{assignedVenue.Id}/managers",
            new AssignVenueManagerRequest(facilityUser.Id));

        var facilityClient = await CreateAuthenticatedClientAsync(facilityEmail, "P@ssword123!", CampusRoles.FacilityAdmin);
        var coordClient = await CreateAuthenticatedClientAsync($"coord-authz-{Guid.NewGuid():N}@campus.internal", "P@ssword123!", CampusRoles.EventCoordinator);
        var adminNoMfaClient = await CreateAuthenticatedClientAsync($"admin-nomfa-cap-{Guid.NewGuid():N}@campus.internal", "P@ssword123!", CampusRoles.UniversityAdmin);
        var anonClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

        // Anonymous -> 401
        (await anonClient.GetAsync("/api/equipment-types")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonClient.PostAsJsonAsync("/api/equipment-types", new CreateEquipmentTypeRequest("X", "X"))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // UniversityAdmin without MFA -> 403 on catalog and venue capabilities
        (await SendWithCsrfAsync(adminNoMfaClient, HttpMethod.Post, "/api/equipment-types",
            new CreateEquipmentTypeRequest("No MFA", $"NM-{Guid.NewGuid():N}"[..8]))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendWithCsrfAsync(adminNoMfaClient, HttpMethod.Put, $"/api/venues/{assignedVenue.Id}/capabilities",
            new ReplaceVenueCapabilitiesRequest([new VenueEquipmentAssignmentItem(eq.Id, 1)], []))).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // EventCoordinator -> 403 on catalog and venue capabilities
        (await SendWithCsrfAsync(coordClient, HttpMethod.Post, "/api/equipment-types",
            new CreateEquipmentTypeRequest("Coord Eq", $"CE-{Guid.NewGuid():N}"[..8]))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendWithCsrfAsync(coordClient, HttpMethod.Post, $"/api/venues/{assignedVenue.Id}/equipment",
            new AssignVenueEquipmentRequest(eq.Id, 1))).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // FacilityAdmin -> 403 on global catalog and unassigned venue, 200/201 on assigned venue
        (await SendWithCsrfAsync(facilityClient, HttpMethod.Post, "/api/equipment-types",
            new CreateEquipmentTypeRequest("Fac Eq", $"FE-{Guid.NewGuid():N}"[..8]))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendWithCsrfAsync(facilityClient, HttpMethod.Post, $"/api/venues/{unassignedVenue.Id}/equipment",
            new AssignVenueEquipmentRequest(eq.Id, 1))).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var assignedResp = await SendWithCsrfAsync(facilityClient, HttpMethod.Post, $"/api/venues/{assignedVenue.Id}/equipment",
            new AssignVenueEquipmentRequest(eq.Id, 3, "Booth setup"));
        assignedResp.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task VenueCapabilities_AssignRemoveAndIdempotentReplacement_AtomicRollbackOnFailure()
    {
        var adminClient = await CreateAdminWithMfaClientAsync($"admin-repl-{Guid.NewGuid():N}@campus.internal", "P@ssword123!");
        var venue = await CreateVenueAsync(adminClient, "Replacement Hall");

        var eq1 = await CreateEquipmentTypeAsync(adminClient, "Projector", $"PRJ-{Guid.NewGuid():N}"[..10]);
        var eq2 = await CreateEquipmentTypeAsync(adminClient, "Lapel Mic", $"LAP-{Guid.NewGuid():N}"[..10]);
        var acc1 = await CreateAccessibilityFeatureAsync(adminClient, "Ramp Access", $"RMP-{Guid.NewGuid():N}"[..10]);
        var acc2 = await CreateAccessibilityFeatureAsync(adminClient, "Captioned Display", $"CAP-{Guid.NewGuid():N}"[..10]);

        // 1. Idempotent replacement call #1
        var payload = new ReplaceVenueCapabilitiesRequest(
            [new VenueEquipmentAssignmentItem(eq1.Id, 2, "Main screen"), new VenueEquipmentAssignmentItem(eq2.Id, 4)],
            [new VenueAccessibilityAssignmentItem(acc1.Id, "North door")]
        );

        var resp1 = await SendWithCsrfAsync(adminClient, HttpMethod.Put, $"/api/venues/{venue.Id}/capabilities", payload);
        resp1.StatusCode.Should().Be(HttpStatusCode.OK);
        var dto1 = await resp1.Content.ReadFromJsonAsync<VenueDto>();
        dto1!.Equipment.Should().HaveCount(2);
        dto1.AccessibilityFeatures.Should().HaveCount(1);

        // 2. Idempotent replacement call #2 with identical payload preserves records
        var resp2 = await SendWithCsrfAsync(adminClient, HttpMethod.Put, $"/api/venues/{venue.Id}/capabilities", payload);
        resp2.StatusCode.Should().Be(HttpStatusCode.OK);
        var dto2 = await resp2.Content.ReadFromJsonAsync<VenueDto>();
        dto2!.Equipment!.Select(e => e.Id).Should().BeEquivalentTo(dto1.Equipment!.Select(e => e.Id));
        dto2.AccessibilityFeatures!.Select(a => a.Id).Should().BeEquivalentTo(dto1.AccessibilityFeatures!.Select(a => a.Id));

        // 3. Failing replacement with one valid + one unknown ID leaves zero partial updates
        var badPayload = new ReplaceVenueCapabilitiesRequest(
            [new VenueEquipmentAssignmentItem(eq1.Id, 99), new VenueEquipmentAssignmentItem(Guid.NewGuid(), 1)],
            [new VenueAccessibilityAssignmentItem(acc2.Id)]
        );
        var badResp = await SendWithCsrfAsync(adminClient, HttpMethod.Put, $"/api/venues/{venue.Id}/capabilities", badPayload);
        badResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var venueAfterFailure = await adminClient.GetFromJsonAsync<VenueDto>($"/api/venues/{venue.Id}");
        venueAfterFailure!.Equipment.Should().HaveCount(2);
        venueAfterFailure.Equipment!.Single(e => e.EquipmentTypeId == eq1.Id).Quantity.Should().Be(2);
        venueAfterFailure.AccessibilityFeatures.Should().ContainSingle(a => a.AccessibilityFeatureId == acc1.Id);

        // 4. Venue list endpoint also includes structured capabilities
        var venuesList = await adminClient.GetFromJsonAsync<List<VenueDto>>("/api/venues");
        var listedVenue = venuesList!.Single(v => v.Id == venue.Id);
        listedVenue.Equipment.Should().HaveCount(2);
        listedVenue.AccessibilityFeatures.Should().ContainSingle();

        // 5. Granular removal
        (await SendWithCsrfAsync(adminClient, HttpMethod.Delete, $"/api/venues/{venue.Id}/equipment/{eq2.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await SendWithCsrfAsync(adminClient, HttpMethod.Delete, $"/api/venues/{venue.Id}/accessibility-features/{acc1.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var capsAfterRemove = await adminClient.GetFromJsonAsync<VenueCapabilitiesDto>($"/api/venues/{venue.Id}/capabilities");
        capsAfterRemove!.Equipment.Should().ContainSingle(e => e.EquipmentTypeId == eq1.Id);
        capsAfterRemove.AccessibilityFeatures.Should().BeEmpty();
    }

    [Fact]
    public async Task DatabaseConstraints_EnforceUniqueCompositesAndPositiveQuantityCheck()
    {
        var adminClient = await CreateAdminWithMfaClientAsync($"admin-db-{Guid.NewGuid():N}@campus.internal", "P@ssword123!");
        var venue = await CreateVenueAsync(adminClient, "DB Constraint Hall");
        var eq = await CreateEquipmentTypeAsync(adminClient, "Stage Lighting", $"LGT-{Guid.NewGuid():N}"[..10]);
        var acc = await CreateAccessibilityFeatureAsync(adminClient, "Reserved Seating Zone", $"RSZ-{Guid.NewGuid():N}"[..10]);

        // 1. Positive quantity CHECK constraint in PostgreSQL
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CampusVenueDbContext>();
            db.VenueEquipments.Add(new VenueEquipment
            {
                Id = Guid.NewGuid(),
                VenueId = venue.Id,
                EquipmentTypeId = eq.Id,
                Quantity = 0,
                AssignedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            });

            var act = () => db.SaveChangesAsync();
            var ex = await act.Should().ThrowAsync<DbUpdateException>();
            var pgEx = ex.Which.InnerException.Should().BeOfType<PostgresException>().Subject;
            pgEx.SqlState.Should().Be(PostgresErrorCodes.CheckViolation);
            pgEx.ConstraintName.Should().Be("ck_venue_equipment_quantity_positive");
        }

        // 2. Unique composite constraint on venue_equipment(venue_id, equipment_type_id)
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CampusVenueDbContext>();
            db.VenueEquipments.Add(new VenueEquipment
            {
                Id = Guid.NewGuid(),
                VenueId = venue.Id,
                EquipmentTypeId = eq.Id,
                Quantity = 1,
                AssignedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CampusVenueDbContext>();
            db.VenueEquipments.Add(new VenueEquipment
            {
                Id = Guid.NewGuid(),
                VenueId = venue.Id,
                EquipmentTypeId = eq.Id,
                Quantity = 2,
                AssignedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            });

            var act = () => db.SaveChangesAsync();
            var ex = await act.Should().ThrowAsync<DbUpdateException>();
            var pgEx = ex.Which.InnerException.Should().BeOfType<PostgresException>().Subject;
            pgEx.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);
            pgEx.ConstraintName.Should().Be("ux_venue_equipment_venue_equipment_type");
        }

        // 3. Unique composite constraint on venue_accessibility_features(venue_id, accessibility_feature_id)
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CampusVenueDbContext>();
            db.VenueAccessibilityFeatures.Add(new VenueAccessibilityFeature
            {
                Id = Guid.NewGuid(),
                VenueId = venue.Id,
                AccessibilityFeatureId = acc.Id,
                AssignedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CampusVenueDbContext>();
            db.VenueAccessibilityFeatures.Add(new VenueAccessibilityFeature
            {
                Id = Guid.NewGuid(),
                VenueId = venue.Id,
                AccessibilityFeatureId = acc.Id,
                AssignedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            });

            var act = () => db.SaveChangesAsync();
            var ex = await act.Should().ThrowAsync<DbUpdateException>();
            var pgEx = ex.Which.InnerException.Should().BeOfType<PostgresException>().Subject;
            pgEx.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);
            pgEx.ConstraintName.Should().Be("ux_venue_accessibility_features_venue_feature");
        }
    }

    [Fact]
    public async Task ExistingVenueAndBookingWorkflow_RemainsUnaffectedByCapabilities()
    {
        var adminClient = await CreateAdminWithMfaClientAsync($"admin-bk-{Guid.NewGuid():N}@campus.internal", "P@ssword123!");
        var venue = await CreateVenueAsync(adminClient, "Booking Compatible Hall");

        var managerEmail = $"mgr-bk-{Guid.NewGuid():N}@campus.internal";
        var managerUser = await EnsureUserWithRoleAsync(managerEmail, "P@ssword123!", CampusRoles.FacilityAdmin);
        var managerClient = await CreateAuthenticatedClientAsync(managerEmail, "P@ssword123!", CampusRoles.FacilityAdmin);

        var coordEmail = $"coord-bk-{Guid.NewGuid():N}@campus.internal";
        var coordClient = await CreateAuthenticatedClientAsync(coordEmail, "P@ssword123!", CampusRoles.EventCoordinator);

        (await SendWithCsrfAsync(adminClient, HttpMethod.Post, $"/api/venues/{venue.Id}/managers",
            new AssignVenueManagerRequest(managerUser.Id))).StatusCode.Should().Be(HttpStatusCode.OK);

        var eq = await CreateEquipmentTypeAsync(adminClient, "Smart Board", $"SMB-{Guid.NewGuid():N}"[..10]);
        (await SendWithCsrfAsync(managerClient, HttpMethod.Post, $"/api/venues/{venue.Id}/equipment",
            new AssignVenueEquipmentRequest(eq.Id, 1))).StatusCode.Should().Be(HttpStatusCode.Created);

        (await SendWithCsrfAsync(managerClient, HttpMethod.Post, $"/api/venues/{venue.Id}/calendar-coverages",
            new CreateCoverageRequest("Master Schedule", "2026-T2", DateTime.UtcNow.Date.AddDays(-1), DateTime.UtcNow.Date.AddDays(30), null)))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        var startUtc = DateTime.UtcNow.Date.AddDays(5).AddHours(9);
        var endUtc = startUtc.AddHours(2);

        var availResp = await coordClient.PostAsJsonAsync($"/api/venues/{venue.Id}/check-availability",
            new CheckAvailabilityRequest(startUtc, endUtc, 30, 30));
        availResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await availResp.Content.ReadFromJsonAsync<CheckAvailabilityResponse>())!.IsAvailable.Should().BeTrue();

        var bookResp = await SendWithCsrfAsync(coordClient, HttpMethod.Post, $"/api/venues/{venue.Id}/booking-requests",
            new CreateBookingRequest("Capability Compatible Summit", "Testing end-to-end compatibility", 60, startUtc, endUtc, 30, 30, $"cap-bk-{Guid.NewGuid():N}"));
        bookResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var booking = await bookResp.Content.ReadFromJsonAsync<BookingRequestDto>();

        (await SendWithCsrfAsync(managerClient, HttpMethod.Post, $"/api/booking-requests/{booking!.Id}/review",
            new ReviewBookingRequest("Approve", "Approved", null))).StatusCode.Should().Be(HttpStatusCode.OK);

        var confirmResp = await SendWithCsrfAsync(coordClient, HttpMethod.Post, $"/api/booking-requests/{booking.Id}/confirm");
        confirmResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var confirmed = await confirmResp.Content.ReadFromJsonAsync<BookingRequestDto>();
        confirmed!.ReservationReference.Should().NotBeNullOrWhiteSpace();
    }
}
