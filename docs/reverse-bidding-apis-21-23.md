# Reverse Bidding APIs 21 and 23

## API 21 — Finalize award

`POST /api/buyer/bidding/requests/{id}/award`

Requires the authenticated Buyer role and active Buyer account. The body contains the current request rowversion as `requestRowVersion` and exactly one `{ biddingRequestItemId, offerId }` selection for each request item. The server accepts only an effectively closed request while `EndAtUtc <= nowUtc < EndAtUtc + pinned AwardWindowMinutes`.

Every selected offer must be Submitted, belong to the same request, and contain the selected item at its full requested quantity. The request must be covered exactly once, all selected lines must use one currency, and no finalized award may exist. Unit prices, quantities, line totals and offer references are snapshotted from the latest persisted offer revision; clients cannot submit totals or prices. The operation serializes against request changes, checks rowversion, creates award and lines, and changes request status to Awarded atomically.

Success returns `201 Created` with the API 23 award resource location. Invalid coverage, item/offer mismatch or currency mismatch returns `400`; stale state, closed award window, concurrent changes or an existing award returns `409`; missing or non-owned request returns `404`; inactive Buyer returns `403`.

Example request:

```json
{
  "requestRowVersion": "AQIDBAUGBwg=",
  "items": [
    { "biddingRequestItemId": 501, "offerId": 801 },
    { "biddingRequestItemId": 502, "offerId": 802 }
  ]
}
```

The response includes award ID, request ID, `Finalized` status, award timestamp, currency, server-calculated total, and each selected offer reference with request item ID, full quantity, unit price and line total. Supplier identity, buyer private data and competitor details are excluded.

## API 23 — Read award

`GET /api/buyer/bidding/requests/{id}/award`

Returns the owned request's finalized award as a read-only projection with the same approved snapshot fields. Missing, unawarded or non-owned requests return `404`. No Supplier identity/contact information is disclosed.

## Data integrity

`BiddingAwards` has one unique row per request, a positive `decimal(18,2)` total, currency snapshot, UTC award time and SQL rowversion. `BiddingAwardItems` have positive quantity and money constraints, unique award/request-item pairs, and composite foreign keys to the request item and the exact offer item from the same request. Full request coverage, eligible offer status, currency consistency and request status are validated transactionally because these rules span rows.

Migration generation is deferred by the implementation request. The final migration must include existing API 13 offer tables and API 22 extension tables as well as `BiddingAwards` and `BiddingAwardItems`.

## API 24 status

No conversion route is implemented. See [API 24 architecture proposal](reverse-bidding-api-24-architecture-proposal.md). Payment compatibility, fulfillment/collection, inventory, cancellation/refunds, review eligibility and bidding-order status transitions remain explicit approval blockers.
