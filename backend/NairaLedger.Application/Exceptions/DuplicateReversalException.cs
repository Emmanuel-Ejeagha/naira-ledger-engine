namespace NairaLedger.Application.Exceptions;

/// <summary>
/// Raised when PostgreSQL rejects a second reversal for the same original
/// transaction. The caller replays the winning reversal response.
/// </summary>
public sealed class DuplicateReversalException : Exception
{
    public DuplicateReversalException()
        : base("The transaction has already been reversed by a concurrent request.")
    {
    }
}
