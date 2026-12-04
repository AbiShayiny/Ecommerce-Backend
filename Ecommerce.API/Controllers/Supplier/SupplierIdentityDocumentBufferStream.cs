using System.Security.Cryptography;

namespace Ecommerce_Backend.Controllers.Supplier;

/// <summary>Clears the verified in-memory document once ASP.NET Core finishes or aborts the response.</summary>
internal sealed class SupplierIdentityDocumentBufferStream : MemoryStream
{
    private readonly byte[] _buffer;
    private bool _cleared;

    internal SupplierIdentityDocumentBufferStream(byte[] buffer) : base(buffer, writable: false)
    {
        _buffer = buffer ?? throw new ArgumentNullException(nameof(buffer));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ClearBuffer();
        }

        base.Dispose(disposing);
    }

    public override ValueTask DisposeAsync()
    {
        ClearBuffer();
        return base.DisposeAsync();
    }

    private void ClearBuffer()
    {
        if (_cleared)
        {
            return;
        }

        CryptographicOperations.ZeroMemory(_buffer);
        _cleared = true;
    }
}
