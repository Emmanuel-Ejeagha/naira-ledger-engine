namespace NairaLedger.Application.Exceptions;

/// <summary>
/// Raised when a concurrent request used the same idempotency key. The winning
/// request's stored response is returned by the caller.
/// </summary>
public sealed class DuplicateIdempotencyKeyException : Exception
{
    public DuplicateIdempotencyKeyException()
        : base("A concurrent request with the same idempotency key was already processed.")
    {
    }
}
