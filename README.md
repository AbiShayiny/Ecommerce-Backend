# Ecommerce-Backend

## Supplier product updates

`PUT /api/supplier/products/{productId}` replaces the editable fields and specifications of an owned Product. Send the current stock as `expectedStockQuantity` and the desired stock as `stockQuantity`. Omitted or null specifications clear the collection.

The inventory precondition compares the stock value at the time of the locked write. It cannot detect stale edits to other fields or a stock change that returns to the original value. A stock-changing request replayed with its old expected value may return `409 StockChanged`. After an uncertain outcome, refresh the Product details before retrying.

## Supplier product deactivation

`PUT /api/supplier/products/{productId}/deactivate` takes an empty body and returns the Product ID, numeric publication status, and numeric moderation status. A Published Product can be deactivated with open Orders or while suspended. A retry against a Deactivated Product returns its current state without changing its timestamp. A Draft returns `409 InvalidPublicationTransition`.

## Supplier product publication

`PUT /api/supplier/products/{productId}/publish` takes an empty body and returns the Product ID, numeric publication status, and numeric moderation status. An eligible Draft or Deactivated Product becomes Published. An eligible Published Product returns its current state without a write or timestamp change.

After authorization and ownership checks, suspension takes precedence and returns `409 ProductSuspended`. An unsupported publication state returns `409 InvalidPublicationTransition`. Invalid stored fields or specifications, an unassignable Category, or no Approved image return `409 PublicationRequirementsNotMet`. Active root Categories and zero stock are allowed. Pending and Rejected images do not count toward publication.

## Public Product catalogue

`GET /api/products` accepts `page`, `pageSize`, `search`, `categoryId`, `minPrice`, `maxPrice`, and `sort`. Category filtering matches the assigned Category ID. Zero-stock Products can be listed with `isInStock: false`. Published legacy Products may appear with no approved image.

Catalogue visibility requires an eligible Supplier and an active Category path. Cart and Checkout do not enforce the full Category path policy, so an existing cart can have different purchase eligibility. Aligning those policies is a separate cross-module decision.

Each response reuses one eligible Category set. The Product count and page use the same predicates in separate read-committed statements, so concurrent writes can cause their results to differ.

## Password reset email

SMTP delivery is optional and enabled through environment variables or user-secrets. See [password reset email configuration](docs/password-reset-email.md) for required settings and HTTPS reset URL requirements.
