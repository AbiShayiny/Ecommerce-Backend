using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Entities.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Ecommerce_Backend.Infrastructure.ExternalServices.Authentication;

public sealed class PasswordResetDataProtectorTokenProvider : DataProtectorTokenProvider<ApplicationUser>
{
    public const string ProviderName = "EcommercePasswordReset";

    public PasswordResetDataProtectorTokenProvider(
        IDataProtectionProvider dataProtectionProvider,
        IOptions<PasswordResetTokenProviderOptions> options,
        ILogger<DataProtectorTokenProvider<ApplicationUser>> logger)
        : base(
            dataProtectionProvider,
            Microsoft.Extensions.Options.Options.Create<DataProtectionTokenProviderOptions>(options.Value),
            logger)
    {
    }
}
