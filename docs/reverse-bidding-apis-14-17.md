# Reverse Bidding APIs 14–17

These endpoints manage only offers belonging to the authenticated, active, approved Supplier. Existing JWT and session validation remains in force. No Buyer-private fields or competing offers are returned.

## API 14 — List own offers

`GET /api/supplier/bidding/offers?page=1&pageSize=20`

Page is 1-based and pageSize is 1–100. Results sort by `createdAtUtc` descending, then offer ID descending. The response includes page metadata and each offer's ID, request ID, offer status, total, currency snapshot, created/updated timestamps, effective request lifecycle status and request start/end times. It contains no request title, Buyer identity, budget, delivery location, or free text.

## API 15 — Read own offer

`GET /api/supplier/bidding/offers/{id:long}`

Returns only an offer owned by the authenticated Supplier, including status, calculated totals, currency snapshot, timestamps, rowversion, effective request lifecycle status, request start/end times, and submitted item IDs, full requested quantities, unit prices and line totals. Missing and non-owned offer IDs both return 404. Owned historical offers remain readable while the account is active and approved.

## API 16 — Revise own offer

`PUT /api/supplier/bidding/offers/{id:long}`

Request:

```json
{
  "rowVersion": "AAAAAAAAB9E=",
  "items": [
    { "biddingRequestItemId": 123, "unitPrice": 125.50 }
  ]
}
```

The offer must still be Submitted, the request must still accept bids at the UTC decision time, and the Supplier must remain active, approved, and eligible for every selected item. Each selected item's full requested quantity is copied from the request. The service calculates line and offer totals, preserves the original currency, and atomically replaces the current lines and updates the offer rowversion. A stale rowversion, closed window, or terminal offer status returns 409; missing or non-owned offers return 404.

## API 17 — Withdraw own offer

`POST /api/supplier/bidding/offers/{id:long}/withdraw`

Request:

```json
{ "rowVersion": "AAAAAAAAB9E=" }
```

Withdrawal is accepted only for an owned Submitted offer while its request still accepts bids. It changes status to Withdrawn and updates the timestamp/rowversion without deleting the offer or its lines. Repeated withdrawal and stale rowversion return 409. A withdrawn offer remains visible through APIs 14 and 15 and occupies the existing unique `(BiddingRequestId, SupplierId)` slot.

## Decisions that still need project-owner confirmation

- **Revision audit history:** API 16 updates the current offer and replaces its current item lines in place. No revision-history table or immutable snapshots were requested or added. Confirm whether audit-grade prior revisions are required before deployment; that would require a separately designed schema and retention policy.
- **Withdrawal finality and resubmission:** This implementation treats withdrawal as terminal and the existing one-offer unique key prevents resubmission for the same Supplier/request. Confirm whether a withdrawn Supplier may submit a replacement. Allowing it needs an explicit uniqueness and history model decision.
- **Historical access after eligibility changes:** The implementation applies the current active-account and approved-Supplier checks to reads. Historical offers are not readable after the account becomes inactive or approval is removed. Confirm if read access should persist in that condition.

The work adds no migration. Existing offer status, rowversion, timestamps, unique index, and item relationships are reused. APIs 14–17 add four route templates, for 94 expected runtime routes after API 13's route.
