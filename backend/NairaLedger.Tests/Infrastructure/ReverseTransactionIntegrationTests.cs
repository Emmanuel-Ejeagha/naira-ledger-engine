using MediatR;
using NairaLedger.Application.Idempotency;

namespace NairaLedger.Tests.Infrastructure;

/// <summary>
/// PostgreSQL-backed tests for atomic and concurrent reversal behavior.
/// </summary>
public class ReverseTransactionIntegrationTests : IntegrationTestBase
{
    [Fact]
    public async Task ReverseThenRepeat_ShouldPersistOneLinkedReversalAndReplayResponse()
    {
        var (sender, recipient) = await CreateWalletPairAsync();
        var original = await CreateOriginalAsync(sender.Id, recipient.Id, 1000m);

        var first = await ReverseInNewScopeAsync(original.Id);
        var second = await ReverseInNewScopeAsync(original.Id);

        second.ReversalTransactionId.Should().Be(first.ReversalTransactionId);

        using var scope = ServiceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NairaLedgerDbContext>();
        var ledger = scope.ServiceProvider.GetRequiredService<ILedgerQueryService>();
        var idempotency = scope.ServiceProvider.GetRequiredService<IIdempotencyStore>();

        (await db.Transactions.CountAsync(t => t.OriginalTransactionId == original.Id)).Should().Be(1);
        (await db.Transactions.SingleAsync(t => t.Id == original.Id)).Status.Should().Be(TransactionStatus.Reversed);

        var reversal = await db.Transactions.Include(t => t.Entries)
            .SingleAsync(t => t.Id == first.ReversalTransactionId);
        reversal.OriginalTransactionId.Should().Be(original.Id);
        reversal.Type.Should().Be(TransactionType.Reversal);
        reversal.InitiatedByUserId.Should().Be(TestCurrentUser.AdminUserId);
        reversal.Entries.Sum(e => e.Direction == LedgerEntryDirection.Debit ? e.Amount : -e.Amount)
            .Should().Be(0);
        reversal.Entries.Should().OnlyContain(e => e.Amount > 0);

        (await ledger.GetBalanceAsync(sender.Id)).Should().Be(0);
        (await ledger.GetBalanceAsync(recipient.Id)).Should().Be(0);

        var key = IdempotencyKeyScope.Create($"reversal:{original.Id:N}", "single-reversal");
        var stored = await idempotency.GetResponseAsync<ReverseTransactionResponse>(key, CancellationToken.None);
        stored.Should().NotBeNull();
        stored!.ReversalTransactionId.Should().Be(first.ReversalTransactionId);
    }

    [Fact]
    public async Task TwoSimultaneousReversals_ShouldCreateOnlyOneReversal()
    {
        var (sender, recipient) = await CreateWalletPairAsync();
        var original = await CreateOriginalAsync(sender.Id, recipient.Id, 500m);

        var responses = await Task.WhenAll(
            ReverseInNewScopeAsync(original.Id),
            ReverseInNewScopeAsync(original.Id));

        responses.Select(r => r.ReversalTransactionId).Distinct().Should().HaveCount(1);

        using var scope = ServiceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NairaLedgerDbContext>();
        (await db.Transactions.CountAsync(t => t.OriginalTransactionId == original.Id)).Should().Be(1);
        (await db.Transactions.CountAsync(t => t.Type == TransactionType.Reversal)).Should().Be(1);
    }

    [Fact]
    public async Task ConcurrentReversalsWithOverlappingWallets_ShouldNotDeadlockOrOverdraw()
    {
        var sender = await CreateWalletAsync();
        var recipient = await CreateWalletAsync();

        // Give both wallets enough available balance for either lock acquisition
        // order. Starting at zero would make the second reversal legitimately fail.
        var bankFloatId = new Guid("00000000-0000-0000-0000-000000000001");
        _ = await CreateOriginalAsync(bankFloatId, sender.Id, 1000m);
        _ = await CreateOriginalAsync(bankFloatId, recipient.Id, 1000m);

        var firstOriginal = await CreateOriginalAsync(sender.Id, recipient.Id, 250m);
        var secondOriginal = await CreateOriginalAsync(recipient.Id, sender.Id, 250m);

        var responses = await Task.WhenAll(
            ReverseInNewScopeAsync(firstOriginal.Id),
            ReverseInNewScopeAsync(secondOriginal.Id));

        responses.Should().HaveCount(2);

        using var scope = ServiceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NairaLedgerDbContext>();
        var ledger = scope.ServiceProvider.GetRequiredService<ILedgerQueryService>();

        (await db.Transactions.CountAsync(t => t.Type == TransactionType.Reversal)).Should().Be(2);
        (await ledger.GetBalanceAsync(sender.Id)).Should().Be(1000m);
        (await ledger.GetBalanceAsync(recipient.Id)).Should().Be(1000m);
        (await db.Transactions.SingleAsync(t => t.Id == firstOriginal.Id)).Status.Should().Be(TransactionStatus.Reversed);
        (await db.Transactions.SingleAsync(t => t.Id == secondOriginal.Id)).Status.Should().Be(TransactionStatus.Reversed);
    }

