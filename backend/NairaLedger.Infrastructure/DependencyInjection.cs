namespace NairaLedger.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Connection string 'DefaultConnection' is missing. Configure " +
                "ConnectionStrings:DefaultConnection (for example via the " +
                "ConnectionStrings__DefaultConnection environment variable).");
        }

        // Database
        services.AddDbContext<NairaLedgerDbContext>(options =>
            options.UseNpgsql(connectionString));

        // Identity
        services.AddIdentity<AppUser, AppRole>(options =>
        {
            options.Password.RequireDigit = true;
            options.Password.RequireLowercase = true;
            options.Password.RequireNonAlphanumeric = true;
            options.Password.RequireUppercase = true;
            options.Password.RequiredLength = 8;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Tokens.EmailConfirmationTokenProvider = "EmailConfirmationTokenProvider";
        })
        .AddEntityFrameworkStores<NairaLedgerDbContext>()
        .AddDefaultTokenProviders()
        .AddTokenProvider<EmailConfirmationTokenProvider<AppUser>>("EmailConfirmationTokenProvider");

        services.AddTransient<EmailConfirmationTokenProvider<AppUser>>();
        services.Configure<DataProtectionTokenProviderOptions>(options =>
        {
            options.TokenLifespan = TimeSpan.FromHours(2);
        });

        // Redis
        var env = configuration["ASPNETCORE_ENVIRONMENT"] ?? "Production";
        var isDevelopment = string.Equals(env, "Development", StringComparison.OrdinalIgnoreCase);
        var redisConnection = configuration["Redis:ConnectionString"];
        if (string.IsNullOrWhiteSpace(redisConnection))
            throw new InvalidOperationException(
                "Redis connection string is missing. Configure Redis:ConnectionString " +
                "(for example via the Redis__ConnectionString environment variable).");

        // ConfigurationOptions.Parse accepts both "host:port" and redis(s):// URIs,
        // including credentials, without manual URI/credential splitting.
        var redisOptions = ConfigurationOptions.Parse(redisConnection);
        redisOptions.AbortOnConnectFail = false;
        redisOptions.ConnectTimeout = 20000;
        redisOptions.SyncTimeout = 15000;
        redisOptions.AsyncTimeout = 15000;
        redisOptions.KeepAlive = 60;
        redisOptions.ReconnectRetryPolicy = new LinearRetry(5000);

        if (!isDevelopment)
        {
            // Production Redis (for example ElastiCache) requires TLS. A rediss:// URI
            // already enables it; otherwise default to TLS for safety.
            redisOptions.Ssl = true;
            redisOptions.SslProtocols = System.Security.Authentication.SslProtocols.Tls12
                | System.Security.Authentication.SslProtocols.Tls13;
        }

        var lazyRedis = new Lazy<IConnectionMultiplexer>(() =>
        {
            var multiplexer = ConnectionMultiplexer.Connect(redisOptions);
            multiplexer.ErrorMessage += (_, args) =>
                Console.Error.WriteLine($"Redis error: {args.Message}");
            multiplexer.ConnectionFailed += (_, args) =>
                Console.Error.WriteLine($"Redis connection failed: {args.Exception?.Message}");
            return multiplexer;
        });

        services.AddSingleton<IConnectionMultiplexer>(_ => lazyRedis.Value);

        // Hangfire
        services.AddHangfire(config =>
            config.UsePostgreSqlStorage(
                    options => options.UseNpgsqlConnection(connectionString),
                    new PostgreSqlStorageOptions
                    {
                        DistributedLockTimeout = TimeSpan.FromSeconds(30),
                        QueuePollInterval = TimeSpan.FromSeconds(15)
                    }));
        services.AddHangfireServer();

        // Repositories
        services.AddScoped<IWalletRepository, WalletRepository>();
        services.AddScoped<ITransactionRepository, TransactionRepository>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();

        // Core services
        services.AddScoped<IIdempotencyStore, IdempotencyStore>();
        services.AddScoped<ILedgerQueryService, LedgerQueryService>();
        services.AddScoped<ITransactionQueryService, TransactionQueryService>();
        services.AddScoped<IFraudEscalationService, FraudDetectionService>();
        services.AddScoped<IEmailService, EmailService>();
        services.AddScoped<IUserWalletResolver, WalletRepository>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<INotificationService, NotificationService>();

        // Settings
        services.Configure<PaystackSettings>(configuration.GetSection("Paystack"));

        // Paystack webhook service (HttpClient)
        services.AddHttpClient<IPaystackService, PaystackService>(client =>
        {
            client.BaseAddress = new Uri("https://api.paystack.co");
        });

        // Paystack payment gateway (HttpClient)
        services.AddHttpClient<IPaymentGateway, PaystackPaymentGateway>();

        // JWT & refresh tokens
        services.Configure<JwtSettings>(configuration.GetSection("Jwt"));
        services.AddScoped<ITokenService, JwtTokenService>();
        services.AddScoped<IRefreshTokenStore, RedisRefreshTokenStore>();

        // Outbox publisher
        services.AddScoped<OutboxPublisherJob>();

        // SMTP
        services.Configure<SmtpSettings>(configuration.GetSection("Smtp"));
        services.AddMemoryCache();

        return services;
    }
}