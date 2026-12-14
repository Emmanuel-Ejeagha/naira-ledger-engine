namespace NairaLedger.Tests.Infrastructure;

public class IdempotencyStoreTests : IntegrationTestBase
{
    private IIdempotencyStore Store => ServiceProvider.GetRequiredService<IIdempotencyStore>();
    private IUnitOfWork UnitOfWork => ServiceProvider.GetRequiredService<IUnitOfWork>();

    [Fact]
    public async Task StoreAndRetrieve_ShouldReturnSameResponse()
    {
        var key = Guid.NewGuid().ToString();
        var response = new TestIdempotentResponse(Guid.NewGuid(), "ok");

        await Store.StoreResponseAsync(key, response, CancellationToken.None);
        await UnitOfWork.SaveChangesAsync(); // persist

        var retrieved = await Store.GetResponseAsync<TestIdempotentResponse>(key, CancellationToken.None);
        retrieved.Should().BeEquivalentTo(response);
    }

    [Fact]
    public async Task DuplicateKey_ShouldReturnFirstResponse()
    {
        var key = Guid.NewGuid().ToString();
        var first = new TestIdempotentResponse(Guid.NewGuid(), "first");
        var second = new TestIdempotentResponse(Guid.NewGuid(), "second");

        await Store.StoreResponseAsync(key, first, CancellationToken.None);
        await UnitOfWork.SaveChangesAsync();

        var retrieved = await Store.GetResponseAsync<TestIdempotentResponse>(key, CancellationToken.None);
        retrieved!.Message.Should().Be("first");

        // Use a second scope to model a concurrent request: its DbContext does not
        // track the winning record, so the collision is detected by PostgreSQL.
        Func<Task> duplicate = async () =>
        {
            using var scope = ServiceProvider.CreateScope();
            var store = scope.ServiceProvider.GetRequiredService<IIdempotencyStore>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            await store.StoreResponseAsync(key, second, CancellationToken.None);
            await unitOfWork.SaveChangesAsync();
        };

        await duplicate.Should().ThrowAsync<DuplicateIdempotencyKeyException>();

        var stillFirst = await Store.GetResponseAsync<TestIdempotentResponse>(key, CancellationToken.None);
        stillFirst!.Message.Should().Be("first");
    }

    private sealed record TestIdempotentResponse(Guid Id, string Message);
}
