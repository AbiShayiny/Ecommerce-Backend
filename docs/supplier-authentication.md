# Supplier password sessions

`POST /api/supplier/login` accepts the existing `email` and `password` JSON over HTTPS. The request must have an `Origin` exactly matching the HTTPS authority configured in `AuthSession:AllowedOrigin` and exactly one `X-CSRF-Protection: 1` header. Invalid origin or CSRF requests return 403 before authentication; HTTP returns 400. Configure CORS for that same frontend origin and use credentialed requests (for example, Angular `withCredentials: true`). The previous HTTP frontend origin is not supported.

Approved Suppliers receive the existing LoginResponse JSON and one `__Host-refresh` cookie with Secure, HttpOnly, SameSite=Strict, Path=/, no Domain, and the session absolute expiry. Keep access tokens in memory; do not store refresh credentials in browser storage. Use credentialed HTTPS requests with the same Origin and CSRF header for `POST /api/auth/refresh` and `POST /api/auth/logout`. Refresh rotates the cookie; logout revokes the session and clears it. Browser same-site rules still apply to the deployment domains.

Correctly authenticated Pending Suppliers retain their 403 pending message. Correctly authenticated Rejected Suppliers retain their 403 rejection message and reason when present. Neither receives an access token or refresh cookie. Invalid credentials and ineligible accounts receive generic authentication failure; failed login does not replace an existing cookie.

Buyer password registration creates an account without signing it in. Eligible password-bearing Buyers can use the shared `POST /api/auth/login` endpoint as described in [password authentication](password-authentication.md). Google-only accounts cannot use an arbitrary password, and accounts are not automatically linked by email.
