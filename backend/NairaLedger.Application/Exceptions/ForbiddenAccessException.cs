namespace NairaLedger.Application.Exceptions;

/// <summary>
/// Raised when an authenticated caller attempts to act on a resource they do not own.
/// Mapped to HTTP 403 by the API exception middleware.
/// </summary>
public class ForbiddenAccessException : Exception
{
    public ForbiddenAccessException(string message = "You are not authorized to access this resource.")
        : base(message)
    {
    }
}
