# Product Image upload (API 05)

## Deployment configuration

Set `ProductImageStorage__RootPath` to an absolute, private directory owned by the API identity. Grant that identity read/write/create/delete access and deny access to unrelated users. The root must be outside the application content root, `wwwroot`, and the Supplier identity-document root. Do not place it under a path served by static-file middleware. The API validates the configured path when an upload is attempted and fails closed when the path is missing, unsafe, or overlaps another private root.

The upload service uses the existing ClamAV-backed Supplier document scan transport through a Product Image-specific adapter. Configure the existing `ClamAvScanner` settings for a reachable scanner with current signatures. Disabled, stale, unavailable, timed-out, or inconclusive scans fail closed with HTTP 503. No external scanner is started by this API.

## Request and resource limits

`POST /api/supplier/products/{productId}/images` accepts one `file` part in `multipart/form-data`. JPEG and PNG are supported. The encoded input and normalized output are each limited to 5 MiB; the endpoint request limit is 6 MiB for multipart framing. Images are fully decoded with SkiaSharp, limited to 8,000 pixels per dimension and 16,000,000 total pixels, orientation-normalized, and re-encoded without source metadata. Animated or multi-frame inputs are rejected.

Decoded pixel storage is bounded at 64,000,000 bytes per RGBA image, and at most two image decodes run concurrently per API process. This bounds the main pixel buffers, not every native decoder allocation: SkiaSharp/codecs, managed encoded buffers, scan buffers, allocator overhead, and concurrent web requests also consume memory. Set host/container memory limits and request concurrency limits accordingly, and load-test the deployed codec/runtime combination before increasing these limits.

## Persistence, locking, and recovery

The image is staged under an opaque random key, scanned in original form, normalized, staged again, and scanned again. Only the exact normalized staged bytes are promoted. The API locks the account, role, Supplier, and session rows, then obtains the Product write lock and loads all images before rechecking eligibility and calling `Product.TryAddImage`. Future image delete, reorder, or moderation writes must use a compatible transaction and Product-row lock protocol so image count and display order remain serialized.

SQL Server and the local filesystem do not share an atomic transaction. Confirmed commits retain the promoted file. Confirmed rollbacks trigger best-effort removal of staged and promoted files. If the commit response is ambiguous, the API verifies the exact `ProductImage` identity, Product ID, and storage key using an independent context and a bounded serializable locking read. SQL Server uses locks at `SERIALIZABLE` even when `READ_COMMITTED_SNAPSHOT` is enabled, so verification waits for the original insert lock to resolve before treating a missing row as a confirmed rollback. If verification times out, the database is unavailable, or the row does not match the expected identity, the outcome remains unknown: the API preserves the promoted file, returns HTTP 503, and logs a path-free incident identifier. It does not return HTTP 201 for an unknown outcome.

A process crash between file promotion and database commit can leave an orphan file. A crash after commit but before staged-file cleanup can leave staged data. SQL Server and filesystem durability cannot be made atomic by this API. Operate a periodic, separately reviewed reconciliation job before production scale-up. It should enumerate only the private `Images` and `Staging` directories, validate opaque key syntax, compare image keys with `ProductImage.StorageKey` in the configured database, and report age, row/file state, and counts. Delete only files older than a conservative grace period after a second database check; never infer ownership from client names or remove a file when the database is unavailable. Keep this API phase free of a background recovery worker.

## Integration-test isolation

The integration fixture creates a unique SQL Server LocalDB database and separate, ownership-marked temporary roots for Supplier documents and Product Images. Tests use synthetic images and a deterministic scanner fake. The fixture verifies the active database and both storage paths before requests, then removes only roots bearing its ownership marker and drops only its uniquely named database.
