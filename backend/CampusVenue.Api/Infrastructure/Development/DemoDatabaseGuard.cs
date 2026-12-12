using CampusVenue.Api.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CampusVenue.Api.Infrastructure.Development;

/// <summary>
/// Enforces strict database safety boundaries for development demo data tooling.
/// Ensures seeding and cleanup execute ONLY in the Development environment against the local 'campusvenue_dev' database.
/// </summary>
public static class DemoDatabaseGuard
{
    public const string RequiredDatabaseName = "campusvenue_dev";
    public const string ForbiddenTestDatabaseName = "campusvenue_test";

    private static readonly HashSet<string> AllowedLocalHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "localhost",
        "127.0.0.1",
        "::1",
        "postgres",
        "campusvenue-postgres"
    };

    public static NpgsqlConnectionStringBuilder ValidateEnvironmentAndConnectionString(
        bool isDevelopment,
        string? environmentName,
        string? connectionString)
    {
        if (!isDevelopment)
        {
            throw new InvalidOperationException(
                $"Refusing to run demo data tooling outside the 'Development' environment (current environment: '{environmentName ?? "Unknown"}').");
        }

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Refusing to run demo data tooling: ConnectionStrings:DefaultConnection is empty or missing.");
        }

        NpgsqlConnectionStringBuilder csb;
        try
        {
            csb = new NpgsqlConnectionStringBuilder(connectionString);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidOperationException(
                "Refusing to run demo data tooling: ConnectionStrings:DefaultConnection is not a valid PostgreSQL connection string.",
                ex);
        }

        var database = csb.Database?.Trim();
        if (string.IsNullOrWhiteSpace(database))
        {
            throw new InvalidOperationException(
                $"Refusing to run demo data tooling: connection string must explicitly target '{RequiredDatabaseName}'.");
        }

        if (string.Equals(database, ForbiddenTestDatabaseName, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Refusing to run demo data tooling against the isolated test database '{ForbiddenTestDatabaseName}'. Only '{RequiredDatabaseName}' is permitted.");
        }

        if (!string.Equals(database, RequiredDatabaseName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Refusing to run demo data tooling against database '{database}'. Only '{RequiredDatabaseName}' is permitted.");
        }

        var host = csb.Host?.Trim();
        if (string.IsNullOrWhiteSpace(host) || !AllowedLocalHosts.Contains(host))
        {
            throw new InvalidOperationException(
                $"Refusing to run demo data tooling against non-local database host '{host ?? "<empty>"}'. Only local development hosts are permitted.");
        }

        return csb;
    }

    public static async Task<string> VerifyLiveDatabaseAsync(
        CampusVenueDbContext dbContext,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        var connection = dbContext.Database.GetDbConnection();
        var shouldClose = connection.State != System.Data.ConnectionState.Open;
        if (shouldClose)
        {
            await connection.OpenAsync(cancellationToken);
        }

        try
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT current_database();";
            var rawDbName = await cmd.ExecuteScalarAsync(cancellationToken);
            var liveDatabase = rawDbName?.ToString()?.Trim();

            if (string.Equals(liveDatabase, ForbiddenTestDatabaseName, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Live PostgreSQL database verification failed: connected to '{ForbiddenTestDatabaseName}', which is strictly forbidden for demo data tooling.");
            }

            if (!string.Equals(liveDatabase, RequiredDatabaseName, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Live PostgreSQL database verification failed: connected to '{liveDatabase ?? "<null>"}', expected '{RequiredDatabaseName}'.");
            }

            return liveDatabase!;
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync();
            }
        }
    }
}
