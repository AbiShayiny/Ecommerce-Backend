# Checkout outcome lookup — implementation work

GET /api/checkout/outcome requires an authenticated Buyer and exactly one non-empty UUID in Idempotency-Key. It queries orders for both the current Buyer and checkout key. A committed match returns status `committed` and the original checkout result reconstructed from committed orders; no match returns `unresolved` with a null checkout. Absence is not proof of rejection, rollback, or that a concurrent transaction cannot commit later. The endpoint does not replay a checkout or write business records. Existing checkout transactions and uniqueness constraints remain unchanged; no migration is introduced.

Synthetic LocalDB integration tests cover multiple Supplier orders, different Buyer, missing and invalid keys and anonymous access. In-flight and lost-response concurrency tests remain required. No live checkout was performed.
