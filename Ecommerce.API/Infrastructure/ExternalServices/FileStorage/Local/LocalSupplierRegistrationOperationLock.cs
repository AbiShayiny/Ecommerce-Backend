using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Microsoft.Extensions.Options;

namespace Ecommerce_Backend.Infrastructure.ExternalServices.FileStorage.Local;

/// <summary>
/// Windows processes must share the same local root and follow this locking protocol.
/// This primitive does not provide cross-host or unverified shared-filesystem coordination.
/// </summary>
public sealed class LocalSupplierRegistrationOperationLock : ISupplierRegistrationOperationLock
{
    private const int SharingViolationHResult = unchecked((int)0x80070020);
    private static readonly object IssuerIdentity = new();
    private readonly string _root;
    private readonly string _locks;

    public LocalSupplierRegistrationOperationLock(
        IOptions<SupplierIdentityDocumentStorageOptions> options, IWebHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(environment);
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Registration operation locks require Windows local storage.");
        }

        if (!SupplierIdentityDocumentStorageOptions.IsValidRootPath(
            options.Value.RootPath, environment.ContentRootPath, environment.WebRootPath))
        {
            throw new ArgumentException("Configure an absolute private storage root outside the application and web roots.");
        }

        _root = Path.GetFullPath(options.Value.RootPath);
        _locks = Path.GetFullPath(Path.Combine(_root, "Locks"));
        if (!SupplierIdentityDocumentStorageOptions.IsWithin(_root, _locks))
        {
            throw new ArgumentException("Invalid operation lock directory.");
        }
    }

    public bool IsCurrentOwner(SupplierRegistrationOperationLockToken token)
    {
        return token is not null && token.IsActiveFor(IssuerIdentity);
    }

    public ValueTask<SupplierRegistrationOperationLockLease?> TryAcquireAsync(Guid operationId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (operationId == Guid.Empty)
        {
            throw new ArgumentException("An operation ID is required.", nameof(operationId));
        }

        // Creation occurs on acquisition, inheriting the approved private root ACLs.
        // Restrictive ACLs are required: path checks cannot prevent hostile local path replacement.
        foreach (var directory in new[] { _root, _locks })
        {
            EnsureSafePath(directory);
            Directory.CreateDirectory(directory);
            EnsureSafePath(directory);
        }

        var path = Path.GetFullPath(Path.Combine(_locks, $"operation-{operationId:N}.lock"));
        if (!SupplierIdentityDocumentStorageOptions.IsWithin(_locks, path))
        {
            throw new ArgumentException("Invalid operation lock path.");
        }

        EnsureSafePath(path);
        cancellationToken.ThrowIfCancellationRequested();
        FileStream stream;
        try
        {
            stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite,
                FileShare.None, bufferSize: 1, FileOptions.None);
        }
        catch (IOException exception) when (exception.HResult == SharingViolationHResult)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult<SupplierRegistrationOperationLockLease?>(null);
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureSafePath(path);
            return ValueTask.FromResult<SupplierRegistrationOperationLockLease?>(
                new SupplierRegistrationOperationLockLease(operationId, IssuerIdentity, stream));
        }
        catch
        {
            stream.Dispose();
            throw;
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
                    throw new IOException("Symbolic links and reparse points are not permitted in operation lock paths.");
                }
            }
            catch (FileNotFoundException)
            {
                // Missing leaf paths may be created; all existing ancestors are checked.
            }
            catch (DirectoryNotFoundException)
            {
                // Missing directories may be created below the approved root.
            }
        }
    }

}
