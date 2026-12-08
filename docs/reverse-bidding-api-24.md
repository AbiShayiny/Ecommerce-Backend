# API 24 — Convert bidding award into Supplier orders

Source route inventory target after API 24: **101 total routes**. This target has not been runtime verified.

`POST /api/buyer/bidding/requests/{id:long}/award/order`

Requires an authenticated Buyer with an active account, a request the Buyer owns, a finalized award, and an Awarded request state. Every winning Supplier must remain approved and active and have attested collection address/district details.

## Request

The body selects one existing payment method for the created Supplier orders:

```json
{ "paymentMethod": 2 }
```

`1` is `OnlinePaymentAndCollect`; `2` is `PayOnCollection`. Other values return `400`. The endpoint uses existing payment-reference and Supplier payment-confirmation workflows. It creates unpaid `Payment` records and never calls a payment provider or marks an order paid.

## Response

Returns `200 OK` with conversion status, request and award IDs, award currency and total, conversion timestamp, and one reference per Supplier order. Each order contains its ID, Supplier ID, payment/fulfillment status, currency, total, and its own awarded item IDs, offer references, quantities, unit prices and line totals.

Buyer text, product names/specifications, Buyer private data, Supplier contact information and other Suppliers' items are omitted. A Supplier order query is already restricted to the authenticated Supplier and includes only that Supplier's bidding lines.

## Persistence and idempotency

`Orders.BiddingAwardId` identifies the source. A filtered unique `(BiddingAwardId, SupplierId)` index enforces one order per winning Supplier and award. `BiddingOrderItems` stores immutable award-item/request-item/offer references and financial snapshots without a ProductId. Composite foreign keys bind each line to the same award, Supplier and order; a unique awarded-item index prevents duplicate conversion of a line. Standard `OrderItems.ProductId` and its Product FK remain required and unchanged.

The conversion runs in one serializable transaction. Totals are checked against the immutable award using checked decimal arithmetic. Retrying with the same payment method returns existing orders; retrying with a different method returns `409 Conflict`. No stock is decremented for bidding items. They do not satisfy Product-backed review eligibility.

The order snapshots the currently attested Supplier pickup details. Existing collection and payment gates continue to apply. **Cancellation and refunds are outside this initial release and are not supported or advertised.**

## Migration and verification

No migration was generated and no runtime tests were run for this change. The next combined migration must include API 13 offers, API 22 extensions, API 21 awards, and API 24 order source fields/line snapshots. Existing 28 migration sources are preserved; the planned combined migration yields 29 sources.

## Consolidated migration rollback

Downgrading `AddBiddingOffersExtensionsAwardsAndOrders` after bidding activity causes data loss. The downgrade drops offers, extension history, awards, and bidding order item snapshots. It also removes the award links from surviving order headers and drops the extension counters on bidding requests. The disposable SQL rollback and reapply test verifies schema behavior and settings preservation. It does not recover bidding data.
