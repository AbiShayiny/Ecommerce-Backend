using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Configuration;
using Google.Apis.Auth;
using Google.Apis.Json;
using Google.Apis.Util;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace Ecommerce_Backend.Infrastructure.ExternalServices.Authentication;

public sealed class GoogleIdTokenValidator : IGoogleIdTokenValidator
{
    private const int MaximumCredentialLength = 10_000;
    private const long MaximumUnixTimeSeconds = 253402300799;

    private static readonly TimeSpan IssuedAtTolerance = TimeSpan.FromSeconds(30);
    private static readonly UTF8Encoding StrictUtf8 =
        new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly string[] HeaderNames = { "alg", "kid", "typ", "crit" };

    private static readonly string[] ClaimNames =
    {
        "iss", "aud", "sub", "email", "email_verified", "nonce",
        "iat", "exp", "nbf", "name"
    };

    private readonly string _clientId;

    public GoogleIdTokenValidator(IOptions<GoogleAuthOptions> options)
    {
        _clientId = options.Value.ClientId;

        if (string.IsNullOrWhiteSpace(_clientId))
        {
            throw new InvalidOperationException("Configure GoogleAuth:ClientId.");
        }
    }

    public async Task<GoogleIdTokenVerificationResult?> VerifyAsync(
        string? credential,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(credential) ||
            credential.Length > MaximumCredentialLength ||
            ReadCredentialPayload(credential) is not { } payload)
        {
            return null;
        }

        var issuedAt = DateTimeOffset.FromUnixTimeSeconds(
            payload.GetProperty("iat").GetInt64());
        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(
            payload.GetProperty("exp").GetInt64());
        var verificationTime = DateTimeOffset.UtcNow;

        if (issuedAt > verificationTime.Add(IssuedAtTolerance) ||
            expiresAt <= verificationTime ||
            (payload.TryGetProperty("nbf", out var notBefore) &&
                DateTimeOffset.FromUnixTimeSeconds(notBefore.GetInt64()) > verificationTime))
        {
            return null;
        }

        var settings = new GoogleJsonWebSignature.ValidationSettings
        {
            Audience = new[] { _clientId },
            Clock = new VerificationClock(verificationTime.UtcDateTime),
            IssuedAtClockTolerance = IssuedAtTolerance,
            ExpirationTimeClockTolerance = TimeSpan.Zero
        };

        cancellationToken.ThrowIfCancellationRequested();
        var verificationTask = GoogleJsonWebSignature.ValidateAsync(credential, settings);

        GoogleJsonWebSignature.Payload verified;

        try
        {
            verified = await verificationTask.WaitAsync(cancellationToken);
        }
        catch (InvalidJwtException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Observe a later SDK fault without logging its contents.
            _ = verificationTask.ContinueWith(
                static task => { _ = task.Exception; },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted |
                    TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);

            throw;
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (expiresAt <= DateTimeOffset.UtcNow || !SdkPayloadMatches(payload, verified))
        {
            return null;
        }

        var name = ReadString(payload, "name");

        return new GoogleIdTokenVerificationResult
        {
            GoogleSubjectId = verified.Subject,
            VerifiedEmail = verified.Email,
            Nonce = verified.Nonce,
            GoogleName = string.IsNullOrWhiteSpace(name) ? null : name
        };
    }

