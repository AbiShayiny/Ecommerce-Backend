# Reverse Bidding APIs 18–20: Buyer offer reads

These routes require an authenticated Buyer with an active account and use Buyer identity from the JWT/session. Every query first verifies request ownership. Missing and non-owned requests return 404. All reads are read-only and execute in serializable transactions for a consistent request/offer view.

## Conservative disclosure boundary pending owner policy

Offer visibility before the request closes and the fields that identify a Supplier have not been approved. Therefore these APIs return offer data only when the effective request status is `Closed`, return no Supplier identity or profile fields, and include only offers in `Submitted` status. Withdrawn offers are omitted so the read path does not reveal their existence. These restrictions are safe implementation gates, not claims of owner approval; the owner must confirm or revise them before broader disclosure.

## API 18 — Get received offers

`GET /api/buyer/bidding/requests/{id:long}/offers?page=1&pageSize=20`

Page is 1-based; pageSize is 1–100. Results sort by offer creation time descending then offer ID descending. Response contains request ID/status/start/end, pagination metadata, and each submitted offer's ID/status/currency/total, submitted item count and item IDs with offered quantities, and created/updated UTC times. Supplier identity/contact fields and Buyer private request fields are omitted.

Example:

```json
{
  "biddingRequestId": 42,
  "requestStatus": "Closed",
  "startAtUtc": "2026-12-01T12:00:00Z",
  "endAtUtc": "2026-12-02T12:00:00Z",
  "offers": [
    {
      "id": 501,
      "status": "Submitted",
      "currency": "LKR",
      "totalAmount": 456.50,
      "submittedItemCount": 1,
      "items": [{ "biddingRequestItemId": 123, "quantity": 3 }],
      "createdAtUtc": "2026-12-01T12:15:00Z",
      "updatedAtUtc": "2026-12-01T12:15:00Z"
    }
  ],
  "page": 1,
  "pageSize": 20,
  "totalCount": 1,
  "totalPages": 1
}
```

## API 19 — Get received offer details

`GET /api/buyer/bidding/requests/{id:long}/offers/{offerId:long}`

Returns only an offer that belongs to the owned request and is currently Submitted. Each line includes request item ID, requested quantity, offered quantity, unit price, and server-calculated line total. The offer includes status, currency snapshot, server-calculated total, and timestamps. Cross-request offer IDs return 404.

## API 20 — Compare submitted offers

`GET /api/buyer/bidding/requests/{id:long}/offers/compare`

Returns each request item with its requested quantity and the Submitted offer quotes that cover it. Quantity-compatible quotes are grouped by currency so cross-currency amounts are not presented as one comparison set. Each quote includes offer ID/status, currency, offered quantity, unit price, line total, and quantity compatibility. An item with no quote has empty currency groups. Different subset coverage is represented per item rather than treating partial offers as full-request equivalents. No conversion, ranking, tie-break, or winner selection is performed.

## Policy decisions requiring owner confirmation

- Whether offers may be viewed before the bidding request closes.
- Which Supplier fields Buyers may see and whether a stable Supplier identifier is permitted.
- Whether withdrawn offers should be visible, and whether historical offer states should be exposed.
- Which offer statuses are eligible for detail and comparison beyond Submitted.
- Whether currency groups and item-level unit/line comparisons meet the intended comparison policy; no FX conversion is implemented.
- Whether request states other than Closed (for example Awarded or Expired) should permit reads.

APIs 18–20 add no database tables or migrations. Three GET route templates increase the expected route count from 94 to 97. Runtime inventory and tests remain pending by instruction.
