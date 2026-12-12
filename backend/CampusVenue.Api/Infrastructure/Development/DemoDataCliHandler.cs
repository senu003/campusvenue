namespace CampusVenue.Api.Infrastructure.Development;

/// <summary>
/// Explicit CLI dispatcher for development-only demo dataset seeding and cleanup.
/// Never runs during regular web server startup unless --seed-demo-data or --clean-demo-data is explicitly supplied.
/// </summary>
public static class DemoDataCliHandler
{
    public static async Task<bool> TryExecuteAsync(
        IServiceProvider services,
        IHostEnvironment environment,
        string[] args,
        IConfiguration configuration,
        ILogger logger,
        CancellationToken cancellationToken = default)
    {
        var isSeed = args.Any(a => string.Equals(a, "--seed-demo-data", StringComparison.OrdinalIgnoreCase));
        var isClean = args.Any(a => string.Equals(a, "--clean-demo-data", StringComparison.OrdinalIgnoreCase));

        if (!isSeed && !isClean)
        {
            return false;
        }

        if (isSeed && isClean)
        {
            Console.Error.WriteLine("ERROR: Cannot specify both --seed-demo-data and --clean-demo-data.");
            Environment.ExitCode = 1;
            return true;
        }

        var dryRun = args.Any(a => string.Equals(a, "--dry-run", StringComparison.OrdinalIgnoreCase));
        var manifestPath = GetArgValue(args, "--manifest-file");
        var inputFile = GetArgValue(args, "--input-file");

        if (string.IsNullOrWhiteSpace(manifestPath))
        {
            Console.Error.WriteLine("ERROR: --manifest-file <path> is required.");
            Environment.ExitCode = 1;
            return true;
        }

        try
        {
            var connectionString = configuration.GetConnectionString("DefaultConnection");
            DemoDatabaseGuard.ValidateEnvironmentAndConnectionString(
                environment.IsDevelopment(),
                environment.EnvironmentName,
                connectionString);

            Environment.ExitCode = isSeed
                ? await DemoDataSeeder.ExecuteAsync(services, manifestPath, inputFile, dryRun, logger, cancellationToken)
                : await DemoDataCleaner.ExecuteAsync(services, manifestPath, dryRun, logger, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Demo data CLI operation failed safely.");
            Console.Error.WriteLine($"DEMO DATA ERROR: {ex.Message}");
            Environment.ExitCode = 1;
        }

        return true;
    }

    private static string? GetArgValue(string[] args, string flagName)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], flagName, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }
        return null;
    }
}
