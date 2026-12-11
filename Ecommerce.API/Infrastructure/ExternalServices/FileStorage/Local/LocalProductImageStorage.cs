using System.Security.Cryptography;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Microsoft.Extensions.Options;

namespace Ecommerce_Backend.Infrastructure.ExternalServices.FileStorage.Local;

public sealed class LocalProductImageStorage(
    IOptions<ProductImageStorageOptions> options,
    IOptions<SupplierIdentityDocumentStorageOptions> supplierDocumentOptions,
    IWebHostEnvironment environment) : IProductImageStorage
{
    private const int BufferSize = 81_920;
    private const string StagingDirectoryName = "Staging";
    private const string ImagesDirectoryName = "Images";

    public string GenerateStorageKey() =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

    public void ValidateConfiguration()
    {
        var paths = GetPaths();
        EnsureDirectories(paths);
    }

    public async Task StageAsync(
        string storageKey,
        Stream source,
        long maximumBytes,
        CancellationToken cancellationToken)
    {
        ValidateKey(storageKey);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumBytes);
        cancellationToken.ThrowIfCancellationRequested();
        if (!source.CanRead)
        {
            throw new ArgumentException("The source stream must be readable.", nameof(source));
        }

        var paths = GetPaths();
        EnsureDirectories(paths);
        var stagedPath = GetPath(paths.Staging, storageKey);
        var partialPath = GetPath(paths.Staging, storageKey + ".partial");
        if (File.Exists(stagedPath) || File.Exists(partialPath))
        {
            throw new ProductImageStorageConflictException();
        }

        var created = false;
        try
        {
            await using (var output = new FileStream(partialPath, new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
                BufferSize = BufferSize
            }))
            {
                created = true;
                var buffer = new byte[BufferSize];
                long total = 0;
                try
                {
                    int count;
                    while ((count = await source.ReadAsync(buffer.AsMemory(), cancellationToken)) != 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (count > maximumBytes - total)
                        {
                            throw new ProductImageEncodedSizeExceededException();
                        }

                        await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                        total += count;
                    }

                    if (total == 0)
                    {
                        throw new InvalidDataException("Product Image must not be empty.");
                    }

                    await output.FlushAsync(cancellationToken);
                    output.Flush(flushToDisk: true);
                    if (output.Length != total)
                    {
                        throw new IOException("Product Image staging write was incomplete.");
                    }
                }
                finally
                {
                    Array.Clear(buffer);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            EnsureSafePath(paths, partialPath);
            EnsureSafePath(paths, stagedPath);
            File.Move(partialPath, stagedPath, overwrite: false);
        }
        catch (ProductImageStorageConflictException)
        {
            throw;
        }
        catch (ProductImageStorageCleanupException)
        {
            throw;
        }
        catch
        {
            if (created)
            {
                try
                {
                    EnsureSafePath(paths, partialPath);
                    File.Delete(partialPath);
                }
                catch (FileNotFoundException)
                {
                    // The partial entry is already absent.
                }
                catch (Exception cleanupFailure)
                {
                    throw new ProductImageStorageCleanupException(cleanupFailure);
                }
            }

            throw;
        }
    }

    public Task<Stream> OpenStagedReadAsync(string storageKey, CancellationToken cancellationToken)
    {
        ValidateKey(storageKey);
        cancellationToken.ThrowIfCancellationRequested();
        var paths = GetPaths();
        EnsureDirectories(paths);
        var path = GetPath(paths.Staging, storageKey);
        EnsureSafeLeaf(paths, path);
        var stream = new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.Open,
            Access = FileAccess.Read,
            Share = FileShare.Read,
            Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
            BufferSize = BufferSize
        });
        try
        {
            EnsureSafeLeaf(paths, path);
            return Task.FromResult<Stream>(stream);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    public Task<Stream> OpenFinalReadAsync(string storageKey, CancellationToken cancellationToken)
    {
        ValidateKey(storageKey);
        cancellationToken.ThrowIfCancellationRequested();
        var paths = GetPaths();
        EnsureExistingReadDirectories(paths);
        var path = GetPath(paths.Images, storageKey);
        EnsureSafeReadLeaf(paths, path);

        FileStream? stream = null;
        try
        {
            stream = new FileStream(path, new FileStreamOptions
            {
                Mode = FileMode.Open,
                Access = FileAccess.Read,
                Share = FileShare.Read | FileShare.Delete,
                Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
                BufferSize = BufferSize
            });
            EnsureSafeReadLeaf(paths, path);
            return Task.FromResult<Stream>(stream);
        }
        catch
        {
            stream?.Dispose();
            throw;
        }
    }

    public Task PromoteAsync(string storageKey, CancellationToken cancellationToken)
    {
        ValidateKey(storageKey);
        cancellationToken.ThrowIfCancellationRequested();
        var paths = GetPaths();
        EnsureDirectories(paths);
        var source = GetPath(paths.Staging, storageKey);
        var destination = GetPath(paths.Images, storageKey);
        EnsureSafeLeaf(paths, source);
        EnsureSafeLeaf(paths, destination, allowMissing: true);
        if (File.Exists(destination))
        {
            throw new ProductImageStorageConflictException();
        }

        File.Move(source, destination, overwrite: false);
        EnsureSafeLeaf(paths, destination);
        return Task.CompletedTask;
    }

    public Task DeleteStagedAsync(string storageKey, CancellationToken cancellationToken)
    {
        ValidateKey(storageKey);
        cancellationToken.ThrowIfCancellationRequested();
        var paths = GetPaths();
        EnsureDirectories(paths);
        DeleteIfPresent(GetPath(paths.Staging, storageKey));
        DeleteIfPresent(GetPath(paths.Staging, storageKey + ".partial"));
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    public Task DeleteFinalAsync(string storageKey, CancellationToken cancellationToken)
    {
        ValidateKey(storageKey);
        cancellationToken.ThrowIfCancellationRequested();
        var paths = GetPaths();
        EnsureDirectories(paths);
        var finalPath = GetPath(paths.Images, storageKey);
        EnsureSafeLeaf(paths, finalPath, allowMissing: true);
        DeleteIfPresent(finalPath);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    private Paths GetPaths()
    {
        if (!ProductImageStorageOptions.TryGetValidatedRootPath(
            options.Value.RootPath,
            supplierDocumentOptions.Value.RootPath,
            environment.ContentRootPath,
            environment.WebRootPath,
            out var root))
        {
            throw new ProductImageStorageUnavailableException();
        }

        var paths = new Paths(
            root,
            Path.Combine(root, StagingDirectoryName),
            Path.Combine(root, ImagesDirectoryName));
        if (!ProductImageStorageOptions.IsWithin(root, paths.Staging) ||
            !ProductImageStorageOptions.IsWithin(root, paths.Images) ||
            ProductImageStorageOptions.IsWithin(paths.Staging, paths.Images) ||
            ProductImageStorageOptions.IsWithin(paths.Images, paths.Staging))
        {
            throw new ProductImageStorageUnavailableException();
        }

        return paths;
    }

    private static void EnsureDirectories(Paths paths)
    {
        foreach (var directory in new[] { paths.Root, paths.Staging, paths.Images })
        {
            EnsureSafePath(paths, directory);
            Directory.CreateDirectory(directory);
            EnsureSafePath(paths, directory);
            var attributes = File.GetAttributes(directory);
            if ((attributes & FileAttributes.Directory) == 0 ||
                (attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new ProductImageStorageUnavailableException();
            }
        }
    }

    private static string GetPath(string directory, string key)
    {
        var path = Path.GetFullPath(Path.Combine(directory, key));
        if (!ProductImageStorageOptions.IsWithin(directory, path))
        {
            throw new ArgumentException("Invalid Product Image storage key.", nameof(key));
        }

        return path;
    }

    private static void EnsureSafePath(Paths paths, string path)
    {
        if (!ProductImageStorageOptions.IsWithin(paths.Root, path) &&
            !ProductImageStorageOptions.IsWithin(paths.Staging, path) &&
            !ProductImageStorageOptions.IsWithin(paths.Images, path))
        {
            throw new ProductImageStorageUnavailableException();
        }

        for (string? current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
        {
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                {
                    throw new ProductImageStorageUnavailableException();
                }
            }
            catch (FileNotFoundException)
            {
                // New leaves are allowed; existing ancestors are still checked.
            }
            catch (DirectoryNotFoundException)
            {
                // Directories are created only after their existing ancestors are checked.
            }
        }
    }

    private static void EnsureSafeLeaf(Paths paths, string path, bool allowMissing = false)
    {
        EnsureSafePath(paths, path);
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
            {
                throw new ProductImageStorageUnavailableException();
            }
        }
        catch (FileNotFoundException) when (allowMissing)
        {
            // A destination leaf is expected to be absent before no-overwrite promotion.
        }
    }

    private static void EnsureExistingReadDirectories(Paths paths)
    {
        EnsureSafeReadPath(paths, paths.Root);
        EnsureReadDirectory(paths.Root);
        EnsureSafeReadPath(paths, paths.Images);
        EnsureReadDirectory(paths.Images);
    }

    private static void EnsureReadDirectory(string path)
    {
        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(path);
        }
        catch (FileNotFoundException)
        {
            throw new ProductImageStorageUnavailableException();
        }
        catch (DirectoryNotFoundException)
        {
            throw new ProductImageStorageUnavailableException();
        }

        if ((attributes & FileAttributes.Directory) == 0)
        {
            throw new ProductImageStorageUnavailableException();
        }

        if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
        {
            throw new ProductImageStorageIntegrityException();
        }
    }

    private static void EnsureSafeReadPath(Paths paths, string path)
    {
        if (!ProductImageStorageOptions.IsWithin(paths.Root, path) &&
            !ProductImageStorageOptions.IsWithin(paths.Images, path))
        {
            throw new ProductImageStorageIntegrityException();
        }

        for (string? current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
        {
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                {
                    throw new ProductImageStorageIntegrityException();
                }
            }
            catch (FileNotFoundException)
            {
                // A missing image leaf is handled by the caller as a not-found result.
            }
            catch (DirectoryNotFoundException)
            {
                // The required root and Images directory are checked separately.
            }
        }
    }

    private static void EnsureSafeReadLeaf(Paths paths, string path)
    {
        EnsureSafeReadPath(paths, path);
        var attributes = File.GetAttributes(path);
        if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
        {
            throw new ProductImageStorageIntegrityException();
        }
    }

    private static void ValidateKey(string storageKey)
    {
        ArgumentNullException.ThrowIfNull(storageKey);
        if (storageKey.Length != 64 || storageKey.Any(character =>
                character is not (>= '0' and <= '9') and not (>= 'a' and <= 'f')))
        {
            throw new ArgumentException("Invalid Product Image storage key.", nameof(storageKey));
        }
    }

    private static void DeleteIfPresent(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (FileNotFoundException)
        {
            // Deleting an absent leaf is idempotent.
        }
    }

    private sealed record Paths(string Root, string Staging, string Images);
}
