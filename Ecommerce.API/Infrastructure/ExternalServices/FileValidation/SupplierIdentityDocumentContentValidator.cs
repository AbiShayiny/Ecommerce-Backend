using System.Buffers.Binary;
using System.Security.Cryptography;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using SkiaSharp;

namespace Ecommerce_Backend.Infrastructure.ExternalServices.FileValidation;

public sealed class SupplierIdentityDocumentContentValidator : ISupplierIdentityDocumentContentValidator
{
    public const int MaximumFileBytes = 5_242_880;
    private const int MaximumDimension = 8_000;
    private const long MaximumPixels = 16_000_000;
    private const long MaximumPixelBytes = 64_000_000;
    // Process-wide: scoped service instances must share the same decoding budget.
    private static readonly SemaphoreSlim DecodeSlots = new(2, 2);
    private static readonly uint[] CrcTable = CreateCrcTable();
    private readonly ISupplierIdentityDocumentStorage _storage;

    public SupplierIdentityDocumentContentValidator(ISupplierIdentityDocumentStorage storage)
    {
        ArgumentNullException.ThrowIfNull(storage);
        _storage = storage;
    }

    public Task<SupplierIdentityDocumentContentValidationResult> ValidateAsync(
        string storageKey, string originalExtension, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(storageKey);
        ArgumentNullException.ThrowIfNull(originalExtension);
        return ValidateStagedCoreAsync(storageKey, originalExtension, cancellationToken);
    }

    public Task<SupplierIdentityDocumentContentValidationResult> ValidateStagedContentAsync(
        string storageKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(storageKey);
        return ValidateStagedCoreAsync(storageKey, null, cancellationToken);
    }

    private async Task<SupplierIdentityDocumentContentValidationResult> ValidateStagedCoreAsync(
        string storageKey, string? originalExtension, CancellationToken cancellationToken)
    {
        await DecodeSlots.WaitAsync(cancellationToken);
        try
        {
            await using var source = await _storage.OpenStagedReadAsync(storageKey, cancellationToken);
            if (source.CanSeek && source.Length > MaximumFileBytes)
            {
                return Invalid(source.Length, "FileTooLarge");
            }

            return await ValidateBoundedContentAsync(source, originalExtension, cancellationToken);
        }
        finally
        {
            DecodeSlots.Release();
        }
    }

    public async Task<SupplierIdentityDocumentContentValidationResult> ValidateStreamAsync(
        Stream source, string originalExtension, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(originalExtension);
        cancellationToken.ThrowIfCancellationRequested();
        if (!source.CanRead)
        {
            throw new ArgumentException("The source stream must be readable.", nameof(source));
        }

        await DecodeSlots.WaitAsync(cancellationToken);
        try
        {
            return await ValidateBoundedContentAsync(source, originalExtension, cancellationToken);
        }
        finally
        {
            DecodeSlots.Release();
        }
    }

