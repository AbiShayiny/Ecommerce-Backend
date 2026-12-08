# Reverse Bidding API 22: Extend a bidding deadline

`POST /api/buyer/bidding/requests/{id:long}/extend`

Requires an authenticated, active Buyer with ownership of the request and a valid current request rowversion.

Request:

```json
{
  "extensionMinutes": 30,
  "rowVersion": "AAAAAAAAB9E="
}
```

The route accepts extensions only while the effective request state is Open. It uses the immutable settings version pinned to that request, not the current global settings. The pinned version must allow extensions; the extension count and per-extension minutes must remain within its limits. The request's original duration plus accumulated extensions may not exceed the pinned maximum duration. A closed, cancelled, awarded, expired, scheduled, or draft request cannot be extended. An extension never reopens a closed request.

The request update and an append-only extension history row persist in one serializable transaction. The request row is locked against concurrent cancellation, offer submission and other request mutations; a stale rowversion returns 409. Existing offers are not modified.

Success returns extension ID, request ID, extension sequence number, minutes, prior and new UTC deadlines, creation timestamp, cumulative counters and the updated request rowversion. Missing/non-owned requests return 404; invalid minutes or total duration return 400; disallowed settings, ineligible lifecycle, or stale state return 409.

The eligibility rule (effectively Open only), maximum-total-duration interpretation, and reminder rescheduling behavior remain owner approval items in `reverse-bidding-apis-13-24-policy-decisions.md`.
