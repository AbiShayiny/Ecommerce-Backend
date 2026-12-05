using System.Diagnostics;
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
    public async Task OpensOnlyFinalImagesForReadAndDoesNotChangeStoredBytes()
    {
        var harness = new StorageHarness();
        try
        {
            var storage = harness.CreateStorage();
            storage.ValidateConfiguration();
            var key = storage.GenerateStorageKey();
            var expected = new byte[] { 0xff, 0xd8, 0xff, 0xe0, 1, 2, 3, 4 };
            await using (var source = new MemoryStream(expected, writable: false))
            {
                await storage.StageAsync(key, source, expected.Length, default);
            }

            await storage.PromoteAsync(key, default);
            await using (var opened = await storage.OpenFinalReadAsync(key, default))
            {
                Assert.True(opened.CanRead);
                Assert.True(opened.CanSeek);
                Assert.Equal(expected, await ReadAllAsync(opened));
            }

            Assert.Equal(expected, await File.ReadAllBytesAsync(Path.Combine(harness.Root, "Images", key)));
            Assert.True(File.Exists(Path.Combine(harness.Root, "Images", key)));
        }
        finally
        {
            harness.Dispose();
        }
    }

    [Fact]
    public async Task FinalReadRejectsTraversalAbsoluteSeparatorAndExtensionKeys()
    {
        var harness = new StorageHarness();
        try
        {
            var storage = harness.CreateStorage();
            storage.ValidateConfiguration();
            var invalidKeys = new[]
            {
                "../outside", "..\\outside", "C:\\outside", "/outside",
                "a/b", "a\\b", new string('a', 64) + ".png", new string('A', 64)
            };

            foreach (var key in invalidKeys)
            {
                await Assert.ThrowsAsync<ArgumentException>(() => storage.OpenFinalReadAsync(key, default));
            }
        }
        finally
        {
            harness.Dispose();
        }
    }

    [Fact]
    public async Task FinalReadDoesNotRecreateMissingStorageDirectories()
    {
        var harness = new StorageHarness();
        try
        {
            var storage = harness.CreateStorage();
            storage.ValidateConfiguration();
            var images = Path.Combine(harness.Root, "Images");
            Directory.Delete(images);

            await Assert.ThrowsAsync<ProductImageStorageUnavailableException>(
                () => storage.OpenFinalReadAsync(new string('a', 64), default));

            Assert.False(Directory.Exists(images));
        }
        finally
        {
            harness.Dispose();
        }
    }

    [Fact(Skip = "Windows file symbolic-link creation is privilege-gated; directory reparse points are exercised by the junction test.")]
    public async Task FinalReadRejectsReparsePointLeafWithoutFollowingItsTarget()
    {
        var harness = new StorageHarness();
        try
        {
            var storage = harness.CreateStorage();
            storage.ValidateConfiguration();
            const string key = "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc";
            var target = Path.Combine(harness.Root, "outside-images-target.bin");
            var link = Path.Combine(harness.Root, "Images", key);
            await File.WriteAllTextAsync(target, "synthetic private target");
            File.CreateSymbolicLink(link, target);

            await Assert.ThrowsAsync<ProductImageStorageIntegrityException>(
                () => storage.OpenFinalReadAsync(key, CancellationToken.None));
            Assert.True(File.Exists(link));
            Assert.Equal("synthetic private target", await File.ReadAllTextAsync(target));
        }
        finally
        {
            harness.Dispose();
        }
    }

    [WindowsJunctionFact]
    public async Task FinalReadRejectsReparsePointImagesDirectoryWithoutFollowingJunction()
    {
        var harness = new StorageHarness();
        try
        {
            var storage = harness.CreateStorage();
            storage.ValidateConfiguration();
            var images = Path.Combine(harness.Root, "Images");
            var target = Path.Combine(harness.Root, "junction-target");
            Directory.Delete(images);
            Directory.CreateDirectory(target);
            const string key = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
            var targetImage = Path.Combine(target, key);
            var targetBytes = new byte[] { 0xff, 0xd8, 0xff, 0xe0, 5, 6, 7, 8 };
            await File.WriteAllBytesAsync(targetImage, targetBytes);

            var creation = await CreateDirectoryJunctionAsync(images, target);
            Assert.True(creation.ExitCode == 0,
                $"Directory-junction creation failed (exit {creation.ExitCode}): {creation.Output}");

            try
            {
                Assert.True((File.GetAttributes(images) & FileAttributes.ReparsePoint) != 0);
                await Assert.ThrowsAsync<ProductImageStorageIntegrityException>(
                    () => storage.OpenFinalReadAsync(key, CancellationToken.None));
                Assert.Equal(targetBytes, await File.ReadAllBytesAsync(targetImage));
                Assert.True(Directory.Exists(target));
            }
            finally
            {
                if (Directory.Exists(images) &&
                    (File.GetAttributes(images) & FileAttributes.ReparsePoint) != 0)
                {
                    Directory.Delete(images, recursive: false);
                }
            }
        }
        finally
        {
            harness.Dispose();
        }
    }

    [WindowsJunctionFact]
    public async Task FinalDeletionRejectsReparsePointImagesDirectoryWithoutFollowingJunction()
    {
        var harness = new StorageHarness();
        try
        {
            var storage = harness.CreateStorage();
            storage.ValidateConfiguration();
            var images = Path.Combine(harness.Root, "Images");
            var target = Path.Combine(harness.Root, "junction-target");
            Directory.Delete(images);
            Directory.CreateDirectory(target);
            const string key = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
            var targetImage = Path.Combine(target, key);
            var targetBytes = "synthetic private target"u8.ToArray();
            await File.WriteAllBytesAsync(targetImage, targetBytes);

            var creation = await CreateDirectoryJunctionAsync(images, target);
            Assert.True(creation.ExitCode == 0,
                $"Directory-junction creation failed (exit {creation.ExitCode}): {creation.Output}");

            try
            {
                Assert.True((File.GetAttributes(images) & FileAttributes.ReparsePoint) != 0);
                await Assert.ThrowsAsync<ProductImageStorageUnavailableException>(
                    () => storage.DeleteFinalAsync(key, CancellationToken.None));
                Assert.Equal(targetBytes, await File.ReadAllBytesAsync(targetImage));
            }
            finally
            {
                if (Directory.Exists(images) &&
                    (File.GetAttributes(images) & FileAttributes.ReparsePoint) != 0)
                {
                    Directory.Delete(images, recursive: false);
                }
            }
        }
        finally
        {
            harness.Dispose();
        }
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        return buffer.ToArray();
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

    [Fact(Skip = "Windows file symbolic-link creation is privilege-gated; directory reparse points are exercised by the junction test.")]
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
            File.CreateSymbolicLink(link, target);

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

    private static async Task<(int ExitCode, string Output)> CreateDirectoryJunctionAsync(string junction, string target)
    {
        var arguments = $"/d /c mklink /J \"{junction}\" \"{target}\"";
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe",
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            }
        };
        if (!process.Start())
        {
            return (-1, "The Windows command processor could not be started.");
        }

        var standardOutput = process.StandardOutput.ReadToEndAsync();
        var standardError = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, $"{await standardOutput}{await standardError}".Trim());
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

public sealed class WindowsJunctionFactAttribute : FactAttribute
{
    public WindowsJunctionFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "This reparse-point test creates a Windows directory junction.";
        }
    }
}
