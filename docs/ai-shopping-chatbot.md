# AI Shopping Assistant — APIs 15 and 16

The AI Shopping Assistant is scoped to ordinary direct-shopping help: product search, product recommendations, product questions, suggested shopping requirements, and private conversation persistence and history. It does not include bidding assistance, supplier ranking, split-basket bidding, or offer comparison.

## Create a conversation

`POST /api/assistant/conversations` creates one empty conversation for the authenticated Buyer. It does not create a first message, title, product association, or welcome response.

The request requires `Content-Type: application/json` and exactly an empty JSON object:

```json
{}
```

An absent body, malformed JSON, a non-object JSON value, or any JSON property is rejected. The server does not accept `BuyerId`, `UserId`, `OwnerId`, `ConversationId`, timestamps, role, prompt, provider/model settings, token limits, or status fields.

Successful response: `201 Created`, with no `Location` header because the future conversation retrieval route is not implemented.

```json
{
  "conversationId": "9d362f39-991b-477d-a093-ad4432a1ea24",
  "createdAtUtc": "2026-12-05T12:30:00Z"
}
```

`conversationId` is a server-generated GUID. `createdAtUtc` is UTC application time serialized with the UTC offset. Responses use `Cache-Control: no-store` and contain no account or provider data.

## Authentication and ownership

The route requires a currently authenticated Buyer JWT and Buyer role. The existing authentication middleware checks JWT signature, issuer, audience, expiry, current account state, token version, role-specific profile eligibility, and authentication session. The write transaction then rechecks the current active account and token version, the exact Buyer role membership, the Buyer profile, and the same unrevoked, unexpired Buyer session.

The transaction locks state in the existing order: Identity account, role membership, Buyer profile, then session. It holds those locks through the conversation insert and commit. This makes the write linearize after those state checks and before a concurrent change that is blocked on the same rows or role membership range. A change committed before the checks is observed and rejected. A later change cannot undo an already committed conversation.

`AssistantConversations.BuyerId` references the existing `Buyers.Id` with a restrictive foreign key. The identifier is not used as an authorization substitute. The Buyer profile is not created automatically.

## Persistence and retries

Migration `20261205172414_AddAssistantConversations` adds `dbo.AssistantConversations` with `Id uniqueidentifier` primary key, required `BuyerId int`, and required `CreatedAtUtc datetime2`. It adds `IX_AssistantConversations_BuyerId` and a restrictive foreign key to `dbo.Buyers(Id)`. API 15 creates no message row. No historical migration is changed.

Creation uses a SQL Server `SERIALIZABLE` transaction. Cancellation is passed to the authorization checks, insert, and commit. If commit reports an error, a separate scoped context checks committed state for the generated identifier and expected Buyer using a bounded five-second verification. A confirmed row may be returned as created; an unresolved outcome returns `503`. If request cancellation interrupts commit, the service verifies independently and then propagates cancellation; a row may have committed even though the client received no response.

POST is not idempotent. Retrying after a timeout or uncertain client disconnect can create a second conversation. There is no undocumented deduplication key. Clients should not blindly retry an uncertain create request.

## API 15 rate limit

The endpoint permits five requests per Buyer per fixed one-minute window, with no queue. The limit is held in process memory, so it is enforced per application process and resets on restart. It is not distributed across multiple instances. Rejected calls return `429` with `Cache-Control: no-store` and do not create a row.

## Responses and failures

- `201`: one conversation was committed or independently confirmed.
- `400`: malformed JSON, an invalid JSON value, or any property beyond `{}` when JSON is supplied.
- `401`: missing/invalid/expired JWT, invalid or revoked session, inactive account, stale token version, or missing Buyer profile.
- `403`: authenticated account does not have current Buyer authorization.
- `415`: unsupported or missing request content type.
- `429`: Buyer creation rate limit exceeded.
- `503`: recognized SQL Server unavailability or an unconfirmed persistence outcome.
- `500`: unexpected infrastructure failure, returned without SQL details or stack traces.

Private responses and rate-limit responses are marked `no-store`. Database errors, connection details, identity secrets, and internal prompts are not returned.

## Submit a message

`POST /api/assistant/conversations/{conversationId}/messages` submits one Buyer message to a conversation owned by the authenticated Buyer. The request must use `Content-Type: application/json` and contain exactly one property named `message`, whose value is a non-empty string after trimming. Unknown or duplicate properties, wrong JSON types, blank text, or text over 2,000 characters are rejected. The body is limited to 16 KiB. The trimmed text is stored and sent to the provider; the server does not accept role, message ID, sequence, timestamp, product cards, model, or provider settings from the caller.

```json
{ "message": "Recommend a laptop under LKR 150000" }
```

An authorized request returns `201 Created` only after both the Buyer and Assistant messages have been committed as one pair. The response contains server-generated message IDs, sequence numbers, roles, UTC timestamps, plain-text content, and up to five Product cards. Product card names, category, price, stock, warranty, and image URL are reconstructed from current public database records; provider-supplied prices and product descriptions are never returned as authoritative Product data.

API 16 requires a current Buyer JWT. Before any provider call, the server transaction rechecks the active account and token version, exact Buyer role, Buyer profile, unrevoked Buyer session, and conversation ownership. It returns the same `404` for a missing and foreign conversation. Authorization and conversation rows are locked only during the database checks and lease updates; no SQL transaction or row lock is held while the provider runs. Authorization and ownership are checked again in the pair-persistence transaction.

