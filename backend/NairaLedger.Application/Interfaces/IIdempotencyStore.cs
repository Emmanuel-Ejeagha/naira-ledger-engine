namespace NairaLedger.Application.Interfaces;

/// <summary>
/// Persists idempotent command outcomes. The store is transactional: records are
/// staged in the current unit of work and committed atomically with the business
/// data they describe.
/// </summary>
public interface IIdempotencyStore
{
    /// <summary>
    /// Returns the stored response for the given scoped key, or null when the key
    /// has not been processed.
    /// </summary>
    Task<TResponse?> GetResponseAsync<TResponse>(string key, CancellationToken cancellationToken = default)
        where TResponse : class;

    /// <summary>
    /// Stages a response for the given scoped key. The caller must save the unit of
    /// work so the record commits in the same transaction as the business change.
    /// </summary>
    Task StoreResponseAsync<TResponse>(string key, TResponse response, CancellationToken cancellationToken = default)
        where TResponse : class;
}
