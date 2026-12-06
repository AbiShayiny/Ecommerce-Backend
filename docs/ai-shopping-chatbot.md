# AI Shopping Assistant — API 15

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

Migration `20261205172414_AddAssistantConversations` adds `dbo.AssistantConversations` with `Id uniqueidentifier` primary key, required `BuyerId int`, and required `CreatedAtUtc datetime2`. It adds `IX_AssistantConversations_BuyerId` and a restrictive foreign key to `dbo.Buyers(Id)`. No Message table or assistant message is created. No existing table or historical migration is changed.

Creation uses a SQL Server `SERIALIZABLE` transaction. Cancellation is passed to the authorization checks, insert, and commit. If commit reports an error, a separate scoped context checks committed state for the generated identifier and expected Buyer using a bounded five-second verification. A confirmed row may be returned as created; an unresolved outcome returns `503`. If request cancellation interrupts commit, the service verifies independently and then propagates cancellation; a row may have committed even though the client received no response.

POST is not idempotent. Retrying after a timeout or uncertain client disconnect can create a second conversation. There is no undocumented deduplication key. Clients should not blindly retry an uncertain create request.

## Rate limit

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

## Provider and future API boundaries

API 15 does not call an AI provider, use provider credentials, consume AI tokens, access vector search, read product catalog data, or access file storage. Provider integration belongs to API 16 message submission.

API 16 (`POST /api/assistant/conversations/{conversationId}/messages`) and API 17 (`GET /api/assistant/conversations/{conversationId}`) are not implemented. Message persistence, history authorization, conversation retention/deletion, and long-term storage quotas remain future work. This API implements no Bidding functionality.

Production deployment still needs a retention and deletion policy, multi-instance rate-limit enforcement if required, and the later message/history authorization design.
