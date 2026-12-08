# API 24: Bidding award to order architecture proposal

Status: API 24 source is implemented. Runtime verification and migration generation are deferred. Cancellation/refunds remain unsupported and are explicitly outside the approved initial release.

## Existing order constraints

- Standard checkout creates orders from real Product rows. `OrderItem.ProductId` is required and foreign-key constrained; its key is `(OrderId, ProductId)`.
- Checkout checks current product publication/status, current price, available stock, Supplier approval and pickup enrollment. It consumes stock and records a pickup snapshot.
- Checkout groups order headers by Supplier. Each normal order has a payment record in an unpaid/awaiting-payment state and uses the existing payment workflow.
- Product review eligibility is tied to a Product-backed order item and completed collection/payment conditions.
- A bidding request item is category and request-text based, has a requested quantity and optional reference product, and does not guarantee a Product mapping or inventory reservation. An offer line snapshots its accepted price and currency.

## Implemented additive design

Keep the normal `OrderItem` schema, Product foreign key and checkout stock rules unchanged. Do not create synthetic Product rows and do not route bidding awards through cart checkout.

Add a dedicated `BiddingOrderItem` snapshot table linked to an ordinary Order header and a `BiddingAwardItem`. Each row carries the award item, offer reference, request item ID, quantity, unit price and line total. It does not carry Buyer-entered free text or a ProductId. `Orders.BiddingAwardId` marks the source and a filtered unique `(BiddingAwardId, SupplierId)` index prevents duplicate Supplier orders for one award. Composite foreign keys bind each line to the same award, winning Supplier and Order. `OrderItem.ProductId` and its required Product FK remain unchanged.

The implemented endpoint creates one order per winning Supplier from immutable award lines. It uses the buyer-selected existing `PaymentMethod`, preserves award currency/prices/quantities, and creates the existing unpaid `Payment` record. Serializable persistence, unique award/Supplier order keys, and unique award-line keys provide atomicity and idempotent retries. A retry using the same payment method returns the existing conversion; a different method conflicts. Supplier must still be approved, active and have attested collection details. No payment provider is called in the transaction, no payment is marked paid, and catalogue inventory is untouched.

This model is additive, but shared Order headers are preferable only if order listing, authorization, payment, cancellation, fulfillment and collection code can safely distinguish bidding snapshot lines. If those consumers assume `OrderItem` rows, a dedicated bidding order aggregate with explicit adapters is safer than changing `OrderItem.ProductId` to nullable.

## Initial release privacy and lifecycle limits

1. Product names and specifications remain absent from Buyer/Supplier order snapshots. Suppliers receive only their own awarded request item IDs, quantities, accepted prices and lines/totals. Free text requires an approved privacy validation mechanism before disclosure.
2. Existing approved Supplier collection details are snapshotted. The conversion API does not define delivery commitments.
3. Cancellation and refund are outside the initial release. No such functionality is advertised or implemented. Existing payment reference and Supplier confirmation endpoints remain the only payment lifecycle; a successful payment is required before collection where that method requires it.
4. Bidding lines never qualify for Product-backed reviews because they are stored outside `OrderItems`; normal Product order review rules are unchanged.

## API 21–24 status

API 21 and 23 award source was implemented separately. API 24 is implemented at source level in `POST /api/buyer/bidding/requests/{id:long}/award/order`. The route returns no Buyer free text or private Supplier data. Runtime verification and migrations are pending by instruction.
