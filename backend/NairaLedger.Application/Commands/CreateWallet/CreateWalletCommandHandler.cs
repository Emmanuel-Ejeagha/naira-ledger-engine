using NairaLedger.Application.Exceptions;

namespace NairaLedger.Application.Commands.CreateWallet;

public class CreateWalletCommandHandler : IRequestHandler<CreateWalletCommand, CreateWalletResponse>
{
    private readonly IWalletRepository _walletRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUser _currentUser;
    private readonly ILogger<CreateWalletCommandHandler> _logger;

    public CreateWalletCommandHandler(
        IWalletRepository walletRepository,
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        ILogger<CreateWalletCommandHandler> logger)
    {
        _walletRepository = walletRepository;
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
        _logger = logger;
    }

    public async Task<CreateWalletResponse> Handle(CreateWalletCommand command, CancellationToken cancellationToken)
    {
        // C-05: a caller may not create wallets for another user.
        if (!_currentUser.IsAdmin &&
            (_currentUser.UserId is null || command.UserId.Value != _currentUser.UserId.Value))
        {
            throw new ForbiddenAccessException("You are not authorized to create a wallet for another user.");
        }

        var existingWallet = await _walletRepository.GetByUserIdAsync(command.UserId, cancellationToken);
        if (existingWallet is not null)
        {
            _logger.LogWarning("User {UserId} already has a wallet with ID {WalletId}", command.UserId, existingWallet.Id);
            return new CreateWalletResponse(existingWallet.Id, "A wallet already exists for this user.");
        }

        var tag = command.Tag is not null ? new WalletTag(command.Tag) : null;
        var wallet = new Wallet(command.UserId, tag);

        await _unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            await _walletRepository.AddAsync(wallet, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);

            _logger.LogInformation("Created wallet {WalletId} for user {UserId}", wallet.Id, command.UserId.Value);
            return new CreateWalletResponse(wallet.Id, "Wallet created successfully.");
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }
}