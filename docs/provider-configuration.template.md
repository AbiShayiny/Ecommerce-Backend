# Provider activation template

This template contains placeholders only. Keep real values in environment variables,
ASP.NET user-secrets, or an approved secret store. Do not commit credentials.

## Google OAuth

```text
GoogleAuth__ClientId=<google-web-client-id>
Cors__AllowedOrigins__0=https://<approved-frontend-host>
AuthSession__AllowedOrigin=https://<approved-frontend-host>
```

The Google Web Client ID is not a secret, but it must be restricted in Google Cloud
to the approved HTTPS origins. The server validates the Google ID token signature,
issuer, audience, nonce, timestamps and verified email, then consumes the browser-bound
single-use challenge before creating the normal secure application session.

## SMTP password reset delivery

```text
Email__Smtp__Enabled=true
Email__Smtp__Host=<smtp-host>
Email__Smtp__Port=587
Email__Smtp__UserName=<smtp-user>
Email__Smtp__Password=<secret-store-reference>
Email__Smtp__FromAddress=no-reply@<approved-domain>
Email__Smtp__FromName=BIDLIFY Support
PasswordReset__FrontendResetUrl=https://<approved-frontend-host>/reset-password
```

The adapter requires TLS (`EnableSsl=true`), uses a bounded queue, generic reset
responses, a short-lived single-use Identity token, and session revocation after a
successful reset. Validate delivery with a sink or mail sandbox before enabling it.

## Gemini Assistant

```text
AssistantAi__Gemini__Enabled=false
AssistantAi__Gemini__ApiKey=<secret-store-reference>
AssistantAi__Gemini__Model=<approved-model-name>
AssistantAi__Gemini__ApiBaseUrl=https://generativelanguage.googleapis.com/v1beta/
AssistantAi__Gemini__TimeoutSeconds=20
```

Keep `Enabled=false` until the provider, data-transfer scope, retention policy,
budget, and model are approved. When explicitly enabled, the Backend validates the
endpoint and timeout, sends the key only in `x-goog-api-key`, grounds requests in
the already-filtered public catalogue, validates structured output, and returns
sanitized failure responses. Buyer authorization, ownership, rate limits and
conversation lease fencing remain active.

## Authorized-maintainer checklist

1. Confirm the exact HTTPS Frontend origin and Backend CORS/session-origin settings.
2. Restrict the Google OAuth client to that origin and verify redirect/popup policy.
3. Store SMTP and Gemini secrets in the deployment secret store; never in source,
   logs, browser storage, or Frontend bundles.
4. Validate reset mail with a non-production sink and confirm link expiry/single use.
5. Review Gemini data handling, model access, quotas and cost limits before setting
   `AssistantAi__Gemini__Enabled=true`.
6. Run the isolated mocked provider tests and security checks before a controlled
   deployment. Do not use production accounts or real customer messages for this
   acceptance.
