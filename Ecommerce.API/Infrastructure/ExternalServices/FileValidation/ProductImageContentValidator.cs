using System.Buffers.Binary;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using SkiaSharp;

namespace Ecommerce_Backend.Infrastructure.ExternalServices.FileValidation;

public sealed class ProductImageContentValidator : IProductImageContentValidator
{
    public const int MaximumEncodedBytes = 5 * 1024 * 1024;
    public const int MaximumDimension = 8_000;
    public const long MaximumPixels = 16_000_000;
    public const long MaximumDecodedPixelBytes = 64_000_000;
    public const int MaximumConcurrentDecodes = 2;

    private static readonly SemaphoreSlim DecodeSlots = new(MaximumConcurrentDecodes, MaximumConcurrentDecodes);

    public async Task<ProductImageContentValidationResult> NormalizeAsync(
        Stream source,
        string extension,
        string declaredContentType,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(extension);
        ArgumentNullException.ThrowIfNull(declaredContentType);
        cancellationToken.ThrowIfCancellationRequested();
        if (!source.CanRead)
        {
            throw new ArgumentException("The image stream must be readable.", nameof(source));
        }

        await DecodeSlots.WaitAsync(cancellationToken);
        try
        {
            var inputResult = await ReadBoundedAsync(source, cancellationToken);
            if (inputResult.Status is not null)
            {
                return ProductImageContentValidationResult.Invalid(inputResult.Status.Value);
            }

            var input = inputResult.Bytes!;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                return NormalizeBoundedImage(input, extension, declaredContentType, cancellationToken);
            }
            finally
            {
                Array.Clear(input);
            }
        }
        finally
        {
            DecodeSlots.Release();
        }
    }

    private static async Task<BoundedInputResult> ReadBoundedAsync(
        Stream source,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[MaximumEncodedBytes + 1];
        var count = 0;
        try
        {
            while (count < buffer.Length)
            {
                var read = await source.ReadAsync(buffer.AsMemory(count), cancellationToken);
                if (read == 0)
                {
                    break;
                }

                count += read;
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (count == 0)
            {
                return new(null, ProductImageContentValidationStatus.InvalidImage);
            }

            if (count > MaximumEncodedBytes)
            {
                return new(null, ProductImageContentValidationStatus.EncodedSizeExceeded);
            }

            var exact = new byte[count];
            Buffer.BlockCopy(buffer, 0, exact, 0, count);
            return new(exact, null);
        }
        finally
        {
            Array.Clear(buffer);
        }
    }

    private static ProductImageContentValidationResult NormalizeBoundedImage(
        byte[] encoded,
        string extension,
        string declaredContentType,
        CancellationToken cancellationToken)
    {
        if (!IsAllowedExtension(extension) || !IsAllowedContentType(declaredContentType))
        {
            return ProductImageContentValidationResult.Invalid(ProductImageContentValidationStatus.UnsupportedFormat);
        }

        var jpeg = encoded.AsSpan().StartsWith(new byte[] { 0xff, 0xd8, 0xff });
        var png = encoded.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        if (!jpeg && !png)
        {
            return ProductImageContentValidationResult.Invalid(ProductImageContentValidationStatus.InvalidImage);
        }

        var expectedExtension = jpeg
            ? extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
              extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
            : extension.Equals(".png", StringComparison.OrdinalIgnoreCase);
        var expectedContentType = jpeg
            ? declaredContentType.Equals("image/jpeg", StringComparison.OrdinalIgnoreCase)
            : declaredContentType.Equals("image/png", StringComparison.OrdinalIgnoreCase);
        if (!expectedExtension || !expectedContentType)
        {
            return ProductImageContentValidationResult.Invalid(ProductImageContentValidationStatus.InvalidImage);
        }

        if (png && ContainsAnimatedPngChunk(encoded))
        {
            return ProductImageContentValidationResult.Invalid(ProductImageContentValidationStatus.UnsupportedFormat);
        }

        var format = jpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png;
        var contentType = jpeg ? "image/jpeg" : "image/png";
        using var input = new MemoryStream(encoded, writable: false);
        using var codec = SKCodec.Create(input, out var headerResult);
        if (codec is null || headerResult != SKCodecResult.Success || codec.EncodedFormat != format)
        {
            return ProductImageContentValidationResult.Invalid(ProductImageContentValidationStatus.InvalidImage);
        }

        // Skia codecs report FrameCount=0 for some non-animated still formats.
        // Multi-frame PNG/APNG is rejected when the codec reports more than one frame.
        if (codec.FrameCount > 1)
        {
            return ProductImageContentValidationResult.Invalid(ProductImageContentValidationStatus.UnsupportedFormat);
        }

        var sourceWidth = codec.Info.Width;
        var sourceHeight = codec.Info.Height;
        if (!IsWithinPixelLimits(sourceWidth, sourceHeight))
        {
            return ProductImageContentValidationResult.Invalid(ProductImageContentValidationStatus.DecodedSizeExceeded);
        }

        var swapsDimensions = codec.EncodedOrigin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var outputWidth = swapsDimensions ? sourceHeight : sourceWidth;
        var outputHeight = swapsDimensions ? sourceWidth : sourceHeight;
        if (!IsWithinPixelLimits(outputWidth, outputHeight))
        {
            return ProductImageContentValidationResult.Invalid(ProductImageContentValidationStatus.DecodedSizeExceeded);
        }

        byte[] normalizedBytes;
        try
        {
            using var decoded = new SKBitmap();
            var decodeInfo = new SKImageInfo(sourceWidth, sourceHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
            if (!decoded.TryAllocPixels(decodeInfo, checked(sourceWidth * 4)))
            {
                return ProductImageContentValidationResult.Invalid(
                    ProductImageContentValidationStatus.ProcessingUnavailable);
            }

            cancellationToken.ThrowIfCancellationRequested();
            var decodeResult = codec.GetPixels(decodeInfo, decoded.GetPixels(), decoded.RowBytes, new SKCodecOptions());
            cancellationToken.ThrowIfCancellationRequested();
            if (decodeResult != SKCodecResult.Success)
            {
                return ProductImageContentValidationResult.Invalid(ProductImageContentValidationStatus.InvalidImage);
            }

            using var normalized = new SKBitmap();
            var normalizedInfo = new SKImageInfo(outputWidth, outputHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
            if (!normalized.TryAllocPixels(normalizedInfo, checked(outputWidth * 4)))
            {
                return ProductImageContentValidationResult.Invalid(
                    ProductImageContentValidationStatus.ProcessingUnavailable);
            }

            using (var canvas = new SKCanvas(normalized))
            {
                canvas.SetMatrix(GetOrientationMatrix(codec.EncodedOrigin, sourceWidth, sourceHeight));
                canvas.DrawBitmap(decoded, 0, 0, SKSamplingOptions.Default, null);
                canvas.Flush();
            }

            using var boundedOutput = new BoundedOutputStream(MaximumEncodedBytes);
            var quality = jpeg ? 90 : 100;
            if (!normalized.Encode(boundedOutput, format, quality))
            {
                return ProductImageContentValidationResult.Invalid(ProductImageContentValidationStatus.InvalidImage);
            }

            normalizedBytes = boundedOutput.ToArrayAndClear();
        }
        catch (ImageOutputLimitExceededException)
        {
            return ProductImageContentValidationResult.Invalid(ProductImageContentValidationStatus.EncodedSizeExceeded);
        }
        catch (Exception exception) when (
            exception is ArgumentException or InvalidOperationException or InvalidDataException)
        {
            return ProductImageContentValidationResult.Invalid(ProductImageContentValidationStatus.InvalidImage);
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!ValidateNormalized(normalizedBytes, format, outputWidth, outputHeight, cancellationToken))
            {
                Array.Clear(normalizedBytes);
                return ProductImageContentValidationResult.Invalid(ProductImageContentValidationStatus.InvalidImage);
            }

            return new ProductImageContentValidationResult(
                ProductImageContentValidationStatus.Valid,
                normalizedBytes,
                contentType);
        }
        catch
        {
            Array.Clear(normalizedBytes);
            throw;
        }
    }

    private static bool ValidateNormalized(
        byte[] bytes,
        SKEncodedImageFormat expectedFormat,
        int expectedWidth,
        int expectedHeight,
        CancellationToken cancellationToken)
    {
        if (bytes.Length is 0 or > MaximumEncodedBytes)
        {
            return false;
        }

        using var stream = new MemoryStream(bytes, writable: false);
        using var codec = SKCodec.Create(stream, out var headerResult);
        if (codec is null || headerResult != SKCodecResult.Success || codec.EncodedFormat != expectedFormat ||
            codec.FrameCount > 1 || codec.EncodedOrigin != SKEncodedOrigin.TopLeft ||
            codec.Info.Width != expectedWidth || codec.Info.Height != expectedHeight ||
            !IsWithinPixelLimits(codec.Info.Width, codec.Info.Height))
        {
            return false;
        }

        using var decoded = new SKBitmap();
        var info = new SKImageInfo(expectedWidth, expectedHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
        if (!decoded.TryAllocPixels(info, checked(expectedWidth * 4)))
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var result = codec.GetPixels(info, decoded.GetPixels(), decoded.RowBytes, new SKCodecOptions());
        cancellationToken.ThrowIfCancellationRequested();
        return result == SKCodecResult.Success;
    }

    private static bool IsWithinPixelLimits(int width, int height)
    {
        if (width <= 0 || height <= 0 || width > MaximumDimension || height > MaximumDimension)
        {
            return false;
        }

        var pixels = (long)width * height;
        return pixels <= MaximumPixels && pixels * sizeof(uint) <= MaximumDecodedPixelBytes;
    }

    private static bool IsAllowedExtension(string extension) =>
        extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
        extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
        extension.Equals(".png", StringComparison.OrdinalIgnoreCase);

    private static bool IsAllowedContentType(string contentType) =>
        contentType.Equals("image/jpeg", StringComparison.OrdinalIgnoreCase) ||
        contentType.Equals("image/png", StringComparison.OrdinalIgnoreCase);

    private static bool ContainsAnimatedPngChunk(ReadOnlySpan<byte> encoded)
    {
        var offset = 8;
        while (offset <= encoded.Length - 12)
        {
            var chunkLength = BinaryPrimitives.ReadUInt32BigEndian(encoded.Slice(offset, 4));
            var remainingBytes = encoded.Length - offset - 12;
            if (chunkLength > (uint)remainingBytes)
            {
                return false;
            }

            var chunkType = encoded.Slice(offset + 4, 4);
            if (chunkType.SequenceEqual("acTL"u8) || chunkType.SequenceEqual("fcTL"u8) ||
                chunkType.SequenceEqual("fdAT"u8))
            {
                return true;
            }

            if (chunkType.SequenceEqual("IEND"u8))
            {
                return false;
            }

            offset += checked((int)chunkLength) + 12;
        }

        return false;
    }

    private static SKMatrix GetOrientationMatrix(SKEncodedOrigin origin, int width, int height) =>
        origin switch
        {
            SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default => new SKMatrix(1, 0, 0, 0, 1, 0, 0, 0, 1),
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, width, 0, 1, 0, 0, 0, 1),
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, width, 0, -1, height, 0, 0, 1),
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, height, 0, 0, 1),
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, height, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, height, -1, 0, width, 0, 0, 1),
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, width, 0, 0, 1),
            _ => throw new InvalidDataException("Unsupported JPEG orientation.")
        };

    private sealed record BoundedInputResult(byte[]? Bytes, ProductImageContentValidationStatus? Status);

    private sealed class BoundedOutputStream(int maximumBytes) : Stream
    {
        private readonly MemoryStream _stream = new();

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _stream.Length;
        public override long Position
        {
            get => _stream.Position;
            set => throw new NotSupportedException();
        }

        public override void Flush() => _stream.Flush();

        public override void Write(byte[] buffer, int offset, int count)
        {
            EnsureCapacity(count);
            _stream.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            EnsureCapacity(buffer.Length);
            _stream.Write(buffer);
        }

        public override ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureCapacity(buffer.Length);
            return _stream.WriteAsync(buffer, cancellationToken);
        }

        public byte[] ToArrayAndClear()
        {
            var result = _stream.ToArray();
            if (_stream.TryGetBuffer(out var segment) && segment.Array is not null)
            {
                Array.Clear(segment.Array);
            }

            _stream.SetLength(0);
            return result;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_stream.TryGetBuffer(out var segment) && segment.Array is not null)
                {
                    Array.Clear(segment.Array);
                }

                _stream.Dispose();
            }

            base.Dispose(disposing);
        }

        private void EnsureCapacity(int count)
        {
            if (count < 0 || count > maximumBytes - _stream.Length)
            {
                throw new ImageOutputLimitExceededException();
            }
        }
    }

    private sealed class ImageOutputLimitExceededException : Exception
    {
    }
}
