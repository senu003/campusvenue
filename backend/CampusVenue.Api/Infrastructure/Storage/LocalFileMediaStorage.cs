using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace CampusVenue.Api.Infrastructure.Storage;

/// <summary>
/// Local filesystem implementation of <see cref="IMediaStorage"/> for development and testing.
/// Enforces strict key validation, path-traversal prevention, and atomic temp-file writes.
/// </summary>
public sealed partial class LocalFileMediaStorage : IMediaStorage
{
    private readonly string _rootPath;
    private readonly string _rootPathWithSeparator;
    private readonly ILogger<LocalFileMediaStorage> _logger;

    public LocalFileMediaStorage(
        IOptions<MediaStorageOptions> options,
        IHostEnvironment environment,
        ILogger<LocalFileMediaStorage> logger)
    {
        _logger = logger;

        var configuredRoot = string.IsNullOrWhiteSpace(options.Value.RootPath)
            ? "storage/venue-media"
            : options.Value.RootPath.Trim();

        var resolved = Path.IsPathRooted(configuredRoot)
            ? configuredRoot
            : Path.Combine(environment.ContentRootPath, configuredRoot);

        _rootPath = Path.GetFullPath(resolved)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        _rootPathWithSeparator = _rootPath + Path.DirectorySeparatorChar;
    }

    public async Task SaveAsync(
        string storageKey,
        Stream content,
        string contentType,
        long? contentLength = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var targetPath = ResolveSafePath(storageKey);
        var targetDir = Path.GetDirectoryName(targetPath)
            ?? throw new InvalidOperationException("Target storage directory could not be resolved.");

        Directory.CreateDirectory(targetDir);

        var tempPath = Path.Combine(targetDir, $".upload-{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var fileStream = new FileStream(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 65536,
                useAsync: true))
            {
                await content.CopyToAsync(fileStream, cancellationToken);
                await fileStream.FlushAsync(cancellationToken);
            }

            File.Move(tempPath, targetPath, overwrite: false);
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    public Task<MediaFileStreamResult?> OpenReadAsync(
        string storageKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var targetPath = ResolveSafePath(storageKey);
        if (!File.Exists(targetPath))
        {
            return Task.FromResult<MediaFileStreamResult?>(null);
        }

        var fileInfo = new FileInfo(targetPath);
        var stream = new FileStream(
            targetPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 65536,
            useAsync: true);

        return Task.FromResult<MediaFileStreamResult?>(new MediaFileStreamResult(stream, fileInfo.Length));
    }

    public Task DeleteAsync(
        string storageKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var targetPath = ResolveSafePath(storageKey);
        if (File.Exists(targetPath))
        {
            File.Delete(targetPath);
        }

        return Task.CompletedTask;
    }

    internal string ResolveSafePath(string storageKey)
    {
        if (string.IsNullOrWhiteSpace(storageKey))
        {
            throw new ArgumentException("Storage key cannot be empty.", nameof(storageKey));
        }

        if (storageKey.Contains('\\') || storageKey.Contains(':') || storageKey.Contains('\0'))
        {
            throw new ArgumentException("Storage key contains forbidden path characters.", nameof(storageKey));
        }

        if (storageKey.StartsWith('/') || storageKey.EndsWith('/'))
        {
            throw new ArgumentException("Storage key cannot start or end with '/'.", nameof(storageKey));
        }

        var segments = storageKey.Split('/');
        foreach (var segment in segments)
        {
            if (string.IsNullOrEmpty(segment) || segment is "." or ".." || !SafeSegmentRegex().IsMatch(segment))
            {
                throw new ArgumentException("Storage key contains invalid path segments.", nameof(storageKey));
            }
        }

        var relativePath = string.Join(Path.DirectorySeparatorChar, segments);
        var fullPath = Path.GetFullPath(Path.Combine(_rootPath, relativePath));

        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (!fullPath.StartsWith(_rootPathWithSeparator, comparison))
        {
            throw new UnauthorizedAccessException("Resolved storage path escapes the configured storage root.");
        }

        return fullPath;
    }

    private void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to remove temporary upload file.");
        }
    }

    [GeneratedRegex("^[a-zA-Z0-9._-]+$", RegexOptions.Compiled)]
    private static partial Regex SafeSegmentRegex();
}
