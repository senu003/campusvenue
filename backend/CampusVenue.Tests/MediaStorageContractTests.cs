using System.Text;
using CampusVenue.Api.Infrastructure.Storage;
using FluentAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace CampusVenue.Tests;

public class MediaStorageContractTests
{
    private static LocalFileMediaStorage CreateLocalStorage(string rootPath)
    {
        return new LocalFileMediaStorage(
            Options.Create(new MediaStorageOptions { RootPath = rootPath }),
            new TestHostEnvironment(rootPath),
            NullLogger<LocalFileMediaStorage>.Instance);
    }

    [Fact]
    public async Task LocalFileMediaStorage_SatisfiesSaveOpenReadAndIdempotentDeleteContract()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cv_contract_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            IMediaStorage storage = CreateLocalStorage(tempDir);
            const string key = "venues/abc123/sample-photo.png";
            var payload = Encoding.UTF8.GetBytes("sample-binary-image-bytes");

            await using (var input = new MemoryStream(payload))
            {
                await storage.SaveAsync(key, input, "image/png", payload.LongLength);
            }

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
            (await storage.OpenReadAsync(key)).Should().BeNull();

            // Idempotent repeat deletion must not throw
            Func<Task> repeatDelete = () => storage.DeleteAsync(key);
            await repeatDelete.Should().NotThrowAsync();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task LocalFileMediaStorage_RespectsCancellationAndCleansUpAbortedStreamWrites()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cv_contract_cancel_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            IMediaStorage storage = CreateLocalStorage(tempDir);
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            Func<Task> cancelledSave = () => storage.SaveAsync("venues/v1/a.png", new MemoryStream([1, 2, 3]), "image/png", 3, cts.Token);
            Func<Task> cancelledRead = () => storage.OpenReadAsync("venues/v1/a.png", cts.Token);
            Func<Task> cancelledDelete = () => storage.DeleteAsync("venues/v1/a.png", cts.Token);

            await cancelledSave.Should().ThrowAsync<OperationCanceledException>();
            await cancelledRead.Should().ThrowAsync<OperationCanceledException>();
            await cancelledDelete.Should().ThrowAsync<OperationCanceledException>();

            // Failing stream during SaveAsync must leave zero temp or final files
            await using var failingStream = new FailingMidReadStream();
            Func<Task> failedSave = () => storage.SaveAsync("venues/v1/broken.png", failingStream, "image/png", null);
            await failedSave.Should().ThrowAsync<IOException>();

            Directory.GetFiles(tempDir, "*", SearchOption.AllDirectories).Should().BeEmpty();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void MediaStorageOptionsValidator_EnforcesProviderAndR2StartupRules()
    {
        var validator = new MediaStorageOptionsValidator();

        validator.Validate(null, new MediaStorageOptions
        {
            Provider = MediaStorageOptions.LocalProvider,
            RootPath = "storage/venue-media"
        }).Succeeded.Should().BeTrue();

        var invalidProvider = validator.Validate(null, new MediaStorageOptions
        {
            Provider = "UnknownProvider"
        });
        invalidProvider.Failed.Should().BeTrue();

        var missingR2 = validator.Validate(null, new MediaStorageOptions
        {
            Provider = MediaStorageOptions.CloudflareR2Provider,
            R2 = new CloudflareR2Options
            {
                Endpoint = "http://insecure.r2.cloudflarestorage.com",
                BucketName = "",
                Region = "",
                AccessKeyId = "",
                SecretAccessKey = ""
            }
        });
        missingR2.Failed.Should().BeTrue();
        missingR2.Failures.Should().HaveCount(5);

        var validR2 = validator.Validate(null, new MediaStorageOptions
        {
            Provider = "  CloudflareR2  ",
            R2 = new CloudflareR2Options
            {
                Endpoint = "  https://example-account.r2.cloudflarestorage.com  ",
                BucketName = "campusvenue-media",
                Region = "auto",
                AccessKeyId = "test-access-key",
                SecretAccessKey = "test-secret-key"
            }
        });
        validR2.Succeeded.Should().BeTrue();
    }

    [Fact]
    public async Task LocalFileMediaStorage_ValidatesContentArgumentsMatchingR2Contract()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cv_contract_args_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            IMediaStorage storage = CreateLocalStorage(tempDir);
            const string key = "venues/v1/valid.png";

            Func<Task> nullContent = () => storage.SaveAsync(key, null!, "image/png", 3);
            Func<Task> emptyContentType = () => storage.SaveAsync(key, new MemoryStream([1, 2, 3]), "   ", 3);
            Func<Task> negativeLength = () => storage.SaveAsync(key, new MemoryStream([1, 2, 3]), "image/png", -1);

            await nullContent.Should().ThrowAsync<ArgumentNullException>();
            await emptyContentType.Should().ThrowAsync<ArgumentException>();
            await negativeLength.Should().ThrowAsync<ArgumentOutOfRangeException>();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("../secret.png")]
    [InlineData("venues/../secret.png")]
    [InlineData("venues/./secret.png")]
    [InlineData("/venues/leading.png")]
    [InlineData("venues/trailing/")]
    [InlineData("venues\\backslash.png")]
    [InlineData("venues:colon.png")]
    [InlineData("venues/file\0name.png")]
    [InlineData("venues/with space.png")]
    public void MediaStorageKeyValidator_RejectsUnsafeOrMalformedKeys(string invalidKey)
    {
        Action act = () => MediaStorageKeyValidator.ValidateAndSplitSegments(invalidKey);
        act.Should().Throw<ArgumentException>();
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public TestHostEnvironment(string contentRootPath)
        {
            ContentRootPath = contentRootPath;
            ContentRootFileProvider = new NullFileProvider();
        }

        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "CampusVenue.Tests";
        public string ContentRootPath { get; set; }
        public IFileProvider ContentRootFileProvider { get; set; }
    }

    private sealed class FailingMidReadStream : Stream
    {
        private bool _firstReadDone;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (!_firstReadDone)
            {
                _firstReadDone = true;
                buffer[offset] = 0x42;
                return 1;
            }
            throw new IOException("Simulated stream read interruption.");
        }
    }
}
