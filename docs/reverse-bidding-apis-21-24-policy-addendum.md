# Reverse Bidding APIs 21–24 policy addendum

This addendum updates the status in `reverse-bidding-apis-13-24-policy-decisions.md` for the latest proposal. It does not replace previously approved API 13 decisions or existing implementation assumptions.

## Owner-approved rules

The latest pasted request explicitly states that the project owner approves item-level awards, multiple winning Suppliers, buyer-selected lines, complete full-quantity item coverage, Submitted-only/non-withdrawn offer eligibility, award only in the pinned window `EndAtUtc <= nowUtc < EndAtUtc + AwardWindowMinutes`, one finalized award per request, no post-finalization modifications or automatic winner selection, one currency, immutable server-calculated snapshots, latest offer revision only, terminal withdrawal without resubmission, active/approved Supplier historical reads, closed-only Buyer offer visibility, withdrawn-offer exclusion from comparisons, and no ranking or currency conversion. These rules authorize API 21 and API 23 implementation.

## Current policy status

No remaining approval gate applies to the award rules listed above.

Implementation follows the approved award rules and response limits. API 21/23 source is implemented; runtime validation and migration generation are deferred by the request. No background award-expiry worker was added.

## Current implementation assumptions

API 22, API 21/23 and API 24 source exist in the working tree and remain unverified at runtime. API 24 uses dedicated bidding line snapshots and leaves normal Product-backed order constraints intact.

## Recommendations

The approved API 24 initial release excludes order cancellation and refunds and does not advertise either feature.

## API 24 latest decision status

The latest prompt explicitly approves dedicated bidding-order line snapshots, preserving normal Product order constraints, one order per awarded Supplier, award-price/currency/quantity snapshots, unpaid orders, existing payment lifecycle use, no stock deduction for non-catalogue bidding lines, Supplier pickup eligibility, idempotency and atomic persistence. It explicitly excludes cancellation/refund from the initial release. API 24 source implements the conversion route while withholding Buyer free text until an approved privacy validation mechanism exists. Suppliers see only their own awarded item IDs, quantities, accepted prices and line/order totals. See `reverse-bidding-api-24-architecture-proposal.md`.
