using System.Security.Cryptography;
using System.Text.Json;

namespace Ecommerce_Backend.Application.DTOs.Buyer;

// The tag represents the complete persisted profile, including the account email.
// The repository checks it while holding its account and Buyer update locks.
public static class BuyerProfileVersion
{
    public static byte[] Calculate(BuyerProfileResponse profile) =>
        SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(profile));
}
