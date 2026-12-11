using Ecommerce_Backend.Application.Services.Implementations.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class ProductImageContentReaderTests
{
    [Theory]
    [InlineData("image/jpeg", new byte[] { 0xff, 0xd8, 0xff, 0x00, 0x01, 0x02, 0x03, 0x04 })]
    [InlineData("image/png", new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })]
    public async Task ReadsSupportedStoredImageSignaturesWithoutTakingStreamOwnership(
        string expectedContentType,
        byte[] bytes)
    {
        var stream = new TrackingMemoryStream(bytes);
        var reader = CreateReader(stream);

        var result = await reader.ReadAsync(new string('a', 64), default);

        Assert.Equal(ProductImageContentReadStatus.Retrieved, result.Status);
        Assert.Equal(expectedContentType, result.ContentType);
        Assert.Same(stream, result.Content);
        Assert.Equal(0, stream.Position);
        Assert.False(stream.WasDisposed);
        await result.Content!.DisposeAsync();
        Assert.True(stream.WasDisposed);
    }

    [Theory]
    [InlineData(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 })]
    [InlineData(new byte[] { 0xff, 0xd8, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 })]
    public async Task RejectsUnsupportedOrMismatchedSignaturesAndDisposesStream(byte[] bytes)
    {
        var stream = new TrackingMemoryStream(bytes);
        var result = await CreateReader(stream).ReadAsync(new string('b', 64), default);

        Assert.Equal(ProductImageContentReadStatus.StoredContentInvalid, result.Status);
        Assert.Null(result.Content);
        Assert.True(stream.WasDisposed);
    }

    [Fact]
    public async Task RejectsOversizedStoredContentAndDisposesStream()
    {
        var bytes = new byte[ProductImageContentReader.MaximumPersistedImageBytes + 1];
        bytes[0] = 0xff;
        bytes[1] = 0xd8;
        bytes[2] = 0xff;
        var stream = new TrackingMemoryStream(bytes);
        try
        {
            var result = await CreateReader(stream).ReadAsync(new string('c', 64), default);

            Assert.Equal(ProductImageContentReadStatus.StoredContentInvalid, result.Status);
            Assert.True(stream.WasDisposed);
        }
        finally
        {
            Array.Clear(bytes);
        }
    }

    [Fact]
    public async Task CancellationDuringSignatureReadDisposesOpenedStream()
    {
        var stream = new BlockingReadStream();
        var reader = CreateReader(stream);
        using var cancellation = new CancellationTokenSource();

        var operation = reader.ReadAsync(new string('d', 64), cancellation.Token);
        await stream.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
        Assert.True(stream.WasDisposed);
    }

    [Fact]
    public async Task StorageFailureReturnsSanitizedUnavailableResult()
    {
        var storage = new FakeStorage(null, new ProductImageStorageUnavailableException());
        var reader = new ProductImageContentReader(storage, NullLogger<ProductImageContentReader>.Instance);

        var result = await reader.ReadAsync(new string('e', 64), default);

        Assert.Equal(ProductImageContentReadStatus.StorageUnavailable, result.Status);
        Assert.Null(result.Content);
    }

    [Fact]
    public async Task UnexpectedOpenFailureReturnsFailedResultWithoutLeakingTheException()
    {
        var storage = new FakeStorage(null, new InvalidOperationException("synthetic private failure"));
        var reader = new ProductImageContentReader(storage, NullLogger<ProductImageContentReader>.Instance);

        var result = await reader.ReadAsync(new string('f', 64), default);

        Assert.Equal(ProductImageContentReadStatus.Failed, result.Status);
        Assert.Null(result.Content);
        Assert.Null(result.ContentType);
    }

    private static ProductImageContentReader CreateReader(Stream stream) => new(
        new FakeStorage(stream), NullLogger<ProductImageContentReader>.Instance);

    private sealed class FakeStorage(Stream? finalStream, Exception? openFailure = null) : IProductImageStorage
    {
        public Task<Stream> OpenFinalReadAsync(string storageKey, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (openFailure is not null)
            {
                throw openFailure;
            }

            return Task.FromResult(finalStream ?? throw new FileNotFoundException());
        }

        public string GenerateStorageKey() => throw new NotSupportedException();
        public void ValidateConfiguration() => throw new NotSupportedException();
        public Task StageAsync(string storageKey, Stream source, long maximumBytes, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<Stream> OpenStagedReadAsync(string storageKey, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task PromoteAsync(string storageKey, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task DeleteStagedAsync(string storageKey, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task DeleteFinalAsync(string storageKey, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class TrackingMemoryStream(byte[] bytes) : MemoryStream(bytes, writable: false)
    {
        public bool WasDisposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            WasDisposed = true;
            base.Dispose(disposing);
        }
    }

    private sealed class BlockingReadStream : Stream
    {
        public TaskCompletionSource ReadStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool WasDisposed { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => 8;
        public override long Position { get; set; }
        public override void Flush() => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            ReadStarted.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }

        protected override void Dispose(bool disposing)
        {
            WasDisposed = true;
            base.Dispose(disposing);
        }
    }
}
