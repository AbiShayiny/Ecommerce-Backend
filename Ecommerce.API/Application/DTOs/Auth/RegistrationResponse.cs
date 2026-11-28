using System;

namespace Ecommerce_Backend.Application.DTOs.Auth;

public sealed record RegistrationResponse(
Guid UserId,
string Role,
string Message);