Migration `20261206102442_AddAssistantMessages` adds `dbo.AssistantMessages` with a GUID primary key, a restrictive FK to `AssistantConversations`, a unique `(ConversationId, SequenceNumber)` index, role and content checks, and UTC creation time. Each accepted turn consumes consecutive sequence numbers: Buyer first, Assistant second. The conversation stores the last sequence and a nullable processing lease ID/expiry pair. A database transaction acquires a 35-second per-conversation lease before provider work; a concurrent submit for that conversation receives `409`. The pair, final sequence, and lease release are committed atomically. Failed provider work persists neither message; the lease is released or expires. An expired lease can be replaced, while the old request cannot commit against the new lease. There is no idempotency key or automatic provider retry, so a client retry after an uncertain network outcome may submit another turn.

### Catalogue grounding and provider limits

The service obtains candidates from the existing public product list and detail services, preserving their current publication, category, and supplier eligibility rules. It filters out out-of-stock products and caps the provider context at 20 products and 16,000 estimated characters. It applies basic text/category and price-range matching; this is a bounded search heuristic, not semantic or vector search. History is limited to the latest 10 messages and 8,000 characters. Provider output is limited to 4,000 characters, must be plain text without URLs or markup, and can return at most 20 candidate IDs; the application filters those IDs to supplied candidates and returns at most five current database-backed recommendations. If a selected product is no longer public, in stock, or unchanged from the provider snapshot, the turn returns `409` and stores no messages.

The production provider is intentionally unconfigured. No live AI adapter, provider credential, or production fallback is included. Until a provider is approved and configured, authorized submissions return `503` without creating messages. Integration tests replace this boundary with a deterministic fake; that fake is test-only and is not registered in production.

### Gemini-compatible prototype boundary

The codebase includes an unregistered `GeminiCompatibleAssistantAiProvider` transport adapter for the Gemini `generateContent` API. Production dependency injection continues to use `UnconfiguredAssistantAiProvider`; neither configuration values nor this adapter are bound or registered by `Program.cs`. Setting an `Enabled` value in a local configuration file therefore does not activate provider traffic. No API key is included in the repository, and no external provider call is made by the automated tests.

The server-side options boundary contains an enable flag, API key, model name, HTTPS API base URL, and timeout. It accepts only the Google Generative Language host on port 443 and rejects URLs with user information, a query, or a fragment. A future activation would still require approved provider eligibility and usage, a secure server-side secret source, and an explicit reviewed registration change. Buyer requests cannot choose a model, endpoint, key, or provider. The API key is sent only in the `x-goog-api-key` header and is never placed in a URL. The transport disables automatic redirects so the credential cannot be forwarded to a redirect target.

The adapter sends the trusted application instructions as Gemini's system instruction, maps stored Buyer/Assistant history to Gemini `user`/`model` turns, and sends the current Buyer message alongside a JSON snapshot of the already-filtered public catalogue candidates. It requests `application/json` output with a schema containing exactly `content` and `recommendedProductIds`. The parser rejects malformed JSON, absent, duplicate, or unknown fields, non-text content, duplicate IDs, non-positive IDs, IDs outside the supplied candidate set, and content that violates the existing plain-text safety rules. Product cards continue to be reconstructed from SQL Server; provider output cannot set authoritative Product data.

The transport applies a hard deadline of at most 20 seconds to sending, response headers, and response-body reads, independent of the caller's cancellation token. It reads no more than 32 KiB of provider response data and rejects a declared or streamed body over that bound. Caller cancellation propagates. A provider `429` maps to the existing sanitized `503` busy response; provider `408`/`504` maps to `504`; provider outage or credential rejection maps to `503`; malformed responses and other rejected HTTP statuses map to `502`. Error bodies, credentials, prompts, Buyer data, and raw provider payloads are not logged or returned.

The Gemini adapter's automated tests use a fake `HttpMessageHandler` and in-memory response bodies only. They check request serialization, strict response validation, response-size enforcement, cancellation, timeout and late-response cleanup, throttling, unavailability, and unsafe output. The integration-test fixture's deterministic fake remains confined to that fixture. These checks establish prototype transport compatibility and fail-closed behavior; they do not establish live Gemini connectivity, account eligibility, or approval to transmit Buyer messages, history, and catalogue context to an external service.

API 16 has a separate in-process fixed-window limit of five requests per Buyer per minute and a global provider concurrency cap of eight active requests per process. The rate limit does not queue requests and is not distributed across instances. Body and provider execution are bounded; provider execution times out after 20 seconds.

### API 16 responses

- `201`: both messages and the current recommendation cards were committed.
- `400`: malformed, oversized-in-content, over-posted, blank, or too-long message JSON.
- `401` / `403`: missing or invalid authentication / current Buyer authorization failure.
- `404`: conversation is missing or belongs to another Buyer.
- `409`: the conversation is busy or changed, or catalogue data changed during provider work.
- `413` / `415`: request body exceeds 16 KiB / unsupported or missing content type.
- `429`: Buyer message rate limit exceeded.
- `502`: malformed or unsafe provider response.
- `503`: provider unavailable or busy, SQL Server unavailable, or persistence outcome could not be confirmed.
- `504`: provider timeout.
- `500`: unexpected failure, returned without SQL details or stack traces.

Responses are marked `Cache-Control: no-store`. Provider prompts, SQL details, credentials, and internal exception content are not returned. The rate limit and concurrency cap are process-local and reset on restart; production deployments requiring fleet-wide limits need shared coordination.

## Provider and future API boundaries

API 15 does not call an AI provider, use provider credentials, consume AI tokens, access vector search, or read product catalogue data. API 16 defines the provider boundary but has no configured production provider and makes no live provider calls until one is approved and configured.

API 17 (`GET /api/assistant/conversations/{conversationId}`) is not implemented. Conversation retrieval, retention/deletion policy, and long-term storage quotas remain future work. This API implements no Bidding functionality.

Production deployment still needs a retention and deletion policy, multi-instance rate-limit enforcement if required, and the later message/history authorization design.
