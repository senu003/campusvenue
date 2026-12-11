using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security;
using System.Text;
using Amazon.Runtime;
using Amazon.S3;
using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Infrastructure.Storage;
using CampusVenue.Api.Modules.Facilities.Features.Media;
using CampusVenue.Api.Modules.Facilities.Features.Venues;
using CampusVenue.Api.Modules.Identity.Domain;
using CampusVenue.Api.Modules.Identity.Features.Auth;
using CampusVenue.Api.Modules.Identity.Features.TwoFactor;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace CampusVenue.Tests;

public class CloudflareR2MediaStorageTests
{
    internal const string TestBucket = "campusvenue-test-bucket";

    internal static MediaStorageOptions CreateTestR2Options(string endpoint, string bucketName = TestBucket)
    {
        return new MediaStorageOptions
        {
            Provider = MediaStorageOptions.CloudflareR2Provider,
            R2 = new CloudflareR2Options
            {
                Endpoint = endpoint,
                BucketName = bucketName,
                Region = "auto",
                AccessKeyId = "test-access-key",
                SecretAccessKey = "test-secret-key"
            }
        };
    }

    internal static (AmazonS3Client Client, CloudflareR2MediaStorage Storage) CreateStorageForServer(ControlledS3Server server)
    {
        var r2Options = CreateTestR2Options(server.BaseUri.ToString());
        var client = new AmazonS3Client(
            new BasicAWSCredentials(r2Options.R2.AccessKeyId, r2Options.R2.SecretAccessKey),
            CloudflareR2MediaStorage.CreateClientConfig(r2Options.R2));

        var storage = new CloudflareR2MediaStorage(
            client,
            Options.Create(r2Options),
            NullLogger<CloudflareR2MediaStorage>.Instance,
            ownsClient: false);

        return (client, storage);
    }

    [Fact]
    public void CreateClientConfig_ConfiguresPathStyleAutoRegionAndChecksumDefaults()
    {
        var config = CloudflareR2MediaStorage.CreateClientConfig(new CloudflareR2Options
        {
            Endpoint = "  https://account123.r2.cloudflarestorage.com  ",
            BucketName = "campusvenue-media",
            Region = "  auto ",
            AccessKeyId = "test-access-key",
            SecretAccessKey = "test-secret-key"
        });

        config.ServiceURL.Should().Be("https://account123.r2.cloudflarestorage.com/");
        config.ForcePathStyle.Should().BeTrue();
        config.AuthenticationRegion.Should().Be("auto");
        config.RequestChecksumCalculation.Should().Be(RequestChecksumCalculation.WHEN_REQUIRED);
        config.ResponseChecksumValidation.Should().Be(ResponseChecksumValidation.WHEN_REQUIRED);
    }

    [Fact]
    public async Task CloudflareR2MediaStorage_SatisfiesUploadRetrieveMetadataAndIdempotentDeleteContract()
    {
        await using var server = await ControlledS3Server.StartAsync(TestBucket);
        var (client, storage) = CreateStorageForServer(server);
        using var _ = client;
        using var __ = storage;

        const string key = "venues/00112233445566778899aabbccddeeff/photo.png";
        var payload = CreateValidPng();

        await using (var input = new MemoryStream(payload))
        {
            await storage.SaveAsync(key, input, "image/png", payload.LongLength);
        }

        server.Objects.Should().ContainKey(key);
        var stored = server.Objects[key];
        stored.Bytes.Should().Equal(payload);
        stored.ContentType.Should().Be("image/png");
        stored.MetadataStorageKey.Should().Be(key);

        server.Requests.Should().ContainSingle(r =>
            r.Method == HttpMethods.Put &&
            r.Path == $"/{TestBucket}/{key}" &&
            r.Authorization != null &&
            r.Authorization.StartsWith("AWS4-HMAC-SHA256", StringComparison.Ordinal) &&
            r.Authorization.Contains("/auto/s3/aws4_request", StringComparison.Ordinal));

        var opened = await storage.OpenReadAsync(key);
        opened.Should().NotBeNull();
        opened!.ContentLength.Should().Be(payload.LongLength);
        await using (opened.Stream)
        {
            using var ms = new MemoryStream();
            await opened.Stream.CopyToAsync(ms);
            ms.ToArray().Should().Equal(payload);
        }

        await storage.DeleteAsync(key);
        server.Objects.Should().NotContainKey(key);
        (await storage.OpenReadAsync(key)).Should().BeNull();

        // Simulate S3/R2 returning 404 NoSuchKey on a repeat delete; deletion must stay idempotent
        server.ReturnNotFoundOnDeleteWhenMissing = true;
        Func<Task> repeatDelete = () => storage.DeleteAsync(key);
        await repeatDelete.Should().NotThrowAsync();
    }

