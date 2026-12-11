using System.Security.Cryptography;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Microsoft.Extensions.Options;

namespace Ecommerce_Backend.Infrastructure.ExternalServices.FileStorage.Local;

public sealed class LocalSupplierIdentityDocumentStorage : ISupplierIdentityDocumentStorage
{
    private const long MaximumDocumentSizeBytes = 5_242_880;
    private const int BufferSize = 81_920;
    private readonly string _root;
    private readonly string _staging;
    private readonly string _documents;

    public LocalSupplierIdentityDocumentStorage(
        IOptions<SupplierIdentityDocumentStorageOptions> options, IWebHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(environment);
        if (!SupplierIdentityDocumentStorageOptions.IsValidRootPath(
            options.Value.RootPath, environment.ContentRootPath, environment.WebRootPath))
        {
            throw new ArgumentException("Configure an absolute private storage root outside the application and web roots.");
        }

        _root = Path.GetFullPath(options.Value.RootPath);
        _staging = Path.Combine(_root, "Staging");
        _documents = Path.Combine(_root, "Documents");
        EnsureDirectories();
    }

    public Task<SupplierIdentityDocumentStorageState> InspectAsync(string storageKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateKey(storageKey);
        EnsureInspectionDirectories();
        var stagedPath = GetPath(_staging, storageKey);
        var partialPath = Path.GetFullPath(Path.Combine(_staging, storageKey + ".partial"));
        var staged = InspectFile(stagedPath, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var partial = InspectFile(partialPath, cancellationToken);
        EnsureInspectionDirectories();
        cancellationToken.ThrowIfCancellationRequested();

        // Separate observations: only cooperating workflows are serialized by the caller's lock.
        var state = (staged, partial) switch
        {
            (false, false) => SupplierIdentityDocumentStorageState.Absent,
            (false, true) => SupplierIdentityDocumentStorageState.PartialOnly,
            (true, false) => SupplierIdentityDocumentStorageState.StagedOnly,
            (true, true) => SupplierIdentityDocumentStorageState.Both
        };
        return Task.FromResult(state);
    }

    public Task<SupplierIdentityDocumentPromotionState> InspectPromotionStateAsync(
        string storageKey,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateKey(storageKey);
        EnsurePromotionInspectionDirectories();

        var state = SupplierIdentityDocumentPromotionState.None;
        if (InspectPromotionFile(_staging, storageKey, partial: false, cancellationToken))
        {
            state |= SupplierIdentityDocumentPromotionState.Staged;
        }

        if (InspectPromotionFile(_staging, storageKey, partial: true, cancellationToken))
        {
            state |= SupplierIdentityDocumentPromotionState.Partial;
        }

        if (InspectPromotionFile(_documents, storageKey, partial: false, cancellationToken))
        {
            state |= SupplierIdentityDocumentPromotionState.Final;
        }

        EnsurePromotionInspectionDirectories();
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(state);
    }

    private bool InspectFile(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!SupplierIdentityDocumentStorageOptions.IsWithin(_staging, path))
        {
            throw new ArgumentException("Invalid document inspection path.");
        }

        EnsureInspectionDirectories();
        EnsureSafePath(path);
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
            {
                throw new IOException("Document inspection requires a regular non-reparse file.");
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: 1, FileOptions.None);
            EnsureSafePath(path);
            cancellationToken.ThrowIfCancellationRequested();
            return true;
        }
        catch (FileNotFoundException)
        {
            // Only a missing leaf is absence; missing or inaccessible infrastructure must fail.
            EnsureInspectionDirectories();
            cancellationToken.ThrowIfCancellationRequested();
            return false;
        }
    }

    private void EnsureInspectionDirectories()
    {
        foreach (var directory in new[] { _root, _staging })
        {
            EnsureSafePath(directory);
            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(directory);
            }
            catch (FileNotFoundException exception)
            {
                throw new DirectoryNotFoundException("Required document storage infrastructure is missing.", exception);
            }

            if ((attributes & FileAttributes.Directory) == 0 || (attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException("Required document storage infrastructure is not a safe directory.");
            }
        }
    }

    private void EnsurePromotionInspectionDirectories()
    {
        foreach (var directory in new[] { _root, _staging, _documents })
        {
            EnsureSafePath(directory);
            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(directory);
            }
            catch (FileNotFoundException exception)
            {
                throw new DirectoryNotFoundException("Required document storage infrastructure is missing.", exception);
            }

            if ((attributes & FileAttributes.Directory) == 0 || (attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException("Required document storage infrastructure is not a safe directory.");
            }
        }
    }

    private bool InspectPromotionFile(
        string directory,
        string key,
        bool partial,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = partial
            ? Path.GetFullPath(Path.Combine(directory, key + ".partial"))
            : GetPath(directory, key);
        if (!SupplierIdentityDocumentStorageOptions.IsWithin(directory, path))
        {
            throw new ArgumentException("Invalid document storage key.");
        }

        EnsureSafePath(path);
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
            {
                throw new IOException("Document storage contains an unsafe file entry.");
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: 1, FileOptions.None);
            EnsureSafePath(path);
            cancellationToken.ThrowIfCancellationRequested();
            return true;
        }
        catch (FileNotFoundException)
        {
            EnsurePromotionInspectionDirectories();
            cancellationToken.ThrowIfCancellationRequested();
            return false;
        }
    }

    public string GenerateStorageKey()
    {
        return Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
    }

    public async Task<string> StageAsync(Stream source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        var key = GenerateStorageKey();
        await StageAsync(key, source, cancellationToken);
        return key;
    }

    public async Task StageAsync(string reservedStorageKey, Stream source, CancellationToken cancellationToken)
    {
        ValidateKey(reservedStorageKey);
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        if (!source.CanRead)
        {
            throw new ArgumentException("The source stream must be readable.", nameof(source));
        }

        EnsureDirectories();
        var stagedPath = GetPath(_staging, reservedStorageKey);
        var temporaryPath = Path.Combine(_staging, reservedStorageKey + ".partial");
        EnsureSafePath(temporaryPath);
        if (File.Exists(stagedPath))
        {
            throw new IOException("A staged document already exists for this storage key.");
        }

        var created = false;
        try
        {
            await using (var output = new FileStream(temporaryPath, new FileStreamOptions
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
                int count;
                while ((count = await source.ReadAsync(buffer.AsMemory(), cancellationToken)) != 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (count > MaximumDocumentSizeBytes - total)
                    {
                        throw new InvalidDataException("The NIC document exceeds 5 MB.");
                    }

                    await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                    total += count;
                }

                if (total == 0)
                {
                    throw new InvalidDataException("The NIC document must not be empty.");
                }

                await output.FlushAsync(cancellationToken);
                output.Flush(flushToDisk: true);
                if (output.Length != total)
                {
                    throw new IOException("The NIC document write was incomplete.");
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            EnsureSafePath(temporaryPath);
            EnsureSafePath(stagedPath);
            File.Move(temporaryPath, stagedPath, overwrite: false);
        }
        catch (Exception failure)
        {
            if (created)
            {
                try
                {
                    EnsureSafePath(temporaryPath);
                    File.Delete(temporaryPath);
                }
                catch (Exception cleanupFailure)
                {
                    throw new AggregateException("Staging and partial-file cleanup failed.", failure, cleanupFailure);
                }
            }

            throw;
        }
    }

    public Task<Stream> OpenStagedReadAsync(string storageKey, CancellationToken cancellationToken)
    {
        return OpenAsync(_staging, storageKey, cancellationToken);
    }

    public Task<Stream> OpenReadAsync(string storageKey, CancellationToken cancellationToken)
    {
        return OpenAsync(_documents, storageKey, cancellationToken);
    }

    public Task PromoteAsync(string storageKey, CancellationToken cancellationToken)
    {
        ValidateKey(storageKey);
        cancellationToken.ThrowIfCancellationRequested();
        EnsureDirectories();
        var source = GetPath(_staging, storageKey);
        var destination = GetPath(_documents, storageKey);
        if (File.Exists(destination))
        {
            if (File.Exists(source))
            {
                throw new IOException("Both staged and final documents exist; promotion will not overwrite either file.");
            }

            return Task.CompletedTask;
        }

        try
        {
            File.Move(source, destination, overwrite: false);
        }
        catch (IOException) when (!File.Exists(source) && File.Exists(destination))
        {
            // Another promotion of this same key completed. Never overwrite a final file.
            EnsureSafePath(destination);
        }

        return Task.CompletedTask;
    }

    public Task DeleteStagedAsync(string storageKey, CancellationToken cancellationToken)
    {
        return DeleteFileAsync(_staging, storageKey, cancellationToken);
    }

    public Task DeleteAsync(string storageKey, CancellationToken cancellationToken)
    {
        return DeleteFileAsync(_documents, storageKey, cancellationToken);
    }

    private Task<Stream> OpenAsync(string directory, string storageKey, CancellationToken cancellationToken)
    {
        ValidateKey(storageKey);
        cancellationToken.ThrowIfCancellationRequested();
        EnsureDirectories();
        Stream stream = new FileStream(GetPath(directory, storageKey), new FileStreamOptions
        {
            Mode = FileMode.Open,
            Access = FileAccess.Read,
            Share = FileShare.Read,
            Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
            BufferSize = BufferSize
        });
        return Task.FromResult(stream);
    }

    private Task DeleteFileAsync(string directory, string storageKey, CancellationToken cancellationToken)
    {
        ValidateKey(storageKey);
        cancellationToken.ThrowIfCancellationRequested();
        EnsureDirectories();
        File.Delete(GetPath(directory, storageKey));
        return Task.CompletedTask;
    }

    private string GetPath(string directory, string key)
    {
        ValidateKey(key);
        var path = Path.GetFullPath(Path.Combine(directory, key));
        if (!SupplierIdentityDocumentStorageOptions.IsWithin(directory, path))
        {
            throw new ArgumentException("Invalid document storage key.", nameof(key));
        }

        EnsureSafePath(path);
        return path;
    }

    private static void ValidateKey(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length != 64 || key.Any(character => character is not (>= '0' and <= '9') and not (>= 'a' and <= 'f')))
        {
            throw new ArgumentException("Invalid document storage key.", nameof(key));
        }
    }

    private void EnsureDirectories()
    {
        // ACLs must prevent untrusted local users from changing this directory tree.
        foreach (var directory in new[] { _root, _staging, _documents })
        {
            EnsureSafePath(directory);
            Directory.CreateDirectory(directory);
            EnsureSafePath(directory);
        }
    }

    private static void EnsureSafePath(string path)
    {
        for (string? current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
        {
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                {
                    throw new IOException("Symbolic links and reparse points are not permitted in document storage paths.");
                }
            }
            catch (FileNotFoundException)
            {
                // Missing files may be created; existing ancestors are still checked.
            }
            catch (DirectoryNotFoundException)
            {
                // Missing directories may be created; existing ancestors are still checked.
            }
        }
    }
}
