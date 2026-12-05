using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Infrastructure.ExternalServices.FileStorage;
using Ecommerce_Backend.Infrastructure.ExternalServices.FileStorage.Local;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class LocalProductImageStorageTests
{
    [Fact]
    public async Task StagesWithinActualByteLimitAndPromotesWithoutChangingBytes()
    {
        var harness = new StorageHarness();
        try
        {
            var storage = harness.CreateStorage();
            storage.ValidateConfiguration();
            var key = storage.GenerateStorageKey();
            Assert.Matches("^[0-9a-f]{64}$", key);
            var expected = new byte[] { 1, 3, 5, 7, 9 };
            await using (var source = new MemoryStream(expected, writable: false))
                await storage.StageAsync(key, source, expected.Length, default);

            var stagedPath = Path.Combine(harness.Root, "Staging", key);
            var finalPath = Path.Combine(harness.Root, "Images", key);
            Assert.True(File.Exists(stagedPath));
            Assert.False(File.Exists(finalPath));
            await storage.PromoteAsync(key, default);
            Assert.False(File.Exists(stagedPath));
            Assert.Equal(expected, await File.ReadAllBytesAsync(finalPath));
        }
        finally
        {
            harness.Dispose();
        }
    }

    [Fact]
    public async Task RejectsActualOversizeAndCleansPartialUpload()
    {
        var harness = new StorageHarness();
        try
        {
            var storage = harness.CreateStorage();
            var key = storage.GenerateStorageKey();
            await using var source = new MemoryStream(new byte[11], writable: false);

            await Assert.ThrowsAsync<ProductImageEncodedSizeExceededException>(
                () => storage.StageAsync(key, source, 10, default));

            Assert.Empty(Directory.GetFiles(Path.Combine(harness.Root, "Staging")));
            Assert.Empty(Directory.GetFiles(Path.Combine(harness.Root, "Images")));
        }
        finally
        {
            harness.Dispose();
        }
    }

    [Fact]
    public async Task ExistingFinalKeyCannotBeOverwritten()
    {
        var harness = new StorageHarness();
        try
        {
            var storage = harness.CreateStorage();
            storage.ValidateConfiguration();
            const string key = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
            var existingPath = Path.Combine(harness.Root, "Images", key);
            var existing = new byte[] { 23, 42 };
            await File.WriteAllBytesAsync(existingPath, existing);
            await using (var source = new MemoryStream(new byte[] { 99, 98, 97 }, writable: false))
                await storage.StageAsync(key, source, 16, default);

            await Assert.ThrowsAsync<ProductImageStorageConflictException>(
                () => storage.PromoteAsync(key, default));

            Assert.Equal(existing, await File.ReadAllBytesAsync(existingPath));
            Assert.True(File.Exists(Path.Combine(harness.Root, "Staging", key)));
            await storage.DeleteStagedAsync(key, default);
            Assert.False(File.Exists(Path.Combine(harness.Root, "Staging", key)));
        }
        finally
        {
            harness.Dispose();
        }
    }

    [Fact]
    public async Task RejectsInvalidKeysAndFailsClosedWhenRootIsUnconfigured()
    {
        var harness = new StorageHarness(productRoot: string.Empty);
        try
        {
            var storage = harness.CreateStorage();
            Assert.Throws<ProductImageStorageUnavailableException>(storage.ValidateConfiguration);
            await Assert.ThrowsAsync<ArgumentException>(() => storage.StageAsync(
                "../outside", new MemoryStream([1]), 10, default));
        }
        finally
        {
            harness.Dispose();
        }
    }

    [Fact]
    public async Task CancellationBeforeStagingCreatesNoPartialOrFinalFile()
    {
        var harness = new StorageHarness();
        try
        {
            var storage = harness.CreateStorage();
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            await using var source = new MemoryStream(new byte[] { 1, 2, 3 }, writable: false);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => storage.StageAsync(
                storage.GenerateStorageKey(), source, 10, cancellation.Token));

            Assert.False(Directory.Exists(harness.Root));
        }
        finally
        {
            harness.Dispose();
        }
    }

    [Fact]
    public async Task FinalDeletionRejectsReparsePointLeaves()
    {
        var harness = new StorageHarness();
        try
        {
            var storage = harness.CreateStorage();
            storage.ValidateConfiguration();
            const string key = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
            var target = Path.Combine(harness.Root, "outside-images-target.txt");
            var link = Path.Combine(harness.Root, "Images", key);
            await File.WriteAllTextAsync(target, "preserve this file");
            try
            {
                File.CreateSymbolicLink(link, target);
            }
            catch (Exception failure) when (failure is UnauthorizedAccessException or PlatformNotSupportedException or IOException)
            {
                // Symlink creation is permission-gated on some Windows hosts; the production guard remains active.
                return;
            }

            await Assert.ThrowsAsync<ProductImageStorageUnavailableException>(
                () => storage.DeleteFinalAsync(key, CancellationToken.None));
            Assert.True(File.Exists(link));
            Assert.Equal("preserve this file", await File.ReadAllTextAsync(target));
        }
        finally
        {
            harness.Dispose();
        }
    }

    private sealed class StorageHarness : IDisposable
    {
        private readonly string _name = $"ProductImageStorageTests_{Guid.NewGuid():N}";
        private readonly string _supplierRoot = Path.Combine(Path.GetTempPath(), $"SupplierDocs_{Guid.NewGuid():N}");
        private readonly string _appRoot = Path.Combine(Path.GetTempPath(), $"ProductImageApp_{Guid.NewGuid():N}");
        private readonly string? _overrideRoot;

        internal StorageHarness(string? productRoot = null)
        {
            _overrideRoot = productRoot;
            Root = productRoot ?? Path.Combine(Path.GetTempPath(), _name);
        }

        internal string Root { get; }

        internal LocalProductImageStorage CreateStorage()
        {
            var environment = new TestWebHostEnvironment
            {
                ContentRootPath = _appRoot,
                WebRootPath = Path.Combine(_appRoot, "wwwroot")
            };
            return new LocalProductImageStorage(
                Options.Create(new ProductImageStorageOptions { RootPath = Root }),
                Options.Create(new SupplierIdentityDocumentStorageOptions { RootPath = _supplierRoot }),
                environment);
        }

        public void Dispose()
        {
            if (_overrideRoot is not null || !Directory.Exists(Root)) return;
            var expectedParent = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
            if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(Root)), expectedParent, StringComparison.OrdinalIgnoreCase) ||
                !Path.GetFileName(Root).StartsWith("ProductImageStorageTests_", StringComparison.Ordinal) ||
                !Guid.TryParseExact(Path.GetFileName(Root)["ProductImageStorageTests_".Length..], "N", out _))
            {
                throw new InvalidOperationException("Refusing to clean a path outside this test's generated private storage root.");
            }

            Directory.Delete(Root, recursive: true);
        }
    }

    private sealed class TestWebHostEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "ProductImageStorageTests";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = string.Empty;
        public string EnvironmentName { get; set; } = "Testing";
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
