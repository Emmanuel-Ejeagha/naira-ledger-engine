namespace NairaLedger.Application.Interfaces;

/// <summary>
/// Abstraction for transactional persistence across multiple repositories.
/// </summary>
public interface IUnitOfWork
{
    /// <summary>
    /// Persists all changes made within the current transaction.
    /// </summary>
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Begins a database transaction.
    /// </summary>
    Task BeginTransactionAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Commits the current transaction.
    /// </summary>
    Task CommitTransactionAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Rolls back the current transaction.
    /// </summary>
    Task RollbackTransactionAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Acquires row-level locks on the supplied wallets for the duration of the
    /// current transaction. Locks are always taken in a deterministic order so
    /// opposing transfers cannot deadlock each other.
    /// </summary>
    Task LockWalletsAsync(IReadOnlyCollection<Guid> walletIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// Locks an original transaction row before its status and reversal linkage
    /// are evaluated. This serializes duplicate reversals of the same transaction.
    /// </summary>
    Task LockTransactionAsync(Guid transactionId, CancellationToken cancellationToken = default);
}
