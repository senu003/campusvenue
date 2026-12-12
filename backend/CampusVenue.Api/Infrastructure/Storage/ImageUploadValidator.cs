using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace CampusVenue.Api.Infrastructure.Storage;

internal sealed class MediaPayloadTooLargeException : IOException
{
    public MediaPayloadTooLargeException(string message) : base(message) { }
}

internal sealed class PrefixedBoundedStream : Stream
{
    private readonly byte[] _prefix;
    private readonly int _prefixLength;
    private readonly Stream _inner;
    private readonly long _maxAllowedBytes;
    private int _prefixOffset;

    public long TotalBytesRead { get; private set; }

    public PrefixedBoundedStream(byte[] prefix, int prefixLength, Stream inner, long maxAllowedBytes)
    {
        _prefix = prefix;
        _prefixLength = prefixLength;
        _inner = inner;
        _maxAllowedBytes = maxAllowedBytes;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => TotalBytesRead;
        set => throw new NotSupportedException();
    }

    public override void Flush() => throw new NotSupportedException();

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (_prefixOffset < _prefixLength)
        {
            var toCopy = Math.Min(count, _prefixLength - _prefixOffset);
            Buffer.BlockCopy(_prefix, _prefixOffset, buffer, offset, toCopy);
            _prefixOffset += toCopy;
            AdvanceAndEnforceLimit(toCopy);
            return toCopy;
        }

        var read = _inner.Read(buffer, offset, count);
        if (read > 0)
        {
            AdvanceAndEnforceLimit(read);
        }
        return read;
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_prefixOffset < _prefixLength)
        {
            var toCopy = Math.Min(buffer.Length, _prefixLength - _prefixOffset);
            _prefix.AsMemory(_prefixOffset, toCopy).CopyTo(buffer);
            _prefixOffset += toCopy;
            AdvanceAndEnforceLimit(toCopy);
            return toCopy;
        }

        var read = await _inner.ReadAsync(buffer, cancellationToken);
        if (read > 0)
        {
            AdvanceAndEnforceLimit(read);
        }
        return read;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _inner.Dispose();
        }
        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        await _inner.DisposeAsync();
        await base.DisposeAsync();
    }

    private void AdvanceAndEnforceLimit(int bytesRead)
    {
        TotalBytesRead += bytesRead;
        if (TotalBytesRead > _maxAllowedBytes)
        {
            throw new MediaPayloadTooLargeException(
                $"File exceeds the maximum allowed size of {_maxAllowedBytes} bytes.");
        }
    }
}

internal sealed class ValidatedImageUpload : IAsyncDisposable
{
    public string SanitizedOriginalFileName { get; }
    public string StorageKey { get; }
    public string DetectedContentType { get; }
    public long DeclaredLength { get; }
    public int Width { get; }
    public int Height { get; }
    public PrefixedBoundedStream ContentStream { get; }

    public ValidatedImageUpload(
        string sanitizedOriginalFileName,
        string storageKey,
        string detectedContentType,
        long declaredLength,
        int width,
        int height,
        PrefixedBoundedStream contentStream)
    {
        SanitizedOriginalFileName = sanitizedOriginalFileName;
        StorageKey = storageKey;
        DetectedContentType = detectedContentType;
        DeclaredLength = declaredLength;
        Width = width;
        Height = height;
        ContentStream = contentStream;
    }

    public ValueTask DisposeAsync() => ContentStream.DisposeAsync();
}

