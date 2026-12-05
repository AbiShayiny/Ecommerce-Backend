using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Infrastructure.ExternalServices.FileStorage;
using Ecommerce_Backend.Infrastructure.ExternalServices.FileValidation;
using Ecommerce_Backend.Infrastructure.ExternalServices.MalwareScanning;
using System.Buffers.Binary;
using SkiaSharp;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class ProductImageContentValidatorTests
{
    private readonly ProductImageContentValidator _validator = new();

    [Theory]
    [InlineData(SKEncodedImageFormat.Jpeg, ".jpg", "image/jpeg")]
    [InlineData(SKEncodedImageFormat.Png, ".png", "image/png")]
    public async Task NormalizesSupportedImagesAndPreservesDetectedFormat(
        SKEncodedImageFormat format, string extension, string contentType)
    {
        var sourceBytes = CreateImage(format, 32, 24);
        try
        {
            await using var source = new MemoryStream(sourceBytes, writable: false);
            var result = await _validator.NormalizeAsync(source, extension, contentType, default);

            Assert.Equal(ProductImageContentValidationStatus.Valid, result.Status);
            Assert.Equal(contentType, result.DetectedContentType);
            Assert.NotNull(result.NormalizedBytes);
            Assert.InRange(result.NormalizedBytes!.Length, 1, ProductImageContentValidator.MaximumEncodedBytes);
            using var normalizedStream = new MemoryStream(result.NormalizedBytes, writable: false);
            using var codec = SKCodec.Create(normalizedStream);
            Assert.NotNull(codec);
            Assert.Equal(format, codec!.EncodedFormat);
            Assert.Equal(SKEncodedOrigin.TopLeft, codec.EncodedOrigin);
            Array.Clear(result.NormalizedBytes);
        }
        finally
        {
            Array.Clear(sourceBytes);
        }
    }

    [Theory]
    [InlineData(".gif", "image/gif", ProductImageContentValidationStatus.UnsupportedFormat)]
    [InlineData(".jpg", "image/png", ProductImageContentValidationStatus.InvalidImage)]
    [InlineData(".png", "image/jpeg", ProductImageContentValidationStatus.InvalidImage)]
    public async Task RejectsUnsupportedOrInconsistentImageInformation(
        string extension, string contentType, ProductImageContentValidationStatus expected)
    {
        var bytes = CreateImage(SKEncodedImageFormat.Jpeg, 16, 12);
        try
        {
            await using var source = new MemoryStream(bytes, writable: false);
            var result = await _validator.NormalizeAsync(source, extension, contentType, default);
            Assert.Equal(expected, result.Status);
        }
        finally
        {
            Array.Clear(bytes);
        }
    }

    [Fact]
    public async Task RejectsSpoofedSignatureAndTruncatedImages()
    {
        var signatureOnly = new byte[] { 0xff, 0xd8, 0xff, 0xe0, 0, 16, 1, 2 };
        await using (var source = new MemoryStream(signatureOnly, writable: false))
        {
            var result = await _validator.NormalizeAsync(source, ".jpg", "image/jpeg", default);
            Assert.Equal(ProductImageContentValidationStatus.InvalidImage, result.Status);
        }

        var valid = CreateImage(SKEncodedImageFormat.Png, 24, 24);
        var truncated = valid[..Math.Max(8, valid.Length / 2)];
        try
        {
            await using var source = new MemoryStream(truncated, writable: false);
            var result = await _validator.NormalizeAsync(source, ".png", "image/png", default);
            Assert.Equal(ProductImageContentValidationStatus.InvalidImage, result.Status);
        }
        finally
        {
            Array.Clear(valid);
            Array.Clear(truncated);
        }
    }

    [Fact]
    public async Task RejectsAnimatedPngControlChunks()
    {
        var still = CreateImage(SKEncodedImageFormat.Png, 16, 16);
        var animated = AddAnimationControlChunk(still);
        try
        {
            await using var source = new MemoryStream(animated, writable: false);
            var result = await _validator.NormalizeAsync(source, ".png", "image/png", default);
            Assert.Equal(ProductImageContentValidationStatus.UnsupportedFormat, result.Status);
        }
        finally
        {
            Array.Clear(still);
            Array.Clear(animated);
        }
    }

    [Fact]
    public async Task EnforcesEncodedAndDecodedLimitsBeforeAllocation()
    {
        var oversized = new byte[ProductImageContentValidator.MaximumEncodedBytes + 1];
        await using (var source = new MemoryStream(oversized, writable: false))
        {
            var result = await _validator.NormalizeAsync(source, ".jpg", "image/jpeg", default);
            Assert.Equal(ProductImageContentValidationStatus.EncodedSizeExceeded, result.Status);
        }
        Array.Clear(oversized);

        var excessiveDimension = CreateImage(SKEncodedImageFormat.Jpeg, 8_001, 1);
        try
        {
            await using var source = new MemoryStream(excessiveDimension, writable: false);
            var result = await _validator.NormalizeAsync(source, ".jpg", "image/jpeg", default);
            Assert.Equal(ProductImageContentValidationStatus.DecodedSizeExceeded, result.Status);
        }
        finally
        {
            Array.Clear(excessiveDimension);
        }

        var excessivePixels = CreateImage(SKEncodedImageFormat.Png, 4_001, 4_000, SKColorType.Rgb565);
        try
        {
            await using var source = new MemoryStream(excessivePixels, writable: false);
            var result = await _validator.NormalizeAsync(source, ".png", "image/png", default);
            Assert.Equal(ProductImageContentValidationStatus.DecodedSizeExceeded, result.Status);
        }
        finally
        {
            Array.Clear(excessivePixels);
        }

        Assert.Equal(2, ProductImageContentValidator.MaximumConcurrentDecodes);
        Assert.Equal(64_000_000, ProductImageContentValidator.MaximumDecodedPixelBytes);
    }

    [Fact]
    public async Task NormalizesExifOrientationAndRemovesSourceMetadata()
    {
        var original = CreateImage(SKEncodedImageFormat.Jpeg, 8, 4);
        var withExif = AddExifOrientation(original, orientation: 6);
        try
        {
            await using var source = new MemoryStream(withExif, writable: false);
            var result = await _validator.NormalizeAsync(source, ".jpeg", "image/jpeg", default);
            Assert.Equal(ProductImageContentValidationStatus.Valid, result.Status);
            Assert.NotNull(result.NormalizedBytes);
            Assert.DoesNotContain("Exif", System.Text.Encoding.Latin1.GetString(result.NormalizedBytes!));
            using var output = new MemoryStream(result.NormalizedBytes!, writable: false);
            using var codec = SKCodec.Create(output);
            Assert.NotNull(codec);
            Assert.Equal(4, codec!.Info.Width);
            Assert.Equal(8, codec.Info.Height);
            Assert.Equal(SKEncodedOrigin.TopLeft, codec.EncodedOrigin);
            Array.Clear(result.NormalizedBytes!);
        }
        finally
        {
            Array.Clear(original);
            Array.Clear(withExif);
        }
    }

    [Theory]
    [InlineData(SupplierDocumentMalwareScanVerdict.Clean, ProductImageMalwareVerdict.Clean)]
    [InlineData(SupplierDocumentMalwareScanVerdict.Infected, ProductImageMalwareVerdict.Malicious)]
    [InlineData(SupplierDocumentMalwareScanVerdict.Unavailable, ProductImageMalwareVerdict.Unavailable)]
    [InlineData(SupplierDocumentMalwareScanVerdict.Indeterminate, ProductImageMalwareVerdict.Inconclusive)]
    public async Task MalwareAdapterMapsEveryExistingScannerVerdict(
        SupplierDocumentMalwareScanVerdict sourceVerdict, ProductImageMalwareVerdict expected)
    {
        var scanner = new FixedSupplierScanner(sourceVerdict);
        var adapter = new ProductImageMalwareScannerAdapter(scanner);
        await using var content = new MemoryStream([1, 2, 3]);

        var result = await adapter.ScanAsync(content, default);

        Assert.Equal(expected, result.Verdict);
        Assert.True(content.CanRead);
        Assert.Equal(1, scanner.CallCount);
    }

    [Fact]
    public void ProductImageStorageRejectsOverlappingPrivateRoots()
    {
        var temporary = Path.GetFullPath(Path.GetTempPath());
        var app = Path.Combine(temporary, $"image-app-{Guid.NewGuid():N}");
        var web = Path.Combine(app, "wwwroot");
        var supplier = Path.Combine(temporary, $"supplier-docs-{Guid.NewGuid():N}");
        Assert.True(ProductImageStorageOptions.TryGetValidatedRootPath(
            Path.Combine(temporary, $"product-images-{Guid.NewGuid():N}"),
            supplier,
            app,
            web,
            out _));

        Assert.False(ProductImageStorageOptions.TryGetValidatedRootPath(
            Path.Combine(supplier, "nested-images"), supplier, app, web, out _));
        Assert.False(ProductImageStorageOptions.TryGetValidatedRootPath(
            Path.Combine(app, "private-images"), supplier, app, web, out _));
        Assert.False(ProductImageStorageOptions.TryGetValidatedRootPath(
            Path.Combine(web, "private-images"), supplier, app, web, out _));
    }

    private static byte[] CreateImage(
        SKEncodedImageFormat format,
        int width,
        int height,
        SKColorType colorType = SKColorType.Rgba8888)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, colorType, SKAlphaType.Opaque));
        bitmap.Erase(new SKColor(80, 120, 160));
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(format, 90);
        return encoded.ToArray();
    }

    private static byte[] AddExifOrientation(byte[] jpeg, ushort orientation)
    {
        var exifPayload = new byte[]
        {
            (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0,
            (byte)'I', (byte)'I', 0x2a, 0, 8, 0, 0, 0,
            1, 0, 0x12, 0x01, 3, 0, 1, 0, 0, 0,
            (byte)orientation, (byte)(orientation >> 8), 0, 0,
            0, 0, 0, 0
        };
        var segmentLength = exifPayload.Length + 2;
        var result = new byte[jpeg.Length + exifPayload.Length + 4];
        result[0] = 0xff;
        result[1] = 0xd8;
        result[2] = 0xff;
        result[3] = 0xe1;
        result[4] = (byte)(segmentLength >> 8);
        result[5] = (byte)segmentLength;
        Buffer.BlockCopy(exifPayload, 0, result, 6, exifPayload.Length);
        Buffer.BlockCopy(jpeg, 2, result, 6 + exifPayload.Length, jpeg.Length - 2);
        Array.Clear(exifPayload);
        return result;
    }

    private static byte[] AddAnimationControlChunk(byte[] png)
    {
        var firstChunkLength = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(8, 4));
        var insertionOffset = checked(8 + 12 + (int)firstChunkLength);
        var chunk = new byte[20];
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(0, 4), 8);
        "acTL"u8.CopyTo(chunk.AsSpan(4, 4));
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8, 4), 2);
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(12, 4), 0);
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(16, 4), CalculateCrc32(chunk.AsSpan(4, 12)));
        var result = new byte[png.Length + chunk.Length];
        Buffer.BlockCopy(png, 0, result, 0, insertionOffset);
        Buffer.BlockCopy(chunk, 0, result, insertionOffset, chunk.Length);
        Buffer.BlockCopy(png, insertionOffset, result, insertionOffset + chunk.Length, png.Length - insertionOffset);
        Array.Clear(chunk);
        return result;
    }

    private static uint CalculateCrc32(ReadOnlySpan<byte> bytes)
    {
        var crc = 0xffffffffu;
        foreach (var value in bytes)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) == 1 ? (crc >> 1) ^ 0xedb88320u : crc >> 1;
            }
        }

        return ~crc;
    }

    private sealed class FixedSupplierScanner(SupplierDocumentMalwareScanVerdict verdict)
        : ISupplierDocumentMalwareScanner
    {
        public int CallCount { get; private set; }

        public Task<SupplierDocumentMalwareScanResult> ScanAsync(
            Stream documentContent, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CallCount++;
            return Task.FromResult(new SupplierDocumentMalwareScanResult { Verdict = verdict });
        }
    }
}
