using System.Text.Json;
using System.Text.Json.Serialization;

namespace CampusVenue.Api.Infrastructure.Development;

internal sealed class DemoDataManifest
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public int ManifestVersion { get; set; } = 1;
    public string TargetDatabase { get; set; } = DemoDatabaseGuard.RequiredDatabaseName;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public List<Guid> UserIds { get; set; } = [];
    public List<ManifestUserRecord> Users { get; set; } = [];
    public List<Guid> EquipmentTypeIds { get; set; } = [];
    public List<Guid> AccessibilityFeatureIds { get; set; } = [];
    public List<Guid> BuildingIds { get; set; } = [];
    public List<Guid> VenueIds { get; set; } = [];
    public List<ManifestVenueManagerRecord> VenueManagers { get; set; } = [];
    public List<Guid> VenueEquipmentIds { get; set; } = [];
    public List<Guid> VenueAccessibilityFeatureIds { get; set; } = [];
    public List<Guid> VenueMediaIds { get; set; } = [];
    public List<Guid> VenueCalendarCoverageIds { get; set; } = [];
    public List<Guid> VenueCalendarBlockIds { get; set; } = [];
    public List<Guid> BookingRequestIds { get; set; } = [];
    public List<Guid> BookingNotificationIds { get; set; } = [];
    public List<Guid> ConfirmedReservationIds { get; set; } = [];
    public List<Guid> EventIds { get; set; } = [];
    public List<Guid> EventReservationIds { get; set; } = [];
    public List<Guid> EventSessionIds { get; set; } = [];
    public List<Guid> EventRegistrationQuotaIds { get; set; } = [];
    public List<Guid> EventRegistrationIds { get; set; } = [];
    public List<Guid> EventTicketIds { get; set; } = [];
    public List<string> StorageKeys { get; set; } = [];

    public static void AddDistinct(List<Guid> list, Guid id)
    {
        if (id != Guid.Empty && !list.Contains(id))
        {
            list.Add(id);
        }
    }

    public static void AddDistinct(List<string> list, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value) && !list.Contains(value, StringComparer.Ordinal))
        {
            list.Add(value);
        }
    }

    public void AddVenueManager(Guid venueId, Guid userId)
    {
        if (!VenueManagers.Any(m => m.VenueId == venueId && m.UserId == userId))
        {
            VenueManagers.Add(new ManifestVenueManagerRecord(venueId, userId));
        }
    }

    public void UpsertUser(Guid userId, string email, IReadOnlyList<string> roles)
    {
        AddDistinct(UserIds, userId);
        var existing = Users.FirstOrDefault(u => u.Id == userId);
        if (existing != null)
        {
            existing.Email = email;
            existing.Roles = [.. roles];
        }
        else
        {
            Users.Add(new ManifestUserRecord
            {
                Id = userId,
                Email = email,
                Roles = [.. roles]
            });
        }
    }

    public static async Task<DemoDataManifest?> LoadAsync(string manifestPath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(manifestPath))
        {
            return null;
        }

        var json = await File.ReadAllTextAsync(manifestPath, cancellationToken);
        return JsonSerializer.Deserialize<DemoDataManifest>(json, JsonOptions);
    }

    public async Task SaveAsync(string manifestPath, CancellationToken cancellationToken = default)
    {
        var dir = Path.GetDirectoryName(manifestPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        UpdatedAtUtc = DateTime.UtcNow;
        var json = JsonSerializer.Serialize(this, JsonOptions);
        var tempPath = $"{manifestPath}.{Guid.NewGuid():N}.tmp";
        await File.WriteAllTextAsync(tempPath, json, cancellationToken);
        File.Move(tempPath, manifestPath, overwrite: true);
    }
}

internal sealed class ManifestUserRecord
{
    public Guid Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public List<string> Roles { get; set; } = [];
}

internal sealed record ManifestVenueManagerRecord(Guid VenueId, Guid UserId);