/// <summary>
/// Shared streaming image signature, dimension, and size validator used across media-enabled modules.
/// </summary>
internal static class ImageUploadValidator
{
    private const int InitialHeaderReadBytes = 65_536;
    private const int MaxHeaderInspectionBytes = 524_288;
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static async Task<(ValidatedImageUpload? Validated, IResult? ErrorResult)> ValidateUploadedImageAsync(
        IFormFile? file,
        string storagePrefix,
        Guid ownerId,
        string defaultFileNamePrefix,
        MediaStorageOptions options,
        CancellationToken cancellationToken)
    {
        if (file == null)
        {
            return (null, Problem(StatusCodes.Status400BadRequest, "Validation Error", "An image file must be provided."));
        }

        if (file.Length == 0)
        {
            return (null, Problem(StatusCodes.Status400BadRequest, "Empty File", "Uploaded file cannot be empty."));
        }

        if (file.Length > options.MaxFileSizeBytes)
        {
            return (null, Problem(
                StatusCodes.Status413PayloadTooLarge,
                "File Too Large",
                $"File exceeds the maximum allowed size of {FormatMegabytes(options.MaxFileSizeBytes)}."));
        }

        Stream? rawStream = null;
        try
        {
            rawStream = file.OpenReadStream();

            var maxPrefixLimit = (int)Math.Min(MaxHeaderInspectionBytes, options.MaxFileSizeBytes + 1);
            var prefixBuffer = new byte[Math.Min(InitialHeaderReadBytes, maxPrefixLimit)];
            var prefixLength = await ReadUpToAsync(rawStream, prefixBuffer, 0, prefixBuffer.Length, cancellationToken);

            if (prefixLength == 0)
            {
                await rawStream.DisposeAsync();
                return (null, Problem(StatusCodes.Status400BadRequest, "Empty File", "Uploaded file cannot be empty."));
            }

            if (prefixLength > options.MaxFileSizeBytes)
            {
                await rawStream.DisposeAsync();
                return (null, Problem(
                    StatusCodes.Status413PayloadTooLarge,
                    "File Too Large",
                    $"File exceeds the maximum allowed size of {FormatMegabytes(options.MaxFileSizeBytes)}."));
            }

            var inspection = InspectImageSignatureAndDimensions(prefixBuffer.AsSpan(0, prefixLength));

            // JPEG files with large EXIF/ICC segments may need additional header bytes before SOF
            if (!inspection.IsValid &&
                inspection.NeedsMoreJpegBytes &&
                prefixLength == prefixBuffer.Length &&
                prefixLength < maxPrefixLimit)
            {
                var expanded = new byte[maxPrefixLimit];
                Buffer.BlockCopy(prefixBuffer, 0, expanded, 0, prefixLength);
                var extraRead = await ReadUpToAsync(rawStream, expanded, prefixLength, expanded.Length - prefixLength, cancellationToken);
                prefixBuffer = expanded;
                prefixLength += extraRead;

                if (prefixLength > options.MaxFileSizeBytes)
                {
                    await rawStream.DisposeAsync();
                    return (null, Problem(
                        StatusCodes.Status413PayloadTooLarge,
                        "File Too Large",
                        $"File exceeds the maximum allowed size of {FormatMegabytes(options.MaxFileSizeBytes)}."));
                }

                inspection = InspectImageSignatureAndDimensions(prefixBuffer.AsSpan(0, prefixLength));
            }

            if (!inspection.IsValid)
            {
                await rawStream.DisposeAsync();
                return (null, Problem(inspection.ErrorStatusCode, inspection.ErrorTitle!, inspection.ErrorDetail!));
            }

            if (inspection.Width < options.MinWidth ||
                inspection.Height < options.MinHeight ||
                inspection.Width > options.MaxWidth ||
                inspection.Height > options.MaxHeight)
            {
                await rawStream.DisposeAsync();
                return (null, Problem(
                    StatusCodes.Status422UnprocessableEntity,
                    "Invalid Image Dimensions",
                    $"Image dimensions ({inspection.Width}x{inspection.Height}) must be between {options.MinWidth}x{options.MinHeight} and {options.MaxWidth}x{options.MaxHeight} pixels."));
            }

            var sanitizedName = SanitizeOriginalFileName(file.FileName, defaultFileNamePrefix, inspection.CanonicalExtension!);
            var storageKey = GenerateStorageKey(storagePrefix, ownerId, inspection.CanonicalExtension!);
            var boundedStream = new PrefixedBoundedStream(prefixBuffer, prefixLength, rawStream, options.MaxFileSizeBytes);

            return (new ValidatedImageUpload(
                sanitizedName,
                storageKey,
                inspection.ContentType!,
                file.Length,
                inspection.Width,
                inspection.Height,
                boundedStream), null);
        }
        catch (OperationCanceledException)
        {
            if (rawStream != null) await rawStream.DisposeAsync();
            throw;
        }
        catch
        {
            if (rawStream != null) await rawStream.DisposeAsync();
            return (null, Problem(StatusCodes.Status400BadRequest, "Unreadable File", "Uploaded file stream could not be read."));
        }
    }