    private JsonElement? ReadCredentialPayload(string credential)
    {
        var segments = credential.Split('.', 4);

        if (segments.Length != 3 ||
            segments[0].Length == 0 ||
            segments[1].Length == 0 ||
            segments[2].Length == 0)
        {
            return null;
        }

        try
        {
            var headerJson = StrictUtf8.GetString(DecodeSegment(segments[0]));
            var payloadJson = StrictUtf8.GetString(DecodeSegment(segments[1]));
            _ = DecodeSegment(segments[2]);

            var header = ParseStrictObject(headerJson, HeaderNames);
            var payload = ParseStrictObject(payloadJson, ClaimNames);
            var keyId = ReadString(header, "kid");
            var issuer = ReadString(payload, "iss");

            if (ReadString(header, "alg") != "RS256" ||
                string.IsNullOrWhiteSpace(keyId) ||
                header.TryGetProperty("crit", out _) ||
                (header.TryGetProperty("typ", out var type) &&
                    type.ValueKind != JsonValueKind.String) ||
                issuer is not ("accounts.google.com" or "https://accounts.google.com") ||
                !string.Equals(ReadString(payload, "aud"), _clientId, StringComparison.Ordinal) ||
                string.IsNullOrWhiteSpace(ReadString(payload, "sub")) ||
                string.IsNullOrWhiteSpace(ReadString(payload, "email")) ||
                string.IsNullOrWhiteSpace(ReadString(payload, "nonce")) ||
                !payload.TryGetProperty("email_verified", out var emailVerified) ||
                emailVerified.ValueKind != JsonValueKind.True ||
                !HasValidTimestamp(payload, "iat") ||
                !HasValidTimestamp(payload, "exp") ||
                (payload.TryGetProperty("nbf", out _) && !HasValidTimestamp(payload, "nbf")) ||
                (payload.TryGetProperty("name", out var name) &&
                    name.ValueKind is not (JsonValueKind.String or JsonValueKind.Null)))
            {
                return null;
            }

            // Preflight the SDK's deserialization of this exact token locally.
            // Keep these parsing catches separate from Google key retrieval.
            var sdkHeader = NewtonsoftJsonSerializer.Instance
                .Deserialize<GoogleJsonWebSignature.Header>(headerJson);
            var sdkPayload = NewtonsoftJsonSerializer.Instance
                .Deserialize<GoogleJsonWebSignature.Payload>(payloadJson);

            return sdkHeader is not null &&
                sdkHeader.Algorithm == "RS256" &&
                string.Equals(sdkHeader.KeyId, keyId, StringComparison.Ordinal) &&
                sdkPayload is not null &&
                SdkPayloadMatches(payload, sdkPayload)
                ? payload
                : null;
        }
        catch (FormatException)
        {
            return null;
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
        catch (Newtonsoft.Json.JsonException)
        {
            return null;
        }
    }

    private static bool SdkPayloadMatches(
        JsonElement signedPayload,
        GoogleJsonWebSignature.Payload sdkPayload)
    {
        return string.Equals(sdkPayload.Issuer, ReadString(signedPayload, "iss"),
                StringComparison.Ordinal) &&
            sdkPayload.Audience is string audience &&
            string.Equals(audience, ReadString(signedPayload, "aud"),
                StringComparison.Ordinal) &&
            string.Equals(sdkPayload.Subject, ReadString(signedPayload, "sub"),
                StringComparison.Ordinal) &&
            string.Equals(sdkPayload.Email, ReadString(signedPayload, "email"),
                StringComparison.Ordinal) &&
            sdkPayload.EmailVerified &&
            string.Equals(sdkPayload.Nonce, ReadString(signedPayload, "nonce"),
                StringComparison.Ordinal) &&
            sdkPayload.IssuedAtTimeSeconds == signedPayload.GetProperty("iat").GetInt64() &&
            sdkPayload.ExpirationTimeSeconds == signedPayload.GetProperty("exp").GetInt64() &&
            sdkPayload.NotBeforeTimeSeconds ==
                (signedPayload.TryGetProperty("nbf", out var notBefore)
                    ? notBefore.GetInt64()
                    : (long?)null);
    }

    private static byte[] DecodeSegment(string segment)
    {
        var bytes = WebEncoders.Base64UrlDecode(segment);

        if (!string.Equals(
                WebEncoders.Base64UrlEncode(bytes), segment, StringComparison.Ordinal))
        {
            throw new FormatException("Invalid compact JWT encoding.");
        }

        return bytes;
    }

    private static JsonElement ParseStrictObject(string json, string[] canonicalNames)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException("Expected a JWT JSON object.");
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            foreach (var property in root.EnumerateObject())
            {
                var name = property.Name;
                var canonicalName = Array.Find(
                    canonicalNames,
                    candidate => string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase));

                if (!seen.Add(name) ||
                    name.StartsWith('$') ||
                    (canonicalName is not null &&
                        !string.Equals(name, canonicalName, StringComparison.Ordinal)))
                {
                    throw new FormatException("Ambiguous JWT property name.");
                }

                if (property.Value.ValueKind == JsonValueKind.String)
                {
                    // Materialize strings now so invalid Unicode escapes fail locally.
                    _ = property.Value.GetString();
                }
            }
        }
        catch (InvalidOperationException)
        {
            throw new FormatException("Invalid JWT JSON string.");
        }

        return root.Clone();
    }

    private static string? ReadString(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var value) &&
            value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static bool HasValidTimestamp(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var value) &&
            value.ValueKind == JsonValueKind.Number &&
            value.TryGetInt64(out var seconds) &&
            seconds is >= 0 and <= MaximumUnixTimeSeconds;
    }

    private sealed class VerificationClock : IClock
    {
        public VerificationClock(DateTime utcNow)
        {
            UtcNow = utcNow;
        }

        public DateTime Now => UtcNow.ToLocalTime();

        public DateTime UtcNow { get; }
    }
}
