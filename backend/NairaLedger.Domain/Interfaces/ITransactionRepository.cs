namespace NairaLedger.Domain.Interfaces;


public interface ITransactionRepository
{
    /// <summary>
    /// Retrieves a transaction by its unique identifier.
    /// </summary>
    /// <param name="transactionId">The unique identifier of the transaction.</param>
    /// <returns>The transaction with the specified ID, or null if not found.</returns>
    Task<Transaction?> GetByIdAsync(Guid transactionId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a transaction with all its ledger entries
    /// </summary>
    /// <param name="transactionId">The unique identifier of the transaction.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Returns the Id with entries</returns>
    Task<Transaction?> GetByIdWithEntriesAsync(Guid  transactionId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the reversal linked to an original transaction, if one exists.
    /// </summary>
    Task<Transaction?> GetReversalByOriginalIdAsync(Guid originalTransactionId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists a new transaction.
    /// </summary>
    /// <param name="transaction">The transaction to be added.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task AddAsync(Transaction transaction, CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Checks if a transaction with the specified reference exists.
    /// </summary>
    /// <param name="reference">The reference to check for existence.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>True if a transaction with the specified reference exists; otherwise, false.</returns>
    Task<bool> ExistsByReferenceAsync(TransactionReference reference, CancellationToken cancellationToken = default);
}
