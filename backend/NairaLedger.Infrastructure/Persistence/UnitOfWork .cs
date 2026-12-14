using NairaLedger.Application.Exceptions;
using Npgsql;

namespace NairaLedger.Infrastructure.Persistence;

public class UnitOfWork : IUnitOfWork
{
    private readonly NairaLedgerDbContext _context;
    private IDbContextTransaction? _transaction;

    public UnitOfWork(NairaLedgerDbContext context) => _context = context;

    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await _context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsIdempotencyConflict(ex))
        {
            // A concurrent request won the race for this idempotency key. The
            // caller replays the stored response instead of surfacing a 500.
            throw new DuplicateIdempotencyKeyException();
        }
        catch (DbUpdateException ex) when (IsReversalConflict(ex))
        {
            // The filtered unique index allows only one reversal per original.
            throw new DuplicateReversalException();
        }
    }

    public async Task BeginTransactionAsync(CancellationToken cancellationToken = default)
    {
        _transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
    }

    public async Task CommitTransactionAsync(CancellationToken cancellationToken = default)
    {
        if (_transaction is not null)
        {
            await _transaction.CommitAsync(cancellationToken);
            await _transaction.DisposeAsync();
            _transaction = null;
        }
    }

    public async Task RollbackTransactionAsync(CancellationToken cancellationToken = default)
    {
        if (_transaction is not null)
        {
            await _transaction.RollbackAsync(cancellationToken);
            await _transaction.DisposeAsync();
            _transaction = null;

            // Drop entities staged by the failed attempt so a later unit of work
            // cannot accidentally persist them.
            _context.ChangeTracker.Clear();
        }
    }

    public async Task LockWalletsAsync(
        IReadOnlyCollection<Guid> walletIds,
        CancellationToken cancellationToken = default)
    {
        if (walletIds.Count == 0)
            return;

        if (_transaction is null)
            throw new InvalidOperationException(
                "Wallet locks can only be acquired inside a database transaction.");

        // Deterministic ordering prevents A->B and B->A transfers from deadlocking.
        foreach (var walletId in walletIds.Distinct().OrderBy(id => id))
        {
            await _context.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"Wallets\" WHERE \"Id\" = {walletId} FOR UPDATE",
                cancellationToken);
        }
    }

    public async Task LockTransactionAsync(Guid transactionId, CancellationToken cancellationToken = default)
    {
        if (_transaction is null)
            throw new InvalidOperationException(
                "Transaction locks can only be acquired inside a database transaction.");

        await _context.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"Transactions\" WHERE \"Id\" = {transactionId} FOR UPDATE",
            cancellationToken);
    }

    private static bool IsIdempotencyConflict(DbUpdateException ex) =>
        ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation
        } postgres &&
        string.Equals(
            postgres.ConstraintName,
            "PK_IdempotencyRecords",
            StringComparison.Ordinal);

    private static bool IsReversalConflict(DbUpdateException ex) =>
        ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation
        } postgres &&
        string.Equals(
            postgres.ConstraintName,
            "UX_Transactions_OriginalTransactionId",
            StringComparison.Ordinal);
}