    public static string GenerateStorageKey(string storagePrefix, Guid ownerId, string canonicalExtension)
    {
        var normalizedPrefix = storagePrefix.Trim('/');
        var key = $"{normalizedPrefix}/{ownerId:N}/{Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant()}{canonicalExtension}";
        MediaStorageKeyValidator.ValidateAndSplitSegments(key);
        return key;
    }

    public static string SanitizeOriginalFileName(string? rawFileName, string defaultPrefix, string canonicalExtension)
    {
        var baseName = string.IsNullOrWhiteSpace(rawFileName)
            ? string.Empty
            : Path.GetFileName(rawFileName.Replace('\\', '/').Trim());

        if (string.IsNullOrWhiteSpace(baseName))
        {
            return $"{defaultPrefix}{canonicalExtension}";
        }

        var sb = new StringBuilder(baseName.Length);
        foreach (var ch in baseName)
        {
            if (char.IsControl(ch) || ch is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|')
            {
                continue;
            }
            sb.Append(ch);
        }

        var cleaned = sb.ToString().Trim();
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            return $"{defaultPrefix}{canonicalExtension}";
        }

        if (cleaned.Length > 200)
        {
            cleaned = cleaned[..200];
        }

        return cleaned;
    }

    public static string FormatMegabytes(long bytes)
    {
        var mb = bytes / (1024.0 * 1024.0);
        return $"{mb:0.##} MB";
    }

