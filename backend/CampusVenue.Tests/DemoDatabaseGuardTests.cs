using CampusVenue.Api.Infrastructure.Development;
using CampusVenue.Api.Infrastructure.Storage;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace CampusVenue.Tests;

public class DemoDatabaseGuardTests
{
    [Fact]
    public void ValidateEnvironmentAndConnectionString_ShouldAllowDevelopmentAndLocalCampusVenueDev()
    {
        var conn = "Host=localhost;Port=5432;Database=campusvenue_dev;Username=campusvenue_user;Password=dev_placeholder";

        var result = DemoDatabaseGuard.ValidateEnvironmentAndConnectionString(
            isDevelopment: true,
            environmentName: "Development",
            connectionString: conn);

        result.Database.Should().Be("campusvenue_dev");
        result.Host.Should().Be("localhost");
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("Test")]
    public void ValidateEnvironmentAndConnectionString_ShouldRefuseNonDevelopmentEnvironments(string envName)
    {
        var conn = "Host=localhost;Port=5432;Database=campusvenue_dev;Username=campusvenue_user;Password=dev_placeholder";

        Action act = () => DemoDatabaseGuard.ValidateEnvironmentAndConnectionString(
            isDevelopment: false,
            environmentName: envName,
            connectionString: conn);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Development*");
    }

    [Theory]
    [InlineData("Host=127.0.0.1;Port=5434;Database=campusvenue_test;Username=campusvenue_test_admin;Password=test")]
    [InlineData("Host=localhost;Port=5432;Database=campusvenue_prod;Username=admin;Password=prod")]
    [InlineData("Host=localhost;Port=5432;Database=postgres;Username=postgres;Password=pass")]
    [InlineData("Host=localhost;Port=5432;Username=campusvenue_user;Password=pass")]
    public void ValidateEnvironmentAndConnectionString_ShouldRefuseTestOrNonDevDatabases(string conn)
    {
        Action act = () => DemoDatabaseGuard.ValidateEnvironmentAndConnectionString(
            isDevelopment: true,
            environmentName: "Development",
            connectionString: conn);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void ValidateEnvironmentAndConnectionString_ShouldRefuseRemoteDatabaseHost()
    {
        var conn = "Host=db.prod.university.edu;Port=5432;Database=campusvenue_dev;Username=admin;Password=pass";

        Action act = () => DemoDatabaseGuard.ValidateEnvironmentAndConnectionString(
            isDevelopment: true,
            environmentName: "Development",
            connectionString: conn);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*non-local*");
    }

    [Fact]
    public async Task DemoPngGenerator_ShouldProduceValidPngAcceptedByImageUploadValidator()
    {
        var bytes = DemoPngGenerator.CreateGradientBanner(
            640,
            360,
            (15, 23, 42),
            (37, 99, 235),
            (56, 189, 248));

        await using var stream = new MemoryStream(bytes);
        var formFile = new FormFile(stream, 0, bytes.Length, "file", "demo-banner.png");
        var options = new MediaStorageOptions
        {
            MaxFileSizeBytes = 5 * 1024 * 1024,
            MinWidth = 16,
            MinHeight = 16,
            MaxWidth = 8192,
            MaxHeight = 8192
        };

        var (validated, errorResult) = await ImageUploadValidator.ValidateUploadedImageAsync(
            formFile,
            "events",
            Guid.NewGuid(),
            "event-banner",
            options,
            CancellationToken.None);

        errorResult.Should().BeNull();
        validated.Should().NotBeNull();
        await using (validated!)
        {
            validated.DetectedContentType.Should().Be("image/png");
            validated.Width.Should().Be(640);
            validated.Height.Should().Be(360);
        }
    }
}
