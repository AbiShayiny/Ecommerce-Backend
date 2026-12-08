# Reverse Bidding API 13: Submit Supplier offer

`POST /api/supplier/bidding/opportunities/{id:long}/offers` submits one quotation from the authenticated Supplier against an effectively open Buyer request.

## Authentication and eligibility

The endpoint requires the Supplier role and existing JWT/session validation. It resolves Supplier identity from the authenticated account and checks that the account is active and the Supplier profile approved. The request is locked and revalidated inside a serializable transaction. Submission is accepted only while `BiddingRequest.CanAcceptBidsAt(nowUtc)` is true, including started Scheduled requests and strictly before `EndAtUtc`.

A Supplier can quote a nonempty subset of the request items only when every selected item belongs to the request and its category remains eligible for that Supplier. Each selected line automatically uses the full requested quantity. Quantity is not accepted from the client. Buyer-private fields, budgets, delivery location, free text, Supplier identity, and competitor offers are not returned.

## Request

```json
{
  "items": [
    { "biddingRequestItemId": 123, "unitPrice": 125.50 },
    { "biddingRequestItemId": 124, "unitPrice": 40.00 }
  ]
}
```

The item list must be nonempty and contain no duplicate IDs. Prices must be positive and fit `decimal(18,2)`. Unknown fields such as `supplierId`, `quantity`, `totalAmount`, or `lineTotal` are rejected. The configured `Checkout:Currency` is snapshotted on the offer. The server calculates each line total from the full requested quantity and unit price, then calculates the offer total with overflow checks.

## Success response

`201 Created` returns only the newly submitted Supplier offer:

```json
{
  "id": 501,
  "biddingRequestId": 42,
  "status": "Submitted",
  "totalAmount": 456.50,
  "currency": "LKR",
  "createdAtUtc": "2026-12-08T12:00:00Z",
  "rowVersion": "AAAAAAAAB9E=",
  "items": [
    {
      "biddingRequestItemId": 123,
      "quantity": 3,
      "unitPrice": 125.50,
      "lineTotal": 376.50
    }
  ]
}
```

Values are illustrative. No Buyer identity/contact, target budget, delivery address, Buyer free text, or competing offer data is returned. API 13 does not provide revision or withdrawal endpoints; those remain scheduled for future APIs under the approved business rules.

## Status codes

- `201 Created`: offer and item rows committed atomically.
- `400 Bad Request`: malformed/empty offer, invalid prices, duplicate IDs, cross-request item IDs, or ineligible item selection.
- `401 Unauthorized`: missing or invalid authentication/session.
- `403 Forbidden`: authenticated caller is not an eligible active, approved Supplier.
- `404 Not Found`: bidding request does not exist.
- `409 Conflict`: request is no longer open or this Supplier already submitted an offer.
- `503 Service Unavailable`: configured Checkout currency is unavailable or invalid.

## Persistence and concurrency

`BiddingOffers` stores request, Supplier, status, server-calculated total, currency snapshot, UTC timestamps, and SQL `rowversion`. A unique `(BiddingRequestId, SupplierId)` index enforces one offer per Supplier/request. `BiddingOfferItems` stores full requested quantity, unit price, and calculated line total. Composite foreign keys enforce that the offer and referenced request item belong to the same request; a unique offer/request-item index prevents duplicate lines. Both tables use positive-value checks and decimal `(18,2)` monetary columns. The offer and its item rows save in one serializable transaction. A request update lock serializes offer creation with cancellation/deadline changes; the unique index arbitrates simultaneous duplicate submissions.

## Migration status

The EF model/configurations for API 13 and the API 22 extension history are implemented. Migration generation is deferred until the consolidated API 13–24 policy decisions are finalized; no migration output is fabricated. From the repository root on Windows, generate the combined migration and model snapshot with:

```powershell
dotnet ef migrations add AddBiddingOffersExtensionsAwardsAndOrders --project .\Ecommerce-Backend.csproj --startup-project .\Ecommerce-Backend.csproj --context ApplicationDbContext --output-dir Ecommerce.API\Infrastructure\Migrations --namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
```

Apply it only to an ownership-verified disposable integration database during test runs. Never apply it to a production or shared database from this workflow.
