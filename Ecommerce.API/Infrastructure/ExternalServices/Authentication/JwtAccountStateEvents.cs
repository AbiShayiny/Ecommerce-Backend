
using System;
using System.Text.Json;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Ecommerce_Backend.Infrastructure.ExternalServices.Authentication;

public sealed class JwtAccountStateEvents(
    IJwtAccountStateReader accountStateReader,
    IAuthSessionService authSessionService,
    IJwtAccountStateStore supplierAccountStateStore) : JwtBearerEvents
{
    public override async Task TokenValidated(TokenValidatedContext context)
    {
        if (context.SecurityToken is not JsonWebToken token ||
            !TryReadSessionClaims(token, out var userId, out var role, out var sessionId) ||
            !TryReadTokenVersion(token, out var tokenVersion))
        {
            context.Fail("The JWT authentication claims are invalid.");
            return;
        }

        var cancellationToken = context.HttpContext.RequestAborted;

        try
        {
            var validSession = await authSessionService.ValidateSessionAsync(
                sessionId, userId, role, cancellationToken);

            if (!validSession)
            {
                context.Fail("The authentication session is no longer valid.");
                return;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            context.Fail("Authentication session validation failed.");
            return;
        }

        var state = await accountStateReader.CheckAsync(
            userId, tokenVersion, cancellationToken);

        switch (state)
        {
            case JwtAccountState.Current:
                if (string.Equals(role, UserRoles.Supplier, StringComparison.Ordinal))
                {
                    try
                    {
                        var supplierIsCurrent =
                            await supplierAccountStateStore.IsActiveAsync(userId, cancellationToken) &&
                            await supplierAccountStateStore.HasExactlySupplierRoleAsync(userId, cancellationToken) &&
                            await supplierAccountStateStore.GetSupplierApprovalStatusAsync(userId, cancellationToken)
                                == SupplierApprovalStatus.Approved;
                        if (!supplierIsCurrent)
                        {
                            context.Fail("The Supplier account is no longer eligible.");
                            return;
                        }
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception)
                    {
                        context.Fail("The Supplier account state could not be verified.");
                        return;
                    }
                }

                context.HttpContext.Features.Set(
                    new AuthenticatedJwtAccount(userId, tokenVersion));
                break;

            case JwtAccountState.DatabaseUnavailable:
                context.Fail(new AccountStateUnavailableException());
                break;

            default:
                context.Fail("The JWT account state is no longer valid.");
                break;
        }
    }

    public override Task Challenge(JwtBearerChallengeContext context)
    {
        if (context.AuthenticateFailure is not AccountStateUnavailableException)
        {
            return base.Challenge(context);
        }

        context.HandleResponse();
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;

        return context.Response.WriteAsJsonAsync(
            new ProblemDetails
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = "Authentication is temporarily unavailable."
            },
            options: null,
            contentType: "application/problem+json",
            cancellationToken: context.HttpContext.RequestAborted);
    }

    private static bool TryReadSessionClaims(
        JsonWebToken token,
        out Guid userId,
        out string role,
        out Guid sessionId)
    {
        userId = Guid.Empty;
        role = string.Empty;
        sessionId = Guid.Empty;

        try
        {
            using var payload = JsonDocument.Parse(
                Base64UrlEncoder.DecodeBytes(token.EncodedPayload));

            var root = payload.RootElement;

            return root.ValueKind == JsonValueKind.Object &&
                TryReadUniqueStringClaim(root, JwtOptions.SubjectClaimType, out var subject) &&
                subject.Length == 36 &&
                Guid.TryParseExact(subject, "D", out userId) &&
                userId != Guid.Empty &&
                TryReadUniqueStringClaim(root, JwtOptions.RoleClaimType, out role) &&
                TryReadUniqueStringClaim(root, JwtOptions.SessionClaimType, out var sid) &&
                sid.Length == 36 &&
                Guid.TryParseExact(sid, "D", out sessionId) &&
                sessionId != Guid.Empty;
        }
        catch (Exception exception) when (
            exception is FormatException or JsonException or InvalidOperationException)
        {
            return false;
        }
    }

    private static bool TryReadUniqueStringClaim(
        JsonElement payload,
        string name,
        out string value)
    {
        value = string.Empty;
        var found = false;

        foreach (var property in payload.EnumerateObject())
        {
            if (!string.Equals(
                property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (found ||
                property.Name != name ||
                property.Value.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(property.Value.GetString()))
            {
                return false;
            }

            value = property.Value.GetString()!;
            found = true;
        }

        return found;
    }

    private static bool TryReadTokenVersion(
        JsonWebToken token,
        out long version)
    {
        version = 0;

        try
        {
            using var payload = JsonDocument.Parse(
                Base64UrlEncoder.DecodeBytes(token.EncodedPayload));

            var found = false;

            foreach (var property in payload.RootElement.EnumerateObject())
            {
                if (!property.NameEquals(JwtOptions.TokenVersionClaimType))
                {
                    continue;
                }

                if (found ||
                    property.Value.ValueKind != JsonValueKind.Number ||
                    !property.Value.TryGetInt64(out version) ||
                    version < 0 ||
                    property.Value.GetRawText().Any(
                        character => character is < '0' or > '9'))
                {
                    return false;
                }

                found = true;
            }

            return found;
        }
        catch (Exception exception) when (
            exception is FormatException or JsonException or InvalidOperationException)
        {
            return false;
        }
    }

    private sealed class AccountStateUnavailableException : Exception
    {
    }
}
