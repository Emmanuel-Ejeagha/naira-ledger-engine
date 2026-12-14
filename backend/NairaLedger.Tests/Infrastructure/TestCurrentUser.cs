namespace NairaLedger.Tests.Infrastructure;

internal sealed class TestCurrentUser : ICurrentUser
{
    public static readonly Guid AdminUserId = new("99999999-9999-9999-9999-999999999999");

    public Guid? UserId => AdminUserId;
    public bool IsAuthenticated => true;
    public bool IsAdmin => true;
    public bool IsInRole(string role) => string.Equals(role, "Admin", StringComparison.Ordinal);
}
