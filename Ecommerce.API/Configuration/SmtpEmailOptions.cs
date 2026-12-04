using System.Net.Mail;

namespace Ecommerce_Backend.Configuration;

public sealed class SmtpEmailOptions
{
    public const string SectionName = "Email:Smtp";

    public bool Enabled { get; set; }
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public string UserName { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string FromAddress { get; set; } = string.Empty;
    public string FromName { get; set; } = "Ecommerce Support";

    public static bool IsValid(SmtpEmailOptions options)
    {
        if (!options.Enabled)
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(options.Host) &&
            options.Port is > 0 and <= 65535 &&
            !string.IsNullOrWhiteSpace(options.UserName) &&
            !string.IsNullOrWhiteSpace(options.Password) &&
            !string.IsNullOrWhiteSpace(options.FromName) &&
            MailAddress.TryCreate(options.FromAddress, out var fromAddress) &&
            string.Equals(options.FromAddress, fromAddress.Address, StringComparison.Ordinal);
    }
}
