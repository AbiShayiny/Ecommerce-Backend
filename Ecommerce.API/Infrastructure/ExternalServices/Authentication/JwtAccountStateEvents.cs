using System.Text.Json;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Configuration;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Ecommerce_Backend.Infrastructure.ExternalServices.Authentication;

public sealed class JwtAccountStateEvents(IJwtAccountStateReader accountStateReader) : JwtBearerEvents
{
    public override async Task TokenValidated(TokenValidatedContext context)
    {
        var subject = context.Principal?.FindFirst(JwtOptions.SubjectClaimType)?.Value;

        if (!Guid.TryParse(subject, out var userId) || userId == Guid.Empty ||
            context.SecurityToken is not JsonWebToken token ||
            !TryReadTokenVersion(token, out var tokenVersion))
        {
            context.Fail("The JWT account claims are invalid.");
            return;
        }

        var state = await accountStateReader.CheckAsync(
            userId, tokenVersion, context.HttpContext.RequestAborted);

        switch (state)
        {
            case JwtAccountState.Current:
                context.HttpContext.Features.Set(new AuthenticatedJwtAccount(userId, tokenVersion));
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

    private static bool TryReadTokenVersion(JsonWebToken token, out long version)
    {
        version = 0;
        using var payload = JsonDocument.Parse(Base64UrlEncoder.DecodeBytes(token.EncodedPayload));
        var found = false;

        foreach (var property in payload.RootElement.EnumerateObject())
        {
            if (!property.NameEquals(JwtOptions.TokenVersionClaimType))
            {
                continue;
            }

            if (found || property.Value.ValueKind != JsonValueKind.Number ||
                !property.Value.TryGetInt64(out version) || version < 0 ||
                property.Value.GetRawText().Any(character => character is < '0' or > '9'))
            {
                return false;
            }

            found = true;
        }

        return found;
    }

    private sealed class AccountStateUnavailableException : Exception
    {
    }
}
