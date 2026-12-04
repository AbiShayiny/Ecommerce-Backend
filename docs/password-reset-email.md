# Password reset email configuration

Password reset email delivery is disabled when `Email:Smtp:Enabled` is absent or
`false`. Other application functions do not need an SMTP server or credentials.

Enable delivery with environment variables or ASP.NET Core user-secrets. The SMTP
sender always uses TLS (`EnableSsl`) and never falls back to a clear-text connection.
Configuration is validated at application startup when SMTP is enabled, but no SMTP
connection is opened until a message is sent.

Required settings when enabled:

| Setting | Example placeholder |
| --- | --- |
| `Email:Smtp:Enabled` | `true` |
| `Email:Smtp:Host` | `smtp.example.invalid` |
| `Email:Smtp:Port` | `587` |
| `Email:Smtp:UserName` | `replace-with-smtp-user` |
| `Email:Smtp:Password` | `replace-with-secret` |
| `Email:Smtp:FromAddress` | `no-reply@example.invalid` |
| `Email:Smtp:FromName` | `Ecommerce Support` |
| `PasswordReset:FrontendResetUrl` | `https://shop.example.invalid/reset-password` |

The reset URL must be an absolute HTTPS URL without user information, query
parameters, or a fragment. The API appends the stored account email and the
ASP.NET Identity reset token as encoded `email` and `token` query parameters. Do
not derive this URL from an incoming request host.

For local development, use placeholders with user-secrets rather than committing
SMTP credentials:

```powershell
dotnet user-secrets set "Email:Smtp:Enabled" "true"
dotnet user-secrets set "Email:Smtp:Host" "smtp.example.invalid"
dotnet user-secrets set "Email:Smtp:Port" "587"
dotnet user-secrets set "Email:Smtp:UserName" "replace-with-smtp-user"
dotnet user-secrets set "Email:Smtp:Password" "replace-with-secret"
dotnet user-secrets set "Email:Smtp:FromAddress" "no-reply@example.invalid"
dotnet user-secrets set "Email:Smtp:FromName" "Ecommerce Support"
dotnet user-secrets set "PasswordReset:FrontendResetUrl" "https://shop.example.invalid/reset-password"
```

The application places messages on a bounded in-memory queue and returns the same
generic API response whether a message is queued or delivery is unavailable. SMTP
delivery failures are logged without recipient or message details. Because the
queue is process-local, a queued message can be lost if the process stops before
delivery; the user can request another message after the resend window.

## Data Protection keys for reset links

API 01 and API 02 use the same `EcommercePasswordReset` Identity token provider,
whose configured token lifetime is 30 minutes. The application currently calls
`AddDataProtection()` without explicitly choosing a persistent key-ring location
or stable application name. ASP.NET Core's host defaults therefore determine
where keys are stored; a reset link may stop validating after a restart or when
another application instance cannot read the same keys.

Before enabling password-reset email delivery in production, configure Data
Protection at the existing registration in `Program.cs` to use:

- One stable application name shared by every deployment instance.
- One durable key ring shared by every instance and retained across restarts and
  deployments.
- At-rest key encryption using a certificate or managed key service. Keep private
  key-ring permissions restricted to the application identity and protect the
  certificate/key-encryption secret in the deployment secret store.

For a private shared file-system key ring, the registration should follow this
shape, with the path and certificate supplied by deployment configuration:

```csharp
builder.Services.AddDataProtection()
    .SetApplicationName(configuredApplicationName)
    .PersistKeysToFileSystem(new DirectoryInfo(configuredSharedKeyRingPath))
    .ProtectKeysWithCertificate(configuredKeyEncryptionCertificate);
```

Do not store the key ring or its encryption certificate/password in source
control, the web root, or an unprotected local container layer. Set the
application name and shared key ring consistently before relying on reset links
across replicas. Data Protection is also used by other protected application
payloads, so changing its application name or replacing its keys invalidates
payloads protected under the previous configuration. No key files are committed
by this project.
