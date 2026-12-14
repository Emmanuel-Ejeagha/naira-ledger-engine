using NairaLedger.Application.Exceptions;

namespace NairaLedger.Application.Commands.Kyc;

public class SubmitKycHandler : IRequestHandler<SubmitKycCommand, Unit>
{
    private readonly IWalletRepository _walletRepo;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUser _currentUser;

    public SubmitKycHandler(IWalletRepository walletRepo, IUnitOfWork unitOfWork, ICurrentUser currentUser)
    {
        _walletRepo = walletRepo;
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
    }

    public async Task<Unit> Handle(SubmitKycCommand request, CancellationToken cancellationToken)
    {
        var wallet = await _walletRepo.GetByIdAsync(request.WalletId, cancellationToken);
        if (wallet is null) throw new InvalidOperationException("Wallet not found.");

        // C-04: users may only submit KYC for their own wallet.
        if (!_currentUser.IsAdmin &&
            (_currentUser.UserId is null || wallet.UserId.Value != _currentUser.UserId.Value))
        {
            throw new ForbiddenAccessException("You are not authorized to submit KYC for this wallet.");
        }

        wallet.SubmitKyc(request.FullName, request.IdNumber, request.IdType);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return Unit.Value;
    }
}
