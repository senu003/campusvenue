using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace CampusVenue.Api.Infrastructure.Development;

/// <summary>
/// Generates valid, deterministic 24-bit RGB PNG images completely in memory
/// so seeded venue photos and event banners pass ImageUploadValidator and render cleanly in browsers.
/// </summary>
internal static class DemoPngGenerator
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly uint[] CrcTable = BuildCrcTable();

    public static byte[] CreateGradientBanner(
        int width,
        int height,
        (byte R, byte G, byte B) topLeft,
        (byte R, byte G, byte B) bottomRight,
        (byte R, byte G, byte B) accent)
    {
        if (width < 16 || height < 16)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Demo PNG dimensions must be at least 16x16.");
        }

        var rawScanlines = new byte[height * (1 + width * 3)];
        var offset = 0;

        for (var y = 0; y < height; y++)
        {
            rawScanlines[offset++] = 0; // Filter type 0 (None)
            var ty = (double)y / Math.Max(1, height - 1);

            for (var x = 0; x < width; x++)
            {
                var tx = (double)x / Math.Max(1, width - 1);
                var mix = (tx * 0.65) + (ty * 0.35);

                var r = (byte)Math.Clamp(Math.Round(topLeft.R + (bottomRight.R - topLeft.R) * mix), 0, 255);
                var g = (byte)Math.Clamp(Math.Round(topLeft.G + (bottomRight.G - topLeft.G) * mix), 0, 255);
                var b = (byte)Math.Clamp(Math.Round(topLeft.B + (bottomRight.B - topLeft.B) * mix), 0, 255);

                // Subtle architectural framing band near bottom and subtle diagonal highlight
                var isBottomStripe = y >= height - Math.Max(8, height / 14);
                var isDiagonalAccent = Math.Abs((tx * 1.15) - ty - 0.12) < 0.025;
                if (isBottomStripe)
                {
                    r = accent.R;
                    g = accent.G;
                    b = accent.B;
                }
                else if (isDiagonalAccent)
                {
                    r = (byte)Math.Clamp((r + accent.R) / 2, 0, 255);
                    g = (byte)Math.Clamp((g + accent.G) / 2, 0, 255);
                    b = (byte)Math.Clamp((b + accent.B) / 2, 0, 255);
                }

                rawScanlines[offset++] = r;
                rawScanlines[offset++] = g;
                rawScanlines[offset++] = b;
            }
        }

        byte[] compressedIdat;
        using (var ms = new MemoryStream())
        {
            using (var zlib = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            {
                zlib.Write(rawScanlines, 0, rawScanlines.Length);
            }
            compressedIdat = ms.ToArray();
        }

        var ihdrData = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdrData.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdrData.AsSpan(4, 4), height);
        ihdrData[8] = 8;  // Bit depth: 8
        ihdrData[9] = 2;  // Color type: Truecolor RGB
        ihdrData[10] = 0; // Compression: deflate
        ihdrData[11] = 0; // Filter method: adaptive
        ihdrData[12] = 0; // Interlace: none

        using var output = new MemoryStream();
        output.Write(PngSignature);
        WriteChunk(output, "IHDR", ihdrData);
        WriteChunk(output, "IDAT", compressedIdat);
        WriteChunk(output, "IEND", []);
        return output.ToArray();
    }

    private static void WriteChunk(Stream output, string chunkType, ReadOnlySpan<byte> data)
    {
        Span<byte> lenBytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(lenBytes, data.Length);
        output.Write(lenBytes);

        var typeBytes = Encoding.ASCII.GetBytes(chunkType);
        output.Write(typeBytes);
        if (!data.IsEmpty)
        {
            output.Write(data);
        }

        var crc = ComputeCrc32(typeBytes, data);
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        output.Write(crcBytes);
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> chunkType, ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in chunkType)
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }
        foreach (var b in data)
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }
        return crc ^ 0xFFFFFFFFu;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
            }
            table[n] = c;
        }
        return table;
    }
}
