using System.Net;
using System.Runtime.ExceptionServices;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using CampusVenue.Api.Modules.Facilities.Features.Media;
using Microsoft.Extensions.Options;

namespace CampusVenue.Api.Infrastructure.Storage;

/// <summary>
/// Cloudflare R2 implementation of <see cref="IMediaStorage"/> using the S3-compatible API via AWSSDK.S3.
/// Preserves private object storage with backend-authorized streaming and idempotent deletions.
/// </summary>
public sealed class CloudflareR2MediaStorage : IMediaStorage, IDisposable
{
    private readonly IAmazonS3 _s3Client;
    private readonly string _bucketName;
    private readonly bool _disablePayloadSigning;
    private readonly ILogger<CloudflareR2MediaStorage> _logger;
    private readonly bool _ownsClient;
    private int _disposed;

    public CloudflareR2MediaStorage(
        IOptions<MediaStorageOptions> options,
        ILogger<CloudflareR2MediaStorage> logger)
        : this(CreateS3Client(options.Value.R2), options, logger, ownsClient: true)
    {
    }

    internal CloudflareR2MediaStorage(
        IAmazonS3 s3Client,
        IOptions<MediaStorageOptions> options,
        ILogger<CloudflareR2MediaStorage> logger,
        bool ownsClient = false)
    {
        ArgumentNullException.ThrowIfNull(s3Client);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        var bucketName = options.Value.R2.BucketName?.Trim();
        if (string.IsNullOrWhiteSpace(bucketName))
        {
            throw new InvalidOperationException("VenueMediaStorage:R2:BucketName is required when Provider is 'CloudflareR2'.");
        }

        _s3Client = s3Client;
        _bucketName = bucketName;
        _disablePayloadSigning = Uri.TryCreate(options.Value.R2.Endpoint?.Trim(), UriKind.Absolute, out var endpointUri) &&
                                 string.Equals(endpointUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        _logger = logger;
        _ownsClient = ownsClient;
    }

    public async Task SaveAsync(
        string storageKey,
        Stream content,
        string contentType,
        long? contentLength = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        MediaStorageKeyValidator.ValidateAndSplitSegments(storageKey);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

        if (contentLength.HasValue && contentLength.Value < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(contentLength), "Content length cannot be negative.");
        }

        var normalizedContentType = contentType.Trim();
        FileStream? bufferedTempStream = null;

        try
        {
            var uploadStream = content;
            long? effectiveLength = contentLength;

            if (!effectiveLength.HasValue && content.CanSeek)
            {
                effectiveLength = Math.Max(0, content.Length - content.Position);
            }
            else if (!content.CanSeek && (!effectiveLength.HasValue || !_disablePayloadSigning))
            {
                // Non-seekable streams without a declared length (or over non-TLS test endpoints where
                // AWSSDK.S3 forbids DisablePayloadSigning = true) are spooled to a delete-on-close temp file
                // so PutObject has a deterministic length/hash without unbounded heap allocation.
                var tempPath = Path.Combine(
                    Path.GetTempPath(),
                    $"cv_r2_upload_{Guid.NewGuid():N}.tmp");

                bufferedTempStream = new FileStream(
                    tempPath,
                    FileMode.CreateNew,
                    FileAccess.ReadWrite,
                    FileShare.None,
                    bufferSize: 65536,
                    FileOptions.Asynchronous | FileOptions.DeleteOnClose);

                await content.CopyToAsync(bufferedTempStream, 65536, cancellationToken);
                bufferedTempStream.Position = 0;
                uploadStream = bufferedTempStream;
                effectiveLength = bufferedTempStream.Length;
            }

            var request = new PutObjectRequest
            {
                BucketName = _bucketName,
                Key = storageKey,
                InputStream = uploadStream,
                ContentType = normalizedContentType,
                AutoCloseStream = false,
                DisablePayloadSigning = _disablePayloadSigning,
                UseChunkEncoding = false
            };

            if (effectiveLength.HasValue)
            {
                request.Headers.ContentLength = effectiveLength.Value;
            }

            request.Metadata["storage-key"] = storageKey;

            await _s3Client.PutObjectAsync(request, cancellationToken);
        }
        catch (Exception ex) when (FindException<MediaPayloadTooLargeException>(ex) is { } tooLarge)
        {
            ExceptionDispatchInfo.Capture(tooLarge).Throw();
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (AmazonS3Exception ex)
        {
            _logger.LogError(
                ex,
                "Cloudflare R2 upload failed for object {StorageKey} in bucket {BucketName} (HTTP {StatusCode}, ErrorCode {ErrorCode}).",
                storageKey,
                _bucketName,
                (int)ex.StatusCode,
                ex.ErrorCode);
            throw;
        }
        finally
        {
            if (bufferedTempStream is not null)
            {
                await bufferedTempStream.DisposeAsync();
            }
        }
    }

    public async Task<MediaFileStreamResult?> OpenReadAsync(
        string storageKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        MediaStorageKeyValidator.ValidateAndSplitSegments(storageKey);

        var request = new GetObjectRequest
        {
            BucketName = _bucketName,
            Key = storageKey
        };

        try
        {
            var response = await _s3Client.GetObjectAsync(request, cancellationToken);
            if (response.ResponseStream is null)
            {
                response.Dispose();
                return null;
            }

            long? length = response.Headers.ContentLength >= 0
                ? response.Headers.ContentLength
                : response.ContentLength >= 0
                    ? response.ContentLength
                    : null;

            return new MediaFileStreamResult(new ResponseOwningStream(response), length);
        }
        catch (AmazonS3Exception ex) when (IsNotFound(ex))
        {
            return null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (AmazonS3Exception ex)
        {
            _logger.LogError(
                ex,
                "Cloudflare R2 read failed for object {StorageKey} in bucket {BucketName} (HTTP {StatusCode}, ErrorCode {ErrorCode}).",
                storageKey,
                _bucketName,
                (int)ex.StatusCode,
                ex.ErrorCode);
            throw;
        }
    }

    public async Task DeleteAsync(
        string storageKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        MediaStorageKeyValidator.ValidateAndSplitSegments(storageKey);

        var request = new DeleteObjectRequest
        {
            BucketName = _bucketName,
            Key = storageKey
        };

        try
        {
            await _s3Client.DeleteObjectAsync(request, cancellationToken);
        }
        catch (AmazonS3Exception ex) when (IsNotFound(ex))
        {
            _logger.LogDebug(
                "Cloudflare R2 object {StorageKey} in bucket {BucketName} was already absent during deletion.",
                storageKey,
                _bucketName);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (AmazonS3Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Cloudflare R2 delete failed for object {StorageKey} in bucket {BucketName} (HTTP {StatusCode}, ErrorCode {ErrorCode}).",
                storageKey,
                _bucketName,
                (int)ex.StatusCode,
                ex.ErrorCode);
            throw;
        }
    }

    public void Dispose()
    {
        if (_ownsClient && Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _s3Client.Dispose();
        }
    }

    internal static AmazonS3Config CreateClientConfig(CloudflareR2Options r2Options)
    {
        ArgumentNullException.ThrowIfNull(r2Options);

        var endpoint = r2Options.Endpoint?.Trim();
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            throw new InvalidOperationException("VenueMediaStorage:R2:Endpoint is required when Provider is 'CloudflareR2'.");
        }

        var region = string.IsNullOrWhiteSpace(r2Options.Region)
            ? "auto"
            : r2Options.Region.Trim();

        return new AmazonS3Config
        {
            ServiceURL = endpoint,
            ForcePathStyle = true,
            AuthenticationRegion = region,
            RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
            ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED
        };
    }

    private static AmazonS3Client CreateS3Client(CloudflareR2Options r2Options)
    {
        ArgumentNullException.ThrowIfNull(r2Options);

        if (string.IsNullOrWhiteSpace(r2Options.AccessKeyId))
        {
            throw new InvalidOperationException("VenueMediaStorage:R2:AccessKeyId is required when Provider is 'CloudflareR2'.");
        }

        if (string.IsNullOrWhiteSpace(r2Options.SecretAccessKey))
        {
            throw new InvalidOperationException("VenueMediaStorage:R2:SecretAccessKey is required when Provider is 'CloudflareR2'.");
        }

        var credentials = new BasicAWSCredentials(
            r2Options.AccessKeyId.Trim(),
            r2Options.SecretAccessKey.Trim());

        return new AmazonS3Client(credentials, CreateClientConfig(r2Options));
    }

    private static bool IsNotFound(AmazonS3Exception ex)
    {
        return ex.StatusCode == HttpStatusCode.NotFound ||
               string.Equals(ex.ErrorCode, "NoSuchKey", StringComparison.OrdinalIgnoreCase);
    }

    private static TException? FindException<TException>(Exception exception) where TException : Exception
    {
        for (var current = exception; current is not null; current = current.InnerException!)
        {
            if (current is TException matched)
            {
                return matched;
            }
        }

        return null;
    }

    private sealed class ResponseOwningStream : Stream
    {
        private readonly GetObjectResponse _response;
        private readonly Stream _inner;
        private int _disposed;

        public ResponseOwningStream(GetObjectResponse response)
        {
            _response = response;
            _inner = response.ResponseStream;
        }

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => _inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => _inner.Length;
        public override long Position
        {
            get => _inner.Position;
            set => _inner.Position = value;
        }

        public override void Flush() => _inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => _inner.FlushAsync(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => _inner.Read(buffer);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            _inner.ReadAsync(buffer, offset, count, cancellationToken);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            _inner.ReadAsync(buffer, cancellationToken);

        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing && Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _inner.Dispose();
                _response.Dispose();
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                await _inner.DisposeAsync();
                _response.Dispose();
            }

            await base.DisposeAsync();
        }
    }
}