    [Fact]
    public async Task CloudflareR2MediaStorage_SupportsNonSeekableStreamAndUnwrapsPayloadTooLarge()
    {
        await using var server = await ControlledS3Server.StartAsync(TestBucket);
        var (client, storage) = CreateStorageForServer(server);
        using var _ = client;
        using var __ = storage;

        const string key = "venues/00112233445566778899aabbccddeeff/nonseekable.webp";
        var payload = Encoding.UTF8.GetBytes("RIFF1234WEBP-payload-bytes");

        await using (var nonSeekable = new NonSeekableReadStream(payload))
        {
            await storage.SaveAsync(key, nonSeekable, "image/webp", contentLength: null);
        }

        server.Objects.Should().ContainKey(key);
        server.Objects[key].Bytes.Should().Equal(payload);
        server.Objects[key].ContentType.Should().Be("image/webp");

        var tooLargePrefix = CreateValidPng();
        var oversizedBody = new byte[128];
        await using var oversizedStream = new PrefixedBoundedStream(
            tooLargePrefix,
            tooLargePrefix.Length,
            new MemoryStream(oversizedBody),
            maxAllowedBytes: 64);

        Func<Task> oversizedSave = () => storage.SaveAsync(
            "venues/00112233445566778899aabbccddeeff/oversized.png",
            oversizedStream,
            "image/png",
            tooLargePrefix.LongLength + oversizedBody.LongLength);

        await oversizedSave.Should().ThrowAsync<MediaPayloadTooLargeException>();
        server.Objects.Should().NotContainKey("venues/00112233445566778899aabbccddeeff/oversized.png");
    }

