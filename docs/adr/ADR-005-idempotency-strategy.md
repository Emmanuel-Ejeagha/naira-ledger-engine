# ADR-005: Idempotency Strategy for Financial Operations

## Context
Transfers, funding requests, and webhook processing must be idempotent to prevent duplicate charges or credits when clients retry requests.

## Problem
How to ensure that repeated execution of the same financial intent produces the same outcome without double-spending, including when two requests race concurrently.

## Decision
Implement database-backed, transactional idempotency:

- Require a unique client key for each logical operation. Hash a scope containing the actor/wallet and operation together with the client key to produce a fixed-length database key.
- Store the typed response in `IdempotencyRecords` in the same PostgreSQL transaction as the financial ledger entries. Either both commit or neither does.
- Return an existing response before starting a new transaction when possible.
- Enforce uniqueness at the database primary key. If another request wins the race, roll back the losing attempt and replay the response committed by the winner.
- Scope transfer keys by actor and sender wallet, and funding keys by target wallet, so a client key cannot be replayed across unrelated operations.
- Retain records for audit/replay. There is no automatic 24-hour expiration.

Redis remains responsible for hashed refresh-token storage; it is not the financial idempotency store or distributed lock.

## Tradeoffs
- Adds a database lookup and unique-key write to each financial operation.
- Existing legacy idempotency rows with an incompatible response format must be cleared during migration.
- Typed response serialization must remain backward-compatible when response contracts evolve.
- The same database transaction and unique constraint prevent both duplicate responses and duplicate financial writes.

## Rejected alternatives
- **Client retry without a server-side guard**: Unsafe for financial operations.
- **Redis-only responses or pre-commit caching**: A process/database failure can leave a cached success response without committed ledger entries.
- **A unique constraint without transactional replay**: Detects duplicates but can surface avoidable errors instead of the original successful response.
