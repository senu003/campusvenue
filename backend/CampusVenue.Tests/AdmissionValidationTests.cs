using CampusVenue.Api.Modules.Events.Domain;
using CampusVenue.Api.Modules.Events.Services;
using CampusVenue.Api.Modules.Registrations.Services;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Xunit;

namespace CampusVenue.Tests;

public class AdmissionValidationTests
{
    [Fact]
    public void ValidateAdmissionConfiguration_EnforcesModeRulesWindowsAndVenueCapacity()
    {
        var sessionStart = new DateTime(2026, 12, 25, 9, 0, 0, DateTimeKind.Utc);
        var opensAt = new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);
        var closesAt = new DateTime(2026, 12, 25, 8, 0, 0, DateTimeKind.Utc);

        // 1. Default null defaults to Open when permitted
        var (openDefault, errDefault) = EventValidationHelper.ValidateAdmissionConfiguration(
            null, null, null, null, sessionStart, 300, defaultNullModeToOpen: true);
        errDefault.Should().BeNull();
        openDefault!.AdmissionMode.Should().Be(EventAdmissionMode.Open);
        openDefault.MaxRegistrationCapacity.Should().BeNull();

        // 2. Open rejects capacity or window values
        var (openWithCap, errOpenCap) = EventValidationHelper.ValidateAdmissionConfiguration(
            EventAdmissionMode.Open, null, null, 50, sessionStart, 300);
        openWithCap.Should().BeNull();
        errOpenCap.Should().Contain("not applicable");

        // 3. Invalid mode rejected
        var (badMode, errBadMode) = EventValidationHelper.ValidateAdmissionConfiguration(
            "VipOnly", opensAt, closesAt, 50, sessionStart, 300);
        badMode.Should().BeNull();
        errBadMode.Should().Contain("Invalid admission mode");

        // 4. GeneralAdmission valid config
        var (gaValid, errGa) = EventValidationHelper.ValidateAdmissionConfiguration(
            "generaladmission", opensAt, closesAt, 150, sessionStart, 300);
        errGa.Should().BeNull();
        gaValid!.AdmissionMode.Should().Be(EventAdmissionMode.GeneralAdmission);
        gaValid.MaxRegistrationCapacity.Should().Be(150);

        // 5. AssignedSeating valid config
        var (asValid, errAs) = EventValidationHelper.ValidateAdmissionConfiguration(
            EventAdmissionMode.AssignedSeating, opensAt, closesAt, 300, sessionStart, 300);
        errAs.Should().BeNull();
        asValid!.AdmissionMode.Should().Be(EventAdmissionMode.AssignedSeating);

        // 6. Opening time must be before closing time
        var (badOrder, errOrder) = EventValidationHelper.ValidateAdmissionConfiguration(
            EventAdmissionMode.GeneralAdmission, closesAt, opensAt, 100, sessionStart, 300);
        badOrder.Should().BeNull();
        errOrder.Should().Contain("strictly after registration opening time");

        // 7. Closing time must be before first session start
        var (lateClose, errLate) = EventValidationHelper.ValidateAdmissionConfiguration(
            EventAdmissionMode.GeneralAdmission, opensAt, sessionStart, 100, sessionStart, 300);
        lateClose.Should().BeNull();
        errLate.Should().Contain("strictly before the first scheduled session begins");

        // 8. Non-positive capacity rejected
        var (zeroCap, errZero) = EventValidationHelper.ValidateAdmissionConfiguration(
            EventAdmissionMode.GeneralAdmission, opensAt, closesAt, 0, sessionStart, 300);
        zeroCap.Should().BeNull();
        errZero.Should().Contain("positive integer");

        // 9. Capacity exceeding venue capacity rejected
        var (overCap, errOver) = EventValidationHelper.ValidateAdmissionConfiguration(
            EventAdmissionMode.AssignedSeating, opensAt, closesAt, 301, sessionStart, 300);
        overCap.Should().BeNull();
        errOver.Should().Contain("cannot exceed the available venue capacity");
    }

    [Fact]
    public void TicketQrCodeService_ProtectsPayloadWithoutPiiAndRejectsTampering()
    {
        var dpProvider = DataProtectionProvider.Create("CampusVenue.Tests");
        var qrService = new TicketQrCodeService(dpProvider);

        var ticketRef = "TKT-20261212-A1B2C3D4E5";
        var nonce = "00112233445566778899AABBCCDDEEFF";
        var issuedAt = new DateTime(2026, 12, 12, 10, 30, 0, DateTimeKind.Utc);

        var pass = qrService.GenerateQrPass(ticketRef, nonce, issuedAt);

        pass.QrPayload.Should().StartWith("CV1.");
        pass.QrPayload.Should().NotContain(ticketRef);
        pass.QrPayload.Should().NotContain(nonce);
        pass.QrPayload.Should().NotContain("@");
        pass.QrCodeSvg.Should().Contain("<svg");
        pass.QrCodeSvg.Should().NotContain("@");
        pass.QrCodeDataUrl.Should().StartWith("data:image/svg+xml;utf8,");

        qrService.TryUnprotectPayload(pass.QrPayload, out var decoded).Should().BeTrue();
        decoded.Should().NotBeNull();
        decoded!.V.Should().Be(1);
        decoded.Ref.Should().Be(ticketRef);
        decoded.Nonce.Should().Be(nonce);

        // Tampering any character in protected payload must fail verification
        var lastChar = pass.QrPayload[^1];
        var tamperedChar = lastChar == 'A' ? 'B' : 'A';
        var tamperedPayload = pass.QrPayload[..^1] + tamperedChar;
        qrService.TryUnprotectPayload(tamperedPayload, out var tamperedDecoded).Should().BeFalse();
        tamperedDecoded.Should().BeNull();
    }
}
