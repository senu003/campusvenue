using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using QRCoder;

namespace CampusVenue.Api.Modules.Registrations.Services;

/// <summary>
/// Minimal opaque QR token payload containing zero PII or internal database primary keys.
/// </summary>
public sealed record TicketQrPayload(
    int V,
    string Ref,
    string Nonce,
    long IssuedUnix
);

public sealed record GeneratedQrPass(
    string QrPayload,
    string QrCodeSvg,
    string QrCodeDataUrl
);

public interface ITicketQrCodeService
{
    GeneratedQrPass GenerateQrPass(string ticketReference, string qrNonce, DateTime issuedAtUtc);

    bool TryUnprotectPayload(string protectedPayload, out TicketQrPayload? payload);
}

/// <summary>
/// Protects digital ticket QR payloads with ASP.NET Core Data Protection and renders local vector SVG QR codes via QRCoder.
/// </summary>
public sealed class TicketQrCodeService(IDataProtectionProvider dataProtectionProvider)
    : ITicketQrCodeService
{
    private const string ProtectorPurpose = "CampusVenue.Registrations.TicketQr.v1";
    private const string PayloadPrefix = "CV1.";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IDataProtector _protector = dataProtectionProvider.CreateProtector(ProtectorPurpose);

    public GeneratedQrPass GenerateQrPass(string ticketReference, string qrNonce, DateTime issuedAtUtc)
    {
        var utc = DateTime.SpecifyKind(issuedAtUtc, DateTimeKind.Utc);
        var model = new TicketQrPayload(
            V: 1,
            Ref: ticketReference,
            Nonce: qrNonce,
            IssuedUnix: new DateTimeOffset(utc).ToUnixTimeSeconds());

        var json = JsonSerializer.Serialize(model, JsonOptions);
        var protectedPayload = $"{PayloadPrefix}{_protector.Protect(json)}";

        using var qrGenerator = new QRCodeGenerator();
        using var qrCodeData = qrGenerator.CreateQrCode(protectedPayload, QRCodeGenerator.ECCLevel.M);
        using var qrCode = new SvgQRCode(qrCodeData);
        var qrCodeSvg = qrCode.GetGraphic(8);
        var qrCodeDataUrl = $"data:image/svg+xml;utf8,{Uri.EscapeDataString(qrCodeSvg)}";

        return new GeneratedQrPass(protectedPayload, qrCodeSvg, qrCodeDataUrl);
    }

    public bool TryUnprotectPayload(string protectedPayload, out TicketQrPayload? payload)
    {
        payload = null;
        if (string.IsNullOrWhiteSpace(protectedPayload) ||
            !protectedPayload.StartsWith(PayloadPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            var token = protectedPayload[PayloadPrefix.Length..];
            var json = _protector.Unprotect(token);
            var parsed = JsonSerializer.Deserialize<TicketQrPayload>(json, JsonOptions);
            if (parsed == null || string.IsNullOrWhiteSpace(parsed.Ref) || string.IsNullOrWhiteSpace(parsed.Nonce))
            {
                return false;
            }

            payload = parsed;
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