    // Caller must hold DecodeSlots. This helper never owns or seeks the source stream.
    private static async Task<SupplierIdentityDocumentContentValidationResult> ValidateBoundedContentAsync(
        Stream source, string? originalExtension, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // One bounded buffer, including a sentinel byte to detect oversized non-seekable input.
        var bytes = new byte[MaximumFileBytes + 1];
        try
        {
            var count = 0;
            while (count < bytes.Length)
            {
                var read = await source.ReadAsync(bytes.AsMemory(count), cancellationToken);
                if (read == 0)
                {
                    break;
                }

                count += read;
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (count == 0)
            {
                return Invalid(0, "EmptyFile");
            }

            if (count > MaximumFileBytes)
            {
                return Invalid(count, "FileTooLarge");
            }

            return ValidateImage(bytes, count, originalExtension, cancellationToken);
        }
        finally
        {
            Array.Clear(bytes);
        }
    }

    private static SupplierIdentityDocumentContentValidationResult ValidateImage(
        byte[] bytes, int count, string? extension, CancellationToken cancellationToken)
    {
        var isJpegExtension = string.Equals(extension, ".jpg", StringComparison.OrdinalIgnoreCase)
            || string.Equals(extension, ".jpeg", StringComparison.OrdinalIgnoreCase);
        var isPngExtension = string.Equals(extension, ".png", StringComparison.OrdinalIgnoreCase);
        if (extension is not null && !isJpegExtension && !isPngExtension)
        {
            return Unsupported(count);
        }

        ReadOnlySpan<byte> content = bytes.AsSpan(0, count);
        var jpeg = content.StartsWith(new byte[] { 0xff, 0xd8, 0xff });
        var png = content.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        if (!jpeg && !png)
        {
            return Unsupported(count);
        }

        if (extension is not null && (jpeg != isJpegExtension || png != isPngExtension))
        {
            return Invalid(count, "ExtensionContentMismatch");
        }

        if (jpeg && !HasValidJpegContainer(content, cancellationToken))
        {
            return Invalid(count, "InvalidJpegBoundary");
        }

        if (png && !HasValidPngContainer(content, cancellationToken))
        {
            return Invalid(count, "InvalidPngStructure");
        }

        using var encoded = new MemoryStream(bytes, 0, count, writable: false);
        using var codec = SKCodec.Create(encoded, out var headerResult);
        ThrowIfDecoderFailure(headerResult);
        if (codec is null)
        {
            return Invalid(count, "MalformedImage");
        }

        var expectedFormat = jpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png;
        if (codec.EncodedFormat != expectedFormat)
        {
            return Invalid(count, "DetectedFormatMismatch");
        }

        var width = codec.Info.Width;
        var height = codec.Info.Height;
        var pixels = (long)width * height;
        if (width <= 0 || height <= 0 || width > MaximumDimension || height > MaximumDimension
            || pixels > MaximumPixels || pixels * 4 > MaximumPixelBytes)
        {
            return Invalid(count, "ImageDimensionsExceeded");
        }

        // Use an explicit four-byte output format. Codec scratch buffers and encoded input
        // are additional memory; this does not claim a hard 64 MB process-memory ceiling.
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var bitmap = new SKBitmap();
        if (!bitmap.TryAllocPixels(info, checked(width * 4)))
        {
            throw new InvalidOperationException("Unable to allocate the bounded image decode buffer.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var result = codec.GetPixels(info, bitmap.GetPixels(), bitmap.RowBytes, new SKCodecOptions());
        // Native decoding is synchronous. Cancellation is observed before and after it;
        // the slot is retained until decoding actually finishes, never released by a timeout.
        cancellationToken.ThrowIfCancellationRequested();
        ThrowIfDecoderFailure(result);
        if (result != SKCodecResult.Success)
        {
            return Invalid(count, "ImageDecodeFailed");
        }

        cancellationToken.ThrowIfCancellationRequested();
        // Hash the same bounded encoded bytes used for validation, never decoded pixels.
        var contentSha256 = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
        cancellationToken.ThrowIfCancellationRequested();

        return new SupplierIdentityDocumentContentValidationResult
        {
            Outcome = SupplierIdentityDocumentContentValidationOutcome.ValidDocument,
            DetectedContentType = jpeg ? "image/jpeg" : "image/png",
            ContentSha256 = contentSha256,
            ActualByteCount = count
        };
    }

    private static bool HasValidJpegContainer(ReadOnlySpan<byte> bytes, CancellationToken cancellationToken)
    {
        var position = 2; // SOI was checked by format detection.
        var seenFrame = false;
        var seenScan = false;
        while (position < bytes.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (bytes[position++] != 0xff)
            {
                return false;
            }

            while (position < bytes.Length && bytes[position] == 0xff)
            {
                position++;
            }

            if (position == bytes.Length)
            {
                return false;
            }

            var marker = bytes[position++];
            if (marker == 0xd9)
            {
                return seenFrame && seenScan && position == bytes.Length;
            }

            if (marker is 0 or 0xd8 or (>= 0xd0 and <= 0xd7))
            {
                return false;
            }

            if (marker == 0x01) // TEM has no length field.
            {
                continue;
            }

            if (position > bytes.Length - 2)
            {
                return false;
            }

            var length = BinaryPrimitives.ReadUInt16BigEndian(bytes.Slice(position, 2));
            if (length < 2 || length > bytes.Length - position)
            {
                return false;
            }

            if (marker is >= 0xc0 and <= 0xcf && marker is not (0xc4 or 0xc8 or 0xcc))
            {
                seenFrame = true;
            }

            position += length;
            if (marker != 0xda)
            {
                continue;
            }

            if (!seenFrame)
            {
                return false;
            }

            seenScan = true;
            // Skip entropy bytes, byte-stuffed FFs and restart markers. All other
            // markers return to the length-checked outer loop (including progressive scans).
            while (position < bytes.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (bytes[position] != 0xff)
                {
                    position++;
                    continue;
                }

                if (position == bytes.Length - 1)
                {
                    return false;
                }

                var next = bytes[position + 1];
                if (next is 0 or (>= 0xd0 and <= 0xd7))
                {
                    position += 2;
                    continue;
                }

                break;
            }
        }

        return false;
    }

    private static void ThrowIfDecoderFailure(SKCodecResult result)
    {
        if (result is SKCodecResult.InternalError or SKCodecResult.CouldNotRewind
            or SKCodecResult.InvalidParameters or SKCodecResult.InvalidConversion or SKCodecResult.InvalidScale)
        {
            throw new InvalidOperationException("The image decoder could not complete the validation operation.");
        }
    }

    private static bool HasValidPngContainer(ReadOnlySpan<byte> bytes, CancellationToken cancellationToken)
    {
        var position = 8;
        var seenHeader = false;
        var seenData = false;
        var dataEnded = false;
        var seenPalette = false;
        byte colorType = 0;
        byte bitDepth = 0;
        while (position <= bytes.Length - 12)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var length = BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(position, 4));
            if (length > (uint)(bytes.Length - position - 12))
            {
                return false;
            }

            var dataLength = (int)length;
            var type = bytes.Slice(position + 4, 4);
            foreach (var character in type)
            {
                if (character is not (>= (byte)'A' and <= (byte)'Z') and not (>= (byte)'a' and <= (byte)'z'))
                {
                    return false;
                }
            }

            if (type[2] is < (byte)'A' or > (byte)'Z')
            {
                return false;
            }

            var header = type.SequenceEqual("IHDR"u8);
            var data = type.SequenceEqual("IDAT"u8);
            var end = type.SequenceEqual("IEND"u8);
            var palette = type.SequenceEqual("PLTE"u8);
            if ((!seenHeader && (!header || dataLength != 13)) || (seenHeader && header))
            {
                return false;
            }

            if (header)
            {
                bitDepth = bytes[position + 16];
                colorType = bytes[position + 17];
                var validDepth = colorType switch
                {
                    0 => bitDepth is 1 or 2 or 4 or 8 or 16,
                    2 or 4 or 6 => bitDepth is 8 or 16,
                    3 => bitDepth is 1 or 2 or 4 or 8,
                    _ => false
                };
                if (!validDepth || bytes[position + 18] != 0 || bytes[position + 19] != 0
                    || bytes[position + 20] > 1)
                {
                    return false;
                }
            }

            if (palette)
            {
                if (seenPalette || seenData || colorType is 0 or 4 || dataLength == 0
                    || dataLength > 768 || dataLength % 3 != 0
                    || (colorType == 3 && dataLength / 3 > (1 << bitDepth)))
                {
                    return false;
                }

                seenPalette = true;
            }

            if (data && colorType == 3 && !seenPalette)
            {
                return false;
            }

            if (type[0] <= (byte)'Z' && !header && !data && !end && !type.SequenceEqual("PLTE"u8))
            {
                return false;
            }

            var crc = uint.MaxValue;
            foreach (var value in bytes.Slice(position + 4, dataLength + 4))
            {
                crc = CrcTable[(crc ^ value) & 255] ^ (crc >> 8);
            }

            if (~crc != BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(position + 8 + dataLength, 4)))
            {
                return false;
            }

            if (data && dataEnded)
            {
                return false;
            }

            dataEnded |= seenData && !data;
            seenData |= data;
            seenHeader = true;
            position += dataLength + 12;
            if (end)
            {
                return dataLength == 0 && seenData && position == bytes.Length;
            }
        }

        return false;
    }

    private static uint[] CreateCrcTable()
    {
        var table = new uint[256];
        for (var index = 0; index < table.Length; index++)
        {
            var value = (uint)index;
            for (var bit = 0; bit < 8; bit++)
            {
                value = (value & 1) != 0 ? 0xedb88320U ^ (value >> 1) : value >> 1;
            }

            table[index] = value;
        }

        return table;
    }

    private static SupplierIdentityDocumentContentValidationResult Invalid(long count, string code) => new()
    {
        Outcome = SupplierIdentityDocumentContentValidationOutcome.InvalidDocumentContent,
        ActualByteCount = count,
        SafeFailureCode = code
    };

    private static SupplierIdentityDocumentContentValidationResult Unsupported(long count) => new()
    {
        Outcome = SupplierIdentityDocumentContentValidationOutcome.UnsupportedFormat,
        ActualByteCount = count,
        SafeFailureCode = "UnsupportedFormat"
    };
}
