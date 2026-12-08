# Reverse Bidding API 11: Supplier opportunities

`GET /api/supplier/bidding/opportunities` returns currently open opportunities that match at least one currently eligible category selected by the authenticated Supplier.

## Authentication and visibility

The endpoint requires the Supplier role and existing JWT/session validation. Supplier identity comes only from the authenticated account. The query also requires an active user and an approved Supplier profile. A caller with no eligible selected categories receives an empty page.

Only requests stored as Open or Scheduled with `StartAtUtc <= nowUtc` and `EndAtUtc > nowUtc` are eligible. A scheduled request whose start time has arrived is returned with effective status `Open`. Draft, future scheduled, closed, cancelled, awarded, and expired requests are excluded.

A request is included when at least one item matches an eligible Supplier category. The response contains only matching items. It exposes request ID, effective status, UTC start/end, matching item ID, category ID/name, and required quantity. Buyer identity, budgets, titles, free-text descriptions/specifications, delivery location, and competing Supplier information are omitted.

## Query parameters

| Parameter | Default | Rules |
|---|---:|---|
| `page` | 1 | Positive integer; offset must fit `Int32`. |
| `pageSize` | 25 | 1–100. |
| `categoryId` | omitted | Optional positive category ID, applied only within the Supplier's currently eligible selected categories. |

Results sort by `EndAtUtc` ascending and then request ID ascending. Empty results return HTTP 200 with `totalCount` and `totalPages` set to zero.

## Response

```json
{
  "items": [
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
  ],
  "page": 1,
  "pageSize": 25,
  "totalCount": 1,
  "totalPages": 1
}
```

Values are illustrative. No target budgets or buyer-entered free text are returned.

## Status codes

- `200 OK`: page returned, including an empty page.
- `400 Bad Request`: invalid paging or category query values.
- `401 Unauthorized`: missing/invalid credentials, expired or revoked session, inactive account, stale token version, or ineligible Supplier token under existing authentication behavior.
- `403 Forbidden`: authenticated role lacks endpoint permission, or the Supplier profile is no longer active/approved at query time.
- Sanitized server errors follow existing middleware conventions.

Discovery does not authorize offer submission and does not define whole-request versus per-item bidding.