    [Fact]
    public async Task CloudflareR2MediaStorage_RejectsUnsafeKeysAndRespectsCancellationBeforeCallingS3()
    {
        await using var server = await ControlledS3Server.StartAsync(TestBucket);
        var (client, storage) = CreateStorageForServer(server);
        using var _ = client;
        using var __ = storage;

        foreach (var badKey in new[] { "", "../secret.png", "venues\\bad.png", "c:bad.png", "/leading.png", "venues/a b.png" })
        {
            Func<Task> badSave = () => storage.SaveAsync(badKey, new MemoryStream([1, 2, 3]), "image/png", 3);
            Func<Task> badRead = () => storage.OpenReadAsync(badKey);
            Func<Task> badDelete = () => storage.DeleteAsync(badKey);

            await badSave.Should().ThrowAsync<ArgumentException>();
            await badRead.Should().ThrowAsync<ArgumentException>();
            await badDelete.Should().ThrowAsync<ArgumentException>();
        }

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Func<Task> cancelledSave = () => storage.SaveAsync("venues/v1/a.png", new MemoryStream([1, 2, 3]), "image/png", 3, cts.Token);
        Func<Task> cancelledRead = () => storage.OpenReadAsync("venues/v1/a.png", cts.Token);
        Func<Task> cancelledDelete = () => storage.DeleteAsync("venues/v1/a.png", cts.Token);

        await cancelledSave.Should().ThrowAsync<OperationCanceledException>();
        await cancelledRead.Should().ThrowAsync<OperationCanceledException>();
        await cancelledDelete.Should().ThrowAsync<OperationCanceledException>();

        server.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task CloudflareR2MediaStorage_PropagatesTransientS3ErrorsOnUploadAndDelete()
    {
        await using var server = await ControlledS3Server.StartAsync(TestBucket);
        var (client, storage) = CreateStorageForServer(server);
        using var _ = client;
        using var __ = storage;

        const string key = "venues/v1/outage.png";
        server.PutStatusOverride = _ => HttpStatusCode.ServiceUnavailable;

        Func<Task> failedUpload = () => storage.SaveAsync(key, new MemoryStream(CreateValidPng()), "image/png", 33);
        var uploadEx = await failedUpload.Should().ThrowAsync<AmazonS3Exception>();
        uploadEx.Which.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        server.Objects.Should().NotContainKey(key);

        server.PutStatusOverride = null;
        await storage.SaveAsync(key, new MemoryStream(CreateValidPng()), "image/png", 33);
        server.Objects.Should().ContainKey(key);

        server.DeleteStatusOverride = _ => HttpStatusCode.ServiceUnavailable;
        Func<Task> failedDelete = () => storage.DeleteAsync(key);
        var deleteEx = await failedDelete.Should().ThrowAsync<AmazonS3Exception>();
        deleteEx.Which.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        server.Objects.Should().ContainKey(key);
    }

    [Fact]
    public async Task CloudflareR2MediaStorage_HttpsEndpoint_StreamsNonSeekablePayloadWithUnsignedPayloadHeader()
    {
        var captured = new List<(HttpMethod Method, Uri? Uri, string? Auth, string? Sha256, string? MetaKey, string? ContentType, long? ContentLength, byte[] Body)>();
        var handler = new RecordingHttpMessageHandler(async (request, ct) =>
        {
            var body = request.Content is not null
                ? await request.Content.ReadAsByteArrayAsync(ct)
                : [];
            request.Headers.TryGetValues("Authorization", out var authValues);
            request.Headers.TryGetValues("x-amz-content-sha256", out var shaValues);
            request.Headers.TryGetValues("x-amz-meta-storage-key", out var metaValues);

            captured.Add((
                request.Method,
                request.RequestUri,
                authValues?.FirstOrDefault(),
                shaValues?.FirstOrDefault(),
                metaValues?.FirstOrDefault(),
                request.Content?.Headers.ContentType?.MediaType,
                request.Content?.Headers.ContentLength,
                body));

            var resp = new HttpResponseMessage(HttpStatusCode.OK);
            resp.Headers.ETag = new EntityTagHeaderValue($"\"{Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(body))}\"");
            return resp;
        });

        var r2Options = CreateTestR2Options("https://example-account.r2.cloudflarestorage.com");
        var config = CloudflareR2MediaStorage.CreateClientConfig(r2Options.R2);
        config.HttpClientFactory = new DelegatingHttpClientFactory(handler);

        using var client = new AmazonS3Client(
            new BasicAWSCredentials(r2Options.R2.AccessKeyId, r2Options.R2.SecretAccessKey),
            config);
        using var storage = new CloudflareR2MediaStorage(
            client,
            Options.Create(r2Options),
            NullLogger<CloudflareR2MediaStorage>.Instance,
            ownsClient: false);

        const string key = "venues/00112233445566778899aabbccddeeff/https-stream.png";
        var payload = CreateValidPng(64, 64);

        await using (var nonSeekable = new NonSeekableReadStream(payload))
        {
            await storage.SaveAsync(key, nonSeekable, "image/png", payload.LongLength);
        }

        captured.Should().ContainSingle();
        var req = captured[0];
        req.Method.Should().Be(HttpMethod.Put);
        req.Uri?.Scheme.Should().Be(Uri.UriSchemeHttps);
        req.Uri?.AbsolutePath.Should().Be($"/{TestBucket}/{key}");
        req.Auth.Should().StartWith("AWS4-HMAC-SHA256").And.Contain("/auto/s3/aws4_request");
        req.Sha256.Should().Be("UNSIGNED-PAYLOAD");
        req.MetaKey.Should().Be(key);
        req.ContentType.Should().Be("image/png");
        req.ContentLength.Should().Be(payload.LongLength);
        req.Body.Should().Equal(payload);
    }

    private sealed class RecordingHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> onSend) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            onSend(request, cancellationToken);
    }

    private sealed class DelegatingHttpClientFactory(HttpMessageHandler handler) : Amazon.Runtime.HttpClientFactory
    {
        public override HttpClient CreateHttpClient(IClientConfig clientConfig) =>
            new(handler, disposeHandler: false);
    }

    internal static byte[] CreateValidPng(int width = 120, int height = 80)
    {
        var bytes = new byte[33];
        byte[] sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        sig.CopyTo(bytes, 0);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(8, 4), 13);
        bytes[12] = (byte)'I';
        bytes[13] = (byte)'H';
        bytes[14] = (byte)'D';
        bytes[15] = (byte)'R';
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20, 4), height);
        bytes[24] = 8;
        bytes[25] = 2;
        return bytes;
    }

    internal sealed class NonSeekableReadStream : Stream
    {
        private readonly byte[] _data;
        private int _position;

        public NonSeekableReadStream(byte[] data) => _data = data;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            var remaining = _data.Length - _position;
            if (remaining <= 0)
            {
                return 0;
            }

            var toCopy = Math.Min(count, remaining);
            Array.Copy(_data, _position, buffer, offset, toCopy);
            _position += toCopy;
            return toCopy;
        }
    }

    internal sealed class ControlledS3Server : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly string _expectedBucket;
        private readonly ConcurrentQueue<RecordedS3Request> _requests = new();

        public Uri BaseUri { get; }
        public ConcurrentDictionary<string, StoredS3Object> Objects { get; } = new(StringComparer.Ordinal);
        public IReadOnlyCollection<RecordedS3Request> Requests => _requests.ToArray();
        public bool ReturnNotFoundOnDeleteWhenMissing { get; set; }
        public Func<string, HttpStatusCode?>? PutStatusOverride { get; set; }
        public Func<string, HttpStatusCode?>? GetStatusOverride { get; set; }
        public Func<string, HttpStatusCode?>? DeleteStatusOverride { get; set; }

        private ControlledS3Server(WebApplication app, string expectedBucket, Uri baseUri)
        {
            _app = app;
            _expectedBucket = expectedBucket;
            BaseUri = baseUri;
        }

        public static async Task<ControlledS3Server> StartAsync(string expectedBucket)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = Environments.Production
            });
            builder.WebHost.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));

            var app = builder.Build();
            ControlledS3Server? holder = null;

            app.Map("/{bucket}/{**objectKey}", async (HttpContext ctx, string bucket, string objectKey) =>
            {
                await holder!.HandleRequestAsync(ctx, bucket, objectKey);
            });

            await app.StartAsync();
            var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
            var address = addresses!.Addresses.First();

            holder = new ControlledS3Server(app, expectedBucket, new Uri(address));
            return holder;
        }

        private async Task HandleRequestAsync(HttpContext ctx, string bucket, string objectKey)
        {
            var authHeader = ctx.Request.Headers.Authorization.FirstOrDefault();
            var contentType = ctx.Request.ContentType ?? "application/octet-stream";
            var metadataStorageKey = ctx.Request.Headers["x-amz-meta-storage-key"].FirstOrDefault();

            _requests.Enqueue(new RecordedS3Request(
                ctx.Request.Method,
                ctx.Request.Path.Value ?? string.Empty,
                contentType,
                authHeader,
                metadataStorageKey));

            if (!string.Equals(bucket, _expectedBucket, StringComparison.Ordinal))
            {
                await WriteS3ErrorAsync(ctx, HttpStatusCode.NotFound, "NoSuchBucket", "The specified bucket does not exist.");
                return;
            }

            if (HttpMethods.IsPut(ctx.Request.Method))
            {
                var statusOverride = PutStatusOverride?.Invoke(objectKey);
                if (statusOverride.HasValue)
                {
                    await WriteS3ErrorAsync(ctx, statusOverride.Value, "ServiceUnavailable", "Simulated S3 upload outage.");
                    return;
                }

                using var ms = new MemoryStream();
                await ctx.Request.Body.CopyToAsync(ms, ctx.RequestAborted);
                var bytes = ms.ToArray();
                var etag = $"\"{Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(bytes))}\"";
                Objects[objectKey] = new StoredS3Object(bytes, contentType, metadataStorageKey, etag);
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.Headers.ETag = etag;
                return;
            }

            if (HttpMethods.IsGet(ctx.Request.Method))
            {
                var statusOverride = GetStatusOverride?.Invoke(objectKey);
                if (statusOverride.HasValue)
                {
                    await WriteS3ErrorAsync(ctx, statusOverride.Value, "InternalError", "Simulated S3 read outage.");
                    return;
                }

                if (!Objects.TryGetValue(objectKey, out var obj))
                {
                    await WriteS3ErrorAsync(ctx, HttpStatusCode.NotFound, "NoSuchKey", "The specified key does not exist.");
                    return;
                }

                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = obj.ContentType;
                ctx.Response.ContentLength = obj.Bytes.LongLength;
                ctx.Response.Headers.ETag = obj.ETag;
                await ctx.Response.Body.WriteAsync(obj.Bytes, ctx.RequestAborted);
                return;
            }

            if (HttpMethods.IsDelete(ctx.Request.Method))
            {
                var statusOverride = DeleteStatusOverride?.Invoke(objectKey);
                if (statusOverride.HasValue)
                {
                    await WriteS3ErrorAsync(ctx, statusOverride.Value, "ServiceUnavailable", "Simulated S3 delete outage.");
                    return;
                }

                if (!Objects.TryRemove(objectKey, out _) && ReturnNotFoundOnDeleteWhenMissing)
                {
                    await WriteS3ErrorAsync(ctx, HttpStatusCode.NotFound, "NoSuchKey", "The specified key does not exist.");
                    return;
                }

                ctx.Response.StatusCode = StatusCodes.Status204NoContent;
                return;
            }

            await WriteS3ErrorAsync(ctx, HttpStatusCode.MethodNotAllowed, "MethodNotAllowed", "Unsupported S3 verb.");
        }

        private static async Task WriteS3ErrorAsync(
            HttpContext ctx,
            HttpStatusCode statusCode,
            string errorCode,
            string message)
        {
            ctx.Response.StatusCode = (int)statusCode;
            ctx.Response.ContentType = "application/xml";
            var xml =
                $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><Error><Code>{SecurityElement.Escape(errorCode)}</Code><Message>{SecurityElement.Escape(message)}</Message></Error>";
            await ctx.Response.WriteAsync(xml, ctx.RequestAborted);
        }

        public async ValueTask DisposeAsync()
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    internal sealed record StoredS3Object(byte[] Bytes, string ContentType, string? MetadataStorageKey, string ETag);

    internal sealed record RecordedS3Request(
        string Method,
        string Path,
        string ContentType,
        string? Authorization,
        string? MetadataStorageKey);
}

