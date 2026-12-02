using System;

namespace Ecommerce_Backend.Application.DTOs.Auth;

public sealed record LoginResponse(
    Guid UserId,
    string Role,
    string AccessToken,
    string TokenType,
    int ExpiresIn);