    private static async Task<int> ReadUpToAsync(
        Stream stream,
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken)
    {
        var total = 0;
        while (total < count)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset + total, count - total), cancellationToken);
            if (read == 0)
            {
                break;
            }
            total += read;
        }
        return total;
    }

    private sealed record InspectionResult(
        bool IsValid,
        string? ContentType,
        string? CanonicalExtension,
        int Width,
        int Height,
        int ErrorStatusCode = 0,
        string? ErrorTitle = null,
        string? ErrorDetail = null,
        bool NeedsMoreJpegBytes = false);

    private static InspectionResult InspectImageSignatureAndDimensions(ReadOnlySpan<byte> data)
    {
        if (data.Length >= PngSignature.Length && data[..PngSignature.Length].SequenceEqual(PngSignature))
        {
            if (data.Length < 24 ||
                data[12] != (byte)'I' ||
                data[13] != (byte)'H' ||
                data[14] != (byte)'D' ||
                data[15] != (byte)'R')
            {
                return new InspectionResult(false, null, null, 0, 0,
                    StatusCodes.Status400BadRequest,
                    "Invalid PNG Image",
                    "The uploaded PNG file header is corrupted or incomplete.");
            }

            var width = BinaryPrimitives.ReadInt32BigEndian(data.Slice(16, 4));
            var height = BinaryPrimitives.ReadInt32BigEndian(data.Slice(20, 4));
            if (width <= 0 || height <= 0)
            {
                return new InspectionResult(false, null, null, 0, 0,
                    StatusCodes.Status400BadRequest,
                    "Invalid PNG Dimensions",
                    "The uploaded PNG file reports invalid image dimensions.");
            }

            return new InspectionResult(true, "image/png", ".png", width, height);
        }

        if (data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
        {
            if (TryParseJpegDimensions(data, out var width, out var height, out var truncatedHeader))
            {
                return new InspectionResult(true, "image/jpeg", ".jpg", width, height);
            }

            return new InspectionResult(false, null, null, 0, 0,
                StatusCodes.Status400BadRequest,
                "Invalid JPEG Image",
                "The uploaded JPEG file is corrupted or missing a valid frame header.",
                NeedsMoreJpegBytes: truncatedHeader);
        }

        if (data.Length >= 12 &&
            data[0] == (byte)'R' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'F' &&
            data[8] == (byte)'W' && data[9] == (byte)'E' && data[10] == (byte)'B' && data[11] == (byte)'P')
        {
            if (TryParseWebpDimensions(data, out var width, out var height))
            {
                return new InspectionResult(true, "image/webp", ".webp", width, height);
            }

            return new InspectionResult(false, null, null, 0, 0,
                StatusCodes.Status400BadRequest,
                "Invalid WebP Image",
                "The uploaded WebP file header is corrupted or unsupported.");
        }

        return new InspectionResult(false, null, null, 0, 0,
            StatusCodes.Status415UnsupportedMediaType,
            "Unsupported Media Type",
            "Unsupported file signature. Only valid JPEG, PNG, and WebP images are permitted.");
    }

    private static bool TryParseJpegDimensions(
        ReadOnlySpan<byte> data,
        out int width,
        out int height,
        out bool truncatedHeader)
    {
        width = 0;
        height = 0;
        truncatedHeader = false;
        var pos = 2;

        while (pos < data.Length)
        {
            if (data[pos] != 0xFF)
            {
                return false;
            }

            while (pos < data.Length && data[pos] == 0xFF)
            {
                pos++;
            }

            if (pos >= data.Length)
            {
                truncatedHeader = true;
                return false;
            }

            var marker = data[pos++];

            if (marker is 0x00 or 0x01 or (>= 0xD0 and <= 0xD7) or 0xD8)
            {
                continue;
            }

            if (marker is 0xD9 or 0xDA)
            {
                return false;
            }

            if (pos + 2 > data.Length)
            {
                truncatedHeader = true;
                return false;
            }

            var segmentLength = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(pos, 2));
            if (segmentLength < 2)
            {
                return false;
            }

            if (pos + segmentLength > data.Length)
            {
                truncatedHeader = true;
                return false;
            }

            var isSofMarker = marker is (>= 0xC0 and <= 0xC3)
                or (>= 0xC5 and <= 0xC7)
                or (>= 0xC9 and <= 0xCB)
                or (>= 0xCD and <= 0xCF);

            if (isSofMarker)
            {
                if (segmentLength < 7)
                {
                    return false;
                }

                height = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(pos + 3, 2));
                width = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(pos + 5, 2));
                return width > 0 && height > 0;
            }

            pos += segmentLength;
        }

        truncatedHeader = true;
        return false;
    }

    private static bool TryParseWebpDimensions(ReadOnlySpan<byte> data, out int width, out int height)
    {
        width = 0;
        height = 0;

        if (data.Length < 30)
        {
            return false;
        }

        if (data[12] == (byte)'V' && data[13] == (byte)'P' && data[14] == (byte)'8' && data[15] == (byte)' ')
        {
            if (data[23] != 0x9D || data[24] != 0x01 || data[25] != 0x2A)
            {
                return false;
            }

            width = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(26, 2)) & 0x3FFF;
            height = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(28, 2)) & 0x3FFF;
            return width > 0 && height > 0;
        }

        if (data[12] == (byte)'V' && data[13] == (byte)'P' && data[14] == (byte)'8' && data[15] == (byte)'L')
        {
            if (data[20] != 0x2F)
            {
                return false;
            }

            var packed = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(21, 4));
            width = (int)(packed & 0x3FFF) + 1;
            height = (int)((packed >> 14) & 0x3FFF) + 1;
            return width > 0 && height > 0;
        }

        if (data[12] == (byte)'V' && data[13] == (byte)'P' && data[14] == (byte)'8' && data[15] == (byte)'X')
        {
            width = 1 + (data[24] | (data[25] << 8) | (data[26] << 16));
            height = 1 + (data[27] | (data[28] << 8) | (data[29] << 16));
            return width > 0 && height > 0;
        }

        return false;
    }

    private static IResult Problem(int statusCode, string title, string detail) =>
        Results.Problem(statusCode: statusCode, title: title, detail: detail);
}
