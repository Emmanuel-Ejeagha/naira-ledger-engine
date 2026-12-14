using NairaLedger.Domain.Aggregates;
using NairaLedger.Domain.Interfaces;

namespace NairaLedger.WebApi.Authorization;

/// <summary>
/// Resolves whether the current caller may read or operate on a wallet.
/// Admins may access any wallet; regular users may only access their own.
/// </summary>
public class WalletAccessGuard
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IWalletRepository _walletRepository;

    public WalletAccessGuard(IHttpContextAccessor httpContextAccessor, IWalletRepository walletRepository)
    {
        _httpContextAccessor = httpContextAccessor;
        _walletRepository = walletRepository;
    }

    /// <summary>
    /// Returns the caller's user id, or null when unauthenticated.
    /// </summary>
    public Guid? CallerUserId => _httpContextAccessor.HttpContext?.User.GetUserId();

    /// <summary>
    /// Returns true when the caller is an authenticated administrator.
    /// </summary>
    public bool IsAdmin => _httpContextAccessor.HttpContext?.User.IsAdmin() == true;

    /// <summary>
    /// Determines whether the caller owns the wallet (or is an admin).
    /// Returns false when the wallet does not exist to avoid leaking identifiers.
    /// </summary>
    public async Task<bool> CanAccessAsync(Guid walletId, CancellationToken cancellationToken = default)
    {
        if (IsAdmin) return true;

        var callerId = CallerUserId;
        if (callerId is null) return false;

        var wallet = await _walletRepository.GetByIdAsync(walletId, cancellationToken);
        return wallet is not null && wallet.UserId.Value == callerId.Value;
    }

    /// <summary>
    /// Returns the wallet when the caller may access it, otherwise null.
    /// Callers should surface null as 404 to avoid leaking wallet existence.
    /// </summary>
    public async Task<Wallet?> GetAccessibleWalletAsync(Guid walletId, CancellationToken cancellationToken = default)
    {
        var wallet = await _walletRepository.GetByIdAsync(walletId, cancellationToken);
        if (wallet is null) return null;
        if (IsAdmin) return wallet;

        var callerId = CallerUserId;
        return callerId is not null && wallet.UserId.Value == callerId.Value ? wallet : null;
    }
}