    [Fact]
    public async Task ReversalWithInsufficientBalance_ShouldRollbackAndLeaveOriginalCompleted()
    {
        var sender = await CreateWalletAsync();
        var recipient = await CreateWalletAsync();
        var thirdWallet = await CreateWalletAsync();
        var original = await CreateOriginalAsync(sender.Id, recipient.Id, 1000m);

        // Spend the recipient's proceeds before attempting the reversal.
        _ = await CreateOriginalAsync(recipient.Id, thirdWallet.Id, 1000m);

        Func<Task> act = () => ReverseInNewScopeAsync(original.Id);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Insufficient funds for reversal*");

        using var scope = ServiceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NairaLedgerDbContext>();
        var ledger = scope.ServiceProvider.GetRequiredService<ILedgerQueryService>();

        (await db.Transactions.SingleAsync(t => t.Id == original.Id)).Status.Should().Be(TransactionStatus.Completed);
        (await db.Transactions.CountAsync(t => t.OriginalTransactionId == original.Id)).Should().Be(0);
        (await ledger.GetBalanceAsync(recipient.Id)).Should().Be(0);
    }

    [Fact]
    public async Task DatabaseUniqueIndex_ShouldRejectSecondReversalForSameOriginal()
    {
        var (sender, recipient) = await CreateWalletPairAsync();
        var original = await CreateOriginalAsync(sender.Id, recipient.Id, 100m);
        var independentOriginal = CreateIndependentCopyWithSameId(original);

        var first = Transaction.CreateReversal(original, null);
        var second = Transaction.CreateReversal(independentOriginal, null);

        using var scope = ServiceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NairaLedgerDbContext>();
        db.Transactions.AddRange(first, second);

        Func<Task> act = () => db.SaveChangesAsync();

        await act.Should().ThrowAsync<DbUpdateException>();
        db.ChangeTracker.Clear();
        (await db.Transactions.CountAsync(t => t.OriginalTransactionId == original.Id)).Should().Be(0);
    }

    [Fact]
    public async Task ReversingAReversal_ShouldBeRejectedWithoutChangingLedger()
    {
        var (sender, recipient) = await CreateWalletPairAsync();
        var original = await CreateOriginalAsync(sender.Id, recipient.Id, 100m);
        var first = await ReverseInNewScopeAsync(original.Id);

        Func<Task> act = () => ReverseInNewScopeAsync(first.ReversalTransactionId);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*cannot be reversed again*");

        using var scope = ServiceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NairaLedgerDbContext>();
        var ledger = scope.ServiceProvider.GetRequiredService<ILedgerQueryService>();

        (await db.Transactions.CountAsync(t => t.Type == TransactionType.Reversal)).Should().Be(1);
        (await ledger.GetBalanceAsync(sender.Id)).Should().Be(0);
        (await ledger.GetBalanceAsync(recipient.Id)).Should().Be(0);
    }

    private async Task<(Wallet Sender, Wallet Recipient)> CreateWalletPairAsync()
    {
        var sender = await CreateWalletAsync();
        var recipient = await CreateWalletAsync();
        return (sender, recipient);
    }

    private async Task<Wallet> CreateWalletAsync()
    {
        using var scope = ServiceProvider.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IWalletRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var wallet = new Wallet(new UserId(Guid.NewGuid()));

        await repository.AddAsync(wallet, CancellationToken.None);
        await unitOfWork.SaveChangesAsync();
        return wallet;
    }

    private async Task<Transaction> CreateOriginalAsync(Guid debitWalletId, Guid creditWalletId, decimal amount)
    {
        using var scope = ServiceProvider.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<ITransactionRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var transaction = new Transaction(
            TransactionReference.Generate(),
            TransactionType.Transfer,
            new List<LedgerEntry>
            {
                new(debitWalletId, amount, LedgerEntryDirection.Debit, "Original debit"),
                new(creditWalletId, amount, LedgerEntryDirection.Credit, "Original credit")
            },
            null);

        await repository.AddAsync(transaction, CancellationToken.None);
        await unitOfWork.SaveChangesAsync();
        return transaction;
    }

    private async Task<ReverseTransactionResponse> ReverseInNewScopeAsync(Guid originalTransactionId)
    {
        using var scope = ServiceProvider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        return await mediator.Send(new ReverseTransactionCommand(originalTransactionId, null));
    }

    private static Transaction CreateIndependentCopyWithSameId(Transaction original)
    {
        var copy = new Transaction(
            TransactionReference.Generate(),
            original.Type,
            original.Entries.Select(e => new LedgerEntry(e.WalletId, e.Amount, e.Direction, e.Description)).ToList(),
            original.InitiatedByUserId);
        typeof(Transaction).GetProperty(nameof(Transaction.Id))!.SetValue(copy, original.Id);
        return copy;
    }
}
