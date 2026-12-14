namespace NairaLedger.Application.Interfaces;

/// <summary>
/// Provides information about the authenticated caller for the current request.
/// Implemented at the presentation boundary so the Application layer can enforce
/// ownership rules without depending on ASP.NET Core primitives.
/// </summary>
public interface ICurrentUser
{
    /// <summary>
    /// The authenticated user's identifier, or <c>null</c> when the request is anonymous.
    /// </summary>
    Guid? UserId { get; }

    /// <summary>
    /// True when the caller is authenticated.
    /// </summary>
    bool IsAuthenticated { get; }

    /// <summary>
    /// True when the caller is in the <c>Admin</c> role.
    /// </summary>
    bool IsAdmin { get; }

    /// <summary>
    /// Returns whether the caller is a member of the supplied role.
    /// </summary>
    bool IsInRole(string role);
}
