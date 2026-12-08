# Reverse Bidding API 12: Supplier opportunity details

`GET /api/supplier/bidding/opportunities/{id:long}` returns an individual opportunity only when it is currently open and at least one request item matches a currently eligible category selected by the authenticated, active, approved Supplier.

## Authentication and visibility

The endpoint requires the Supplier role and existing JWT/session validation. Supplier identity comes from the authenticated account. The query independently checks the account is active and its Supplier profile is approved.

The request must be stored as Open or Scheduled, have `StartAtUtc <= nowUtc` and `EndAtUtc > nowUtc`, and contain at least one item in an eligible selected Supplier category. Started scheduled requests are returned with effective status `Open`. Only matching eligible items are included. Missing, closed, future scheduled, cancelled, awarded, expired, or category-inaccessible requests return `404`.

## Response fields

The response contains request ID, effective status, `startAtUtc`, `endAtUtc`, and matching items with item ID, category ID, category name, and required quantity. It omits buyer identity and contact details, all budgets, delivery location, buyer-entered title/product name/specifications, reference product details, and competing Supplier information.

```json
{
  "id": 42,
  "status": "Open",
  "startAtUtc": "2026-12-08T12:00:00Z",
  "endAtUtc": "2026-12-09T12:00:00Z",
  "items": [
    {
      "id": 901,
      "categoryId": 5,
      "categoryName": "Office equipment",
      "quantity": 2
    }
  ]
}
```

Values are illustrative. No target budgets, buyer free text, delivery location, reference product information, or competing Supplier information is returned.

## Status codes

- `200 OK`: eligible opportunity details returned.
- `401 Unauthorized`: missing/invalid credentials, invalid/revoked session, inactive account, stale token version, or ineligible Supplier token under existing authentication behavior.
- `403 Forbidden`: authenticated role lacks endpoint permission.
- `404 Not Found`: invalid/nonexistent ID, or opportunity is not currently open or has no eligible matching items.

Detail access does not authorize offer submission.
