using System.Security.Cryptography;
using System.Text;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Review;

// Versioned, length-prefixed fields avoid ambiguity between distinct requests. This is a
// request fingerprint, not an authentication token; ownership is checked separately.
internal static class ReviewOperationBinding
{
    internal static byte[] Create(Guid buyerId, Guid orderId, int productId, int rating, string? comment) =>
        Hash("create", buyerId, orderId, productId, null, rating, comment, null);

    internal static byte[] Update(Guid buyerId, long reviewId, int rating, string? comment, long versionTicks) =>
        Hash("update", buyerId, null, null, reviewId, rating, comment, versionTicks);

    internal static byte[] Delete(Guid buyerId, long reviewId, long versionTicks) =>
        Hash("delete", buyerId, null, null, reviewId, null, null, versionTicks);

    private static byte[] Hash(string action, Guid buyerId, Guid? orderId, int? productId,
        long? reviewId, int? rating, string? comment, long? versionTicks)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(1); // fingerprint format version
            writer.Write(action);
            writer.Write(buyerId.ToByteArray());
            WriteOptional(writer, orderId?.ToString("D"));
            WriteOptional(writer, productId?.ToString(System.Globalization.CultureInfo.InvariantCulture));
            WriteOptional(writer, reviewId?.ToString(System.Globalization.CultureInfo.InvariantCulture));
            WriteOptional(writer, rating?.ToString(System.Globalization.CultureInfo.InvariantCulture));
            WriteOptional(writer, comment);
            WriteOptional(writer, versionTicks?.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        return SHA256.HashData(stream.GetBuffer().AsSpan(0, checked((int)stream.Length)));
    }

    private static void WriteOptional(BinaryWriter writer, string? value)
    {
        writer.Write(value is not null);
        if (value is not null) writer.Write(value);
    }
}
