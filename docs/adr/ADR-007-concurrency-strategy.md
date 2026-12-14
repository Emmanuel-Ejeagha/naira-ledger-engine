# ADR-007: Concurrency Strategy for Financial Writes

## Context
Multiple concurrent operations (funding, transfers, reversals) can target the same wallet. Without proper control, race conditions could lead to incorrect balances or double spending.

## Problem
How to prevent lost updates and ensure transactional integrity under concurrent load while balances are derived from immutable ledger entries.

## Decision
Use PostgreSQL row locks, wallet concurrency tokens, and atomic database transactions:

- Begin a database transaction before the balance check and ledger insertion.
- Lock every participating wallet with `SELECT ... FOR UPDATE` in deterministic GUID order. Deterministic ordering prevents opposing transfers from deadlocking each other.
- Read the sender's derived ledger balance only after acquiring the locks. A competing transfer therefore sees all previously committed entries before deciding whether funds are sufficient.
- Commit the transaction, ledger entries, and typed idempotency response atomically.
- Maintain a GUID `Version` concurrency token on wallet aggregates and bump it whenever EF Core saves a modified wallet. This is an optimistic token, not a database `rowversion`.
- Use the database's default `READ COMMITTED` behavior with explicit row locks; `Serializable` isolation is not required for the transfer algorithm.

## Tradeoffs
- Wallet row locks reduce throughput for operations touching the same wallet.
- Locking both wallets adds coordination but prevents concurrent double-spending and opposing-transfer deadlocks.
- Optimistic version checks may require retries for other state-changing wallet operations.
- The current implementation assumes PostgreSQL and must retain transaction-scoped lock behavior if the provider changes.

## Rejected alternatives
- **Application-level locking with Redis**: Adds distributed lock lifetime/failover complexity without improving correctness over database locks for this monolithic ledger.
- **Checking balance before locking**: Two requests can both observe sufficient funds and overdraw the wallet.
- **Serializable-only retries**: Unnecessary for the current transfer invariant and can increase abort/retry rates.
- **No locking**: Unacceptable for financial integrity.
