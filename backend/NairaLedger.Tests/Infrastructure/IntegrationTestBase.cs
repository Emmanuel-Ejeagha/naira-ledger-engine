using NairaLedger.Infrastructure.Services;

namespace NairaLedger.Tests.Infrastructure;

public abstract class IntegrationTestBase : IAsyncLifetime
{
    protected PostgreSqlContainer PostgresContainer { get; private set; } = null!;
    protected RedisContainer RedisContainer { get; private set; } = null!;
    protected IServiceProvider ServiceProvider { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        PostgresContainer = new PostgreSqlBuilder("postgres:16-alpine")
            .WithDatabase("naira_ledger_test")
            .WithUsername("test_user")
            .WithPassword("test_pass")
            .Build();

        RedisContainer = new RedisBuilder("redis:7-alpine")
            .Build();

        await PostgresContainer.StartAsync();
        await RedisContainer.StartAsync();

        var services = new ServiceCollection();

        // Fake configuration
        var configBuilder = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ASPNETCORE_ENVIRONMENT"] = "Development",
                ["ConnectionStrings:DefaultConnection"] = PostgresContainer.GetConnectionString(),
                ["Redis:ConnectionString"] = RedisContainer.GetConnectionString(),
                ["Jwt:Secret"] = "AJnkfbcuuiJFjZRJkfnioNikloNknIKNDIOAkmnfnblnlnlnfaE",
                ["Jwt:Issuer"] = "TestIssuer",
                ["Jwt:Audience"] = "TestAudience",
                ["Jwt:AccessTokenExpirationMinutes"] = "15",
                ["Paystack:SecretKey"] = "test_secret",
                ["Smtp:Host"] = "localhost",
                ["Smtp:Port"] = "1025",
                ["Smtp:Username"] = "",
                ["Smtp:Password"] = "",
                ["Smtp:FromAddress"] = "no-reply@test.com",
                ["Smtp:FromName"] = "Test"
            });

        var configuration = configBuilder.Build();

        services.AddSingleton<IConfiguration>(configuration);

        // Add application & infrastructure
        services.AddApplication();       
        services.AddInfrastructure(configuration);

        // Financial handlers receive an authenticated administrator through the
        // same Application abstraction used by the WebApi.
        services.AddScoped<ICurrentUser, TestCurrentUser>();

        // Keep external email delivery out of integration tests. The SMTP service
        // uses localhost:1025 from the test configuration and exercises failure
        // propagation without calling SendGrid.
        services.AddScoped<IEmailService, EmailService>();

        // The production real-time notifier lives in WebApi and depends on SignalR.
        // Tests exercise the outbox/event pipeline, so a no-op transport is enough.
        services.AddScoped<IRealTimeNotifier, NoOpRealTimeNotifier>();

        // Add logging
        services.AddLogging();

        ServiceProvider = services.BuildServiceProvider();

        // Apply migrations
        using var scope = ServiceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NairaLedgerDbContext>();
        await db.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        if (PostgresContainer is not null)
            await PostgresContainer.DisposeAsync();
        if (RedisContainer is not null)
            await RedisContainer.DisposeAsync();
    }
}