public class CloudflareR2IntegrationTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;

    public CloudflareR2IntegrationTests(TestWebApplicationFactory factory)
    {
        _factory = factory;
        TestDatabaseHelper.EnsureMigrated();
    }

    [Fact]
    public void HostDi_SelectsLocalByDefaultAndCloudflareR2WhenConfigured_AndValidatesAtStartup()
    {
        using (var localFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["VenueMediaStorage:Provider"] = MediaStorageOptions.LocalProvider,
                    ["VenueMediaStorage:RootPath"] = "storage/venue-media"
                });
            });
        }))
        {
            using var scope = localFactory.Services.CreateScope();
            var resolved = scope.ServiceProvider.GetRequiredService<IMediaStorage>();
            resolved.Should().BeOfType<LocalFileMediaStorage>();
        }

        using (var r2Factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["VenueMediaStorage:Provider"] = MediaStorageOptions.CloudflareR2Provider,
                    ["VenueMediaStorage:R2:Endpoint"] = "https://example-account.r2.cloudflarestorage.com",
                    ["VenueMediaStorage:R2:BucketName"] = "campusvenue-media",
                    ["VenueMediaStorage:R2:Region"] = "auto",
                    ["VenueMediaStorage:R2:AccessKeyId"] = "test-access-key",
                    ["VenueMediaStorage:R2:SecretAccessKey"] = "test-secret-key"
                });
            });
        }))
        {
            using var scope = r2Factory.Services.CreateScope();
            var resolved = scope.ServiceProvider.GetRequiredService<IMediaStorage>();
            resolved.Should().BeOfType<CloudflareR2MediaStorage>();
        }

        using var invalidR2Factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["VenueMediaStorage:Provider"] = MediaStorageOptions.CloudflareR2Provider,
                    ["VenueMediaStorage:R2:Endpoint"] = "http://not-https.r2.cloudflarestorage.com",
                    ["VenueMediaStorage:R2:BucketName"] = "",
                    ["VenueMediaStorage:R2:Region"] = "",
                    ["VenueMediaStorage:R2:AccessKeyId"] = "",
                    ["VenueMediaStorage:R2:SecretAccessKey"] = ""
                });
            });
        });

        Action startInvalidHost = () => _ = invalidR2Factory.Services;
        startInvalidHost.Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public async Task VenueMediaEndpoints_WithCloudflareR2Provider_UploadsStreamsAndHandlesOutboxRetryAndRollback()
    {
        await using var server = await CloudflareR2MediaStorageTests.ControlledS3Server.StartAsync(CloudflareR2MediaStorageTests.TestBucket);
        var (s3Client, r2Storage) = CloudflareR2MediaStorageTests.CreateStorageForServer(server);
        using var _ = s3Client;
        using var __ = r2Storage;

        using var r2AppFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                var existing = services.Where(d => d.ServiceType == typeof(IMediaStorage)).ToList();
                foreach (var descriptor in existing)
                {
                    services.Remove(descriptor);
                }

                services.AddSingleton<IMediaStorage>(r2Storage);
            });
        });

        var uniqueSuffix = Guid.NewGuid().ToString("N")[..8];
        var adminEmail = $"r2-admin-{uniqueSuffix}@campus.internal";
        var studentEmail = $"r2-student-{uniqueSuffix}@campus.internal";
        const string password = "StrongPassword!123";

        var adminClient = await CreateAdminWithMfaClientAsync(r2AppFactory, adminEmail, password);
        var studentClient = await CreateAuthenticatedClientAsync(r2AppFactory, studentEmail, password, CampusRoles.Participant);
        var venue = await CreateVenueAsync(adminClient);

        // 1. Upload Draft photograph via API -> persisted in controlled S3 server with image/png and safe random key
        var pngBytes = CloudflareR2MediaStorageTests.CreateValidPng(160, 120);
        var uploadResp = await SendMultipartWithCsrfAsync(
            adminClient,
            HttpMethod.Post,
            $"/api/venues/{venue.Id}/media",
            files: [("files", "../../../spoofed-name.png", "application/octet-stream", pngBytes)],
            fields: new Dictionary<string, string>
            {
                ["caption"] = "Main Stage Perspective",
                ["altText"] = "Wide stage view of the main auditorium.",
                ["category"] = "Stage",
                ["publicationStatus"] = "Draft"
            });

        uploadResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await uploadResp.Content.ReadFromJsonAsync<List<VenueMediaDto>>();
        created.Should().NotBeNull().And.HaveCount(1);
        var photo = created![0];

        server.Objects.Should().HaveCount(1);
        var objectKey = server.Objects.Keys.Single();
        objectKey.Should().StartWith($"venues/{venue.Id:N}/");
        objectKey.Should().EndWith(".png");
        objectKey.Should().NotContain("spoofed-name");
        server.Objects[objectKey].ContentType.Should().Be("image/png");
        server.Objects[objectKey].Bytes.Should().Equal(pngBytes);

        // Unauthorized participant cannot stream Draft photo; authorized admin streams exact bytes with nosniff
        var forbiddenRead = await studentClient.GetAsync($"/api/venues/{venue.Id}/media/{photo.Id}/content");
        forbiddenRead.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var adminRead = await adminClient.GetAsync($"/api/venues/{venue.Id}/media/{photo.Id}/content");
        adminRead.StatusCode.Should().Be(HttpStatusCode.OK);
        adminRead.Content.Headers.ContentType?.MediaType.Should().Be("image/png");
        adminRead.Headers.TryGetValues("X-Content-Type-Options", out var noSniffValues).Should().BeTrue();
        noSniffValues.Should().Contain("nosniff");
        (await adminRead.Content.ReadAsByteArrayAsync()).Should().Equal(pngBytes);

        // 2. Multi-file upload where 2nd R2 PUT (and all AWS SDK retries) fails -> API returns 500 and rollback removes the 1st uploaded S3 object
        var putCallCount = 0;
        server.PutStatusOverride = _ => Interlocked.Increment(ref putCallCount) >= 2
            ? HttpStatusCode.ServiceUnavailable
            : null;

        var failedBatchResp = await SendMultipartWithCsrfAsync(
            adminClient,
            HttpMethod.Post,
            $"/api/venues/{venue.Id}/media",
            files:
            [
                ("files", "first.png", "image/png", CloudflareR2MediaStorageTests.CreateValidPng(100, 100)),
                ("files", "second.png", "image/png", CloudflareR2MediaStorageTests.CreateValidPng(100, 100))
            ]);

        failedBatchResp.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        server.PutStatusOverride = null;
        server.Objects.Should().HaveCount(1).And.ContainKey(objectKey);

        using (var dbScope = r2AppFactory.Services.CreateScope())
        {
            var db = dbScope.ServiceProvider.GetRequiredService<CampusVenueDbContext>();
            var mediaCount = await db.VenueMedia.CountAsync(m => m.VenueId == venue.Id);
            mediaCount.Should().Be(1);
        }

        // 3. Delete during R2 outage -> PendingMediaDeletion remains queued; never marked deleted before R2 succeeds
        server.DeleteStatusOverride = _ => HttpStatusCode.ServiceUnavailable;
        var deleteResp = await SendWithCsrfAsync(adminClient, HttpMethod.Delete, $"/api/venues/{venue.Id}/media/{photo.Id}");
        deleteResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        server.Objects.Should().ContainKey(objectKey);

        using (var dbScope = r2AppFactory.Services.CreateScope())
        {
            var db = dbScope.ServiceProvider.GetRequiredService<CampusVenueDbContext>();
            var pending = await db.PendingMediaDeletions.SingleOrDefaultAsync(p => p.StorageKey == objectKey);
            pending.Should().NotBeNull();
            pending!.AttemptCount.Should().BeGreaterThanOrEqualTo(1);
            pending.LastError.Should().NotBeNullOrWhiteSpace();
        }

        // Restore R2 health and trigger admin retry endpoint -> R2 object deleted and outbox entry cleared
        server.DeleteStatusOverride = null;
        var retryResp = await SendWithCsrfAsync(adminClient, HttpMethod.Post, "/api/media/pending-deletions/retry");
        retryResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var retrySummary = await retryResp.Content.ReadFromJsonAsync<RetryPendingDeletionsResponse>();
        retrySummary.Should().NotBeNull();
        retrySummary!.SucceededCount.Should().BeGreaterThanOrEqualTo(1);
        server.Objects.Should().NotContainKey(objectKey);

        using (var dbScope = r2AppFactory.Services.CreateScope())
        {
            var db = dbScope.ServiceProvider.GetRequiredService<CampusVenueDbContext>();
            var remaining = await db.PendingMediaDeletions.AnyAsync(p => p.StorageKey == objectKey);
            remaining.Should().BeFalse();
        }
    }

    [Fact]
    public async Task VenueMediaEndpoints_WithCloudflareR2Provider_SetsContentLengthAndHandlesRangeGracefully()
    {
        await using var server = await CloudflareR2MediaStorageTests.ControlledS3Server.StartAsync(CloudflareR2MediaStorageTests.TestBucket);
        var (s3Client, r2Storage) = CloudflareR2MediaStorageTests.CreateStorageForServer(server);
        using var _ = s3Client;
        using var __ = r2Storage;

        using var r2AppFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                var existing = services.Where(d => d.ServiceType == typeof(IMediaStorage)).ToList();
                foreach (var descriptor in existing)
                {
                    services.Remove(descriptor);
                }

                services.AddSingleton<IMediaStorage>(r2Storage);
            });
        });

        var uniqueSuffix = Guid.NewGuid().ToString("N")[..8];
        var adminClient = await CreateAdminWithMfaClientAsync(
            r2AppFactory,
            $"r2-range-{uniqueSuffix}@campus.internal",
            "StrongPassword!123");
        var venue = await CreateVenueAsync(adminClient);
        var pngBytes = CloudflareR2MediaStorageTests.CreateValidPng(160, 120);

        var uploadResp = await SendMultipartWithCsrfAsync(
            adminClient,
            HttpMethod.Post,
            $"/api/venues/{venue.Id}/media",
            files: [("files", "r2-range.png", "image/png", pngBytes)]);
        uploadResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var photo = (await uploadResp.Content.ReadFromJsonAsync<List<VenueMediaDto>>())![0];

        var fullResp = await adminClient.GetAsync(photo.ContentUrl);
        fullResp.StatusCode.Should().Be(HttpStatusCode.OK);
        fullResp.Content.Headers.ContentLength.Should().Be(pngBytes.LongLength);
        (await fullResp.Content.ReadAsByteArrayAsync()).Should().Equal(pngBytes);

        // Non-seekable R2 stream safely falls back to 200 OK full stream when Range header is sent
        var rangeReq = new HttpRequestMessage(HttpMethod.Get, photo.ContentUrl);
        rangeReq.Headers.Range = new RangeHeaderValue(0, 9);
        var rangeResp = await adminClient.SendAsync(rangeReq);
        rangeResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await rangeResp.Content.ReadAsByteArrayAsync()).Should().Equal(pngBytes);
    }

    private static async Task<string> GetAntiforgeryTokenAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/auth/antiforgery");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = await response.Content.ReadFromJsonAsync<AntiforgeryTokenResponse>();
        data.Should().NotBeNull();
        return data!.RequestToken;
    }

    private static async Task<HttpResponseMessage> SendWithCsrfAsync(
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

    private static async Task<HttpResponseMessage> SendMultipartWithCsrfAsync(
        HttpClient client,
        HttpMethod method,
        string url,
        (string FieldName, string FileName, string ContentType, byte[] Bytes)[] files,
        Dictionary<string, string>? fields = null)
    {
        var csrf = await GetAntiforgeryTokenAsync(client);
        using var form = new MultipartFormDataContent();
        if (fields != null)
        {
            foreach (var (key, value) in fields)
            {
                form.Add(new StringContent(value), key);
            }
        }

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

    private static async Task<ApplicationUser> EnsureUserWithRoleAsync(
        WebApplicationFactory<Program> factory,
        string email,
        string password,
        string role)
    {
        using var scope = factory.Services.CreateScope();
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
        if (user == null)
        {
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
        }
        else
        {
            user.EmailConfirmed = true;
            await userManager.UpdateAsync(user);
        }

        if (!await userManager.IsInRoleAsync(user, role))
        {
            (await userManager.AddToRoleAsync(user, role)).Succeeded.Should().BeTrue();
        }

        return user;
    }

    private static async Task<HttpClient> CreateAuthenticatedClientAsync(
        WebApplicationFactory<Program> factory,
        string email,
        string password,
        string role)
    {
        await EnsureUserWithRoleAsync(factory, email, password, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        var loginResp = await SendWithCsrfAsync(client, HttpMethod.Post, "/api/auth/login", new LoginRequest(email, password));
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        return client;
    }

    private static async Task<HttpClient> CreateAdminWithMfaClientAsync(
        WebApplicationFactory<Program> factory,
        string email,
        string password)
    {
        var user = await EnsureUserWithRoleAsync(factory, email, password, CampusRoles.UniversityAdmin);

        var setupClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        (await SendWithCsrfAsync(setupClient, HttpMethod.Post, "/api/auth/login", new LoginRequest(email, password)))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await setupClient.GetAsync("/api/auth/2fa/setup")).StatusCode.Should().Be(HttpStatusCode.OK);

        var code1 = await GenerateTotpCodeAsync(factory, user.Id);
        (await SendWithCsrfAsync(setupClient, HttpMethod.Post, "/api/auth/2fa/enable", new EnableTwoFactorRequest(password, code1)))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var mfaClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        (await SendWithCsrfAsync(mfaClient, HttpMethod.Post, "/api/auth/login", new LoginRequest(email, password)))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var code2 = await GenerateTotpCodeAsync(factory, user.Id);
        (await SendWithCsrfAsync(mfaClient, HttpMethod.Post, "/api/auth/2fa/challenge", new TwoFactorChallengeRequest(code2)))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        return mfaClient;
    }

    private static async Task<string> GenerateTotpCodeAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByIdAsync(userId.ToString());
        var secret = await userManager.GetAuthenticatorKeyAsync(user!);
        secret.Should().NotBeNullOrWhiteSpace();

        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var keyBytes = new List<byte>();
        var buffer = 0;
        var bitsLeft = 0;
        foreach (var ch in secret!.Trim().TrimEnd('=').ToUpperInvariant())
        {
            var val = alphabet.IndexOf(ch);
            if (val < 0) continue;
            buffer = (buffer << 5) | val;
            bitsLeft += 5;
            if (bitsLeft >= 8)
            {
                keyBytes.Add((byte)(buffer >> (bitsLeft - 8)));
                bitsLeft -= 8;
            }
        }

        var timeStep = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;
        var timeBytes = BitConverter.GetBytes(IPAddress.HostToNetworkOrder(timeStep));
        using var hmac = new System.Security.Cryptography.HMACSHA1(keyBytes.ToArray());
        var hash = hmac.ComputeHash(timeBytes);
        var offset = hash[^1] & 0x0F;
        var code = ((hash[offset] & 0x7F) << 24)
                 | ((hash[offset + 1] & 0xFF) << 16)
                 | ((hash[offset + 2] & 0xFF) << 8)
                 | (hash[offset + 3] & 0xFF);
        return (code % 1_000_000).ToString("D6");
    }

    private static async Task<VenueDto> CreateVenueAsync(HttpClient adminClient)
    {
        var code = $"R2V-{Guid.NewGuid():N}"[..12].ToUpperInvariant();
        var resp = await SendWithCsrfAsync(adminClient, HttpMethod.Post, "/api/venues", new CreateVenueRequest(
            $"R2 Test Hall {code}",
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
            false));
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var venue = await resp.Content.ReadFromJsonAsync<VenueDto>();
        venue.Should().NotBeNull();
        return venue!;
    }
}
