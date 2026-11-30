using System;
using Microsoft.AspNetCore.Identity;

namespace Ecommerce_Backend.Domain.Entities.Identity;

public sealed class ApplicationUser : IdentityUser<Guid>
{
    public bool IsActive { get; set; } = true;

    public long TokenVersion { get; set; }
}
