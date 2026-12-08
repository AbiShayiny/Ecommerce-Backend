# Reverse Bidding API 13: Offer decisions and implementation boundary

Status: the project owner approved the listed API 13 rules. The approved contract and current migration status are documented in `reverse-bidding-api-13.md`. The original repository inspection remains useful as supporting evidence.

## Existing repository facts

- A published request contains 1 to 25 `BiddingRequestItem` rows. Each row has a positive `Quantity`, category, optional public product reference, Buyer-entered name/specifications, and optional target budget. Budget and free text are private under the approved opportunity visibility policy.
- A bidding request can be effectively open only when its stored status is `Open` or `Scheduled`, `StartAtUtc <= nowUtc`, and `EndAtUtc > nowUtc`. The request entity already has `StatusAt` and `CanAcceptBidsAt` helpers.
- API 11/12 enforce active account, approved Supplier, session authentication, and currently eligible selected category matching. API 11's ANY-category discovery does not establish whole-request submission eligibility.
- `ReverseBiddingSettingsVersion` governs request durations, scheduling, extensions and reminders. It contains no offer-count, partial-quantity, currency, revision, withdrawal, expiry, or visibility policy.
- Checkout uses configured `Checkout:Currency` (currently `LKR` in app settings), and order totals, line totals and unit prices use SQL decimal precision `(18,2)`. That is an existing price convention, not an approved offer-specific rule.
- `BiddingRequestItem` has an identity primary key and a request foreign key. A simple foreign key from an offer line to an offer and another to an item would not ensure the item belongs to the same request; cross-request integrity needs composite relationship constraints or an equivalent database constraint in addition to service validation.

## Owner-approved API 13 constraints

- Supplier role only; active account and approved Supplier; existing JWT/session validation; identity from the authenticated account.
- Submission only while the request is effectively open and before its UTC deadline.
- Submitted request-item IDs must belong to the target request and be eligible for the Supplier.
- Quantity and price inputs must be valid; totals are calculated by the server.
- Persist offer and lines atomically, protect concurrent duplicate submissions, and never return Buyer private fields or competitor offers.
- A submission response should contain only the submitting Supplier’s own offer. Buyer offer visibility and other Supplier access require separately authorized APIs/policies.

## Owner-approved API 13 decisions

| Decision | Owner-approved rule | Consequence |
|---|---|---|
| Offer scope | One offer per request, containing one or more eligible request-item lines. A Supplier may respond to only the items it is eligible to supply. | Consistent with API 11 returning only matching eligible items; add request and item-line rows. |
| Partial item coverage | Allow a subset of eligible request items; require the full requested quantity for each selected item. | Supports category-specialist Suppliers without introducing partial-quantity inventory semantics. |
| Partial quantities | Disallow initially. | Offer line quantity is copied from the request item; no supplier-entered quantity or fulfillment split is needed. |
| Duplicate/revision/withdrawal | One immutable submitted offer per `(BiddingRequestId, SupplierId)`; duplicate returns `409`. No revision or withdrawal in API 13. | Database unique index is the concurrency backstop; future revisions/withdrawals need a separate authorized workflow. |
| Currency and precision | Use the configured Checkout currency captured on each offer; `decimal(18,2)` for unit, line and total values; positive unit prices only; server calculates line and offer totals. | Add an immutable three-letter currency snapshot. Validate overflow and scale before save. Configuration changes will not reinterpret historical offers. |
| Deadline boundary | Accept only if `EndAtUtc > captured submission time` after acquiring the request lock; exact equality is closed. | Capture a single UTC time for all validation and persistence; serialize against concurrent request state changes. |
| Offer status | Create only in `Submitted` state; define acceptance/rejection/award transitions in a later Buyer workflow. | Avoid inventing an award-selection policy in a Supplier submission API. |
| Confidentiality | Return the created offer only to its submitting Supplier; do not expose any other Supplier’s offers. Buyer access is handled only by a later explicitly authorized Buyer API. | No list/read endpoint or notification content should leak competing prices. |
| Offer expiry/delivery commitments | Do not accept a custom expiry or delivery promise in API 13; request deadline is the submission cutoff. | No new commitment fields until policy and how they relate to the request delivery information are approved. |

## Implemented schema mapping

The approved `BiddingOffer` schema stores `Currency` as a snapshot. `BiddingOfferItem.Quantity` equals the full quantity of its referenced request item; `UnitPrice` is supplied by the Supplier; `LineTotal` and offer `TotalAmount` are computed by the server. Database constraints enforce positive prices/quantities, `(BiddingRequestId, SupplierId)` uniqueness, foreign keys to request and Supplier, and composite relationships ensuring each item line references an item in the same request. All monetary columns use `(18,2)`.

This mapping reflects the approved rules. API 13 source and EF model are implemented; the migration remains pending generation with SDK 10.0.404.
