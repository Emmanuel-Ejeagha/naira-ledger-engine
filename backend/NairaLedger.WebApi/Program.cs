using System.Security.Cryptography;
using Microsoft.AspNetCore.HttpOverrides;
using NairaLedger.Infrastructure.Services;
using NairaLedger.WebApi.Configuration;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog.Events;
using Serilog.Formatting.Json;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

// ── Production configuration guard ──────────────────
// Fail fast (before any service is constructed) when a production deployment is
// missing secrets or still points at development defaults.
ProductionConfigurationValidator.Validate(builder.Configuration, builder.Environment);

// ── Serilog ──────────────────────────────────────────
builder.Host.UseSerilog((ctx, lc) =>
{
    lc.ReadFrom.Configuration(ctx.Configuration)
        .Enrich.FromLogContext()
        .Enrich.WithCorrelationId();

    // CloudWatch receives one structured JSON event per line in production.
    // Development keeps the readable console format. Configure the sink here
    // rather than in appsettings so it is not registered twice.
    if (ctx.HostingEnvironment.IsDevelopment())
        lc.WriteTo.Console();
    else
        lc.WriteTo.Console(new JsonFormatter());
});

// ── OpenTelemetry (opt-in OTLP export) ──────────────
// No collector is required for local development. When an OTLP endpoint is
// configured (for example an ADOT collector sidecar), export traces and metrics
// without recording SQL statements or secret-bearing query strings.
var otlpEndpointValue = builder.Configuration["OpenTelemetry:OtlpEndpoint"];
if (!string.IsNullOrWhiteSpace(otlpEndpointValue))
{
    if (!Uri.TryCreate(otlpEndpointValue, UriKind.Absolute, out var otlpEndpoint)
        || (otlpEndpoint.Scheme != Uri.UriSchemeHttp && otlpEndpoint.Scheme != Uri.UriSchemeHttps))
    {
        throw new InvalidOperationException(
            "OpenTelemetry:OtlpEndpoint must be an absolute HTTP or HTTPS URL.");
    }

    builder.Services.AddOpenTelemetry()
        .ConfigureResource(resource => resource.AddService(
            serviceName: "NairaLedger.WebApi",
            serviceVersion: typeof(Program).Assembly.GetName().Version?.ToString() ?? "unknown"))
        .WithTracing(tracing => tracing
            .AddAspNetCoreInstrumentation(options =>
            {
                options.RecordException = true;
                options.Filter = context => !context.Request.Path.StartsWithSegments("/health");
                options.EnrichWithHttpRequest = (activity, request) =>
                {
                    // Verification links and SignalR can carry tokens in the query
                    // string. Export only the sanitized origin and path.
                    var requestPath = $"{request.PathBase}{request.Path}";
                    var sanitizedUrl = $"{request.Scheme}://{request.Host}{requestPath}";
                    activity.SetTag("url.full", sanitizedUrl);
                    activity.SetTag("http.url", sanitizedUrl);
                    activity.SetTag("http.target", requestPath);
                    activity.SetTag("url.query", null);
                };
            })
            .AddHttpClientInstrumentation()
            .AddOtlpExporter(options => options.Endpoint = otlpEndpoint))
        .WithMetrics(metrics => metrics
            .AddAspNetCoreInstrumentation()
            .AddHttpClientInstrumentation()
            .AddRuntimeInstrumentation()
            .AddOtlpExporter(options => options.Endpoint = otlpEndpoint));
}

// ── JWT signing secret ──────────────────────────────
// In development, allow an ephemeral signing key so no secret needs to be committed.
// Production is rejected above if Jwt:Secret is missing or weak.
var jwtSecret = builder.Configuration["Jwt:Secret"];
if (string.IsNullOrWhiteSpace(jwtSecret))
{
    if (!builder.Environment.IsDevelopment())
        throw new InvalidOperationException("Jwt:Secret is required in non-development environments.");

    jwtSecret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
    builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Jwt:Secret"] = jwtSecret
    });
    Console.Error.WriteLine(
        "Warning: no Jwt:Secret configured; using an ephemeral development signing key. " +
        "Tokens will be invalidated on restart.");
}

// ── Infrastructure & Application ────────────────────
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddApplication();

// ── Current user (authorization) ────────────────────
builder.Services.AddScoped<ICurrentUser, CurrentUser>();
builder.Services.AddScoped<WalletAccessGuard>();

// ── Swagger (development / explicit opt-in only) ────
var swaggerEnabled = builder.Environment.IsDevelopment()
    || builder.Configuration.GetValue<bool>("Swagger:Enabled");
if (swaggerEnabled)
{
    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerGen(options =>
    {
        options.SwaggerDoc("v1", new OpenApiInfo
        {
            Title = "NairaLedger API",
            Version = "v1",
            Description = "Production-grade Digital Wallet & Double-Entry Ledger"
        });

        options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
        {
            Name = "Authorization",
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            In = ParameterLocation.Header,
            Description = "Enter your JWT token **WITHOUT** the 'Bearer' prefix – it will be added automatically."
        });

        options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference("Bearer", document)] = []
        });

        options.OperationFilter<AuthorizeCheckOperationFilter>();
    });
}

// ── Authentication & Authorization ──────────────────
var jwtSettings = builder.Configuration.GetSection("Jwt").Get<JwtSettings>()
    ?? throw new InvalidOperationException("JWT configuration is missing.");

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        RequireExpirationTime = true,
        RequireSignedTokens = true,
        ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 },
        ValidIssuer = builder.Configuration["Jwt:Issuer"],
        ValidAudience = builder.Configuration["Jwt:Audience"],
        RoleClaimType = ClaimTypes.Role,
        NameClaimType = ClaimTypes.Name,
        ClockSkew = TimeSpan.FromSeconds(30),
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSettings.Secret))
        {
            KeyId = "NairaLedgerSigningKey"
        }
    };
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            var accessToken = context.Request.Query["access_token"];
            var path = context.HttpContext.Request.Path;
            if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs"))
                context.Token = accessToken;

            return Task.CompletedTask;
        }
    };
});

builder.Services.AddHttpContextAccessor();

// ── CORS ─────────────────────────────────────────────
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
if (allowedOrigins.Length == 0 && builder.Environment.IsDevelopment())
    allowedOrigins = ["http://localhost:3000"];

allowedOrigins = allowedOrigins
    .Where(origin => !string.IsNullOrWhiteSpace(origin))
    .Select(origin => origin.Trim().TrimEnd('/'))
    .Distinct(StringComparer.OrdinalIgnoreCase)
    .ToArray();

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy =>
    {
        if (allowedOrigins.Length > 0)
        {
            policy.WithOrigins(allowedOrigins)
                .AllowAnyHeader()
                .AllowAnyMethod()
                .AllowCredentials();
        }
    });
});

builder.Services.AddAuthorization(options =>
{
    Policies.Configure(options);
});

// ── Forwarded headers (ALB / reverse proxy) ─────────
var trustForwardedHeaders = builder.Configuration.GetValue<bool>("ReverseProxy:TrustForwardedHeaders");
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor
        | ForwardedHeaders.XForwardedProto
        | ForwardedHeaders.XForwardedHost;
    options.ForwardLimit = 1;

    if (trustForwardedHeaders)
    {
        // The ALB address is not static; only trust forwarded headers when the
        // deployment explicitly enables this (the ALB is the only reachable hop).
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
    }
});

// ── SignalR ─────────────────────────────────────────
builder.Services.AddSignalR(options =>
{
    options.EnableDetailedErrors = builder.Environment.IsDevelopment();
    options.KeepAliveInterval = TimeSpan.FromSeconds(30);
    options.ClientTimeoutInterval = TimeSpan.FromSeconds(60);
    options.MaximumReceiveMessageSize = 32 * 1024; // 32 KB
});
builder.Services.AddScoped<IRealTimeNotifier, SignalRRealTimeNotifier>();

// ── Rate Limiting ───────────────────────────────────
builder.Services.AddRateLimiter(options =>
{
    options.AddFixedWindowLimiter("strict", config =>
    {
        config.PermitLimit = 5;
        config.Window = TimeSpan.FromMinutes(1);
    });
    options.AddFixedWindowLimiter("moderate", config =>
    {
        config.PermitLimit = 20;
        config.Window = TimeSpan.FromMinutes(1);
    });
    options.AddFixedWindowLimiter("relaxed", config =>
    {
        config.PermitLimit = 100;
        config.Window = TimeSpan.FromMinutes(1);
    });
});

// ── Health Checks ───────────────────────────────────
builder.Services.AddHealthChecks()
    .AddNpgSql(builder.Configuration.GetConnectionString("DefaultConnection")!, name: "PostgreSQL")
    .AddRedis(sp => sp.GetRequiredService<IConnectionMultiplexer>(), name: "Redis");

var app = builder.Build();

// ── Middleware Pipeline ─────────────────────────────
app.UseForwardedHeaders();
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<ExceptionHandlingMiddleware>();

// Serilog's request template uses Path rather than Path + QueryString, avoiding
// verification tokens and SignalR access tokens in request logs.
app.UseSerilogRequestLogging(options =>
{
    options.MessageTemplate =
        "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0000} ms";
    options.GetLevel = (context, _, exception) =>
    {
        if (exception is not null) return LogEventLevel.Error;
        return context.Request.Path.StartsWithSegments("/health")
            ? LogEventLevel.Debug
            : LogEventLevel.Information;
    };
});

if (swaggerEnabled)
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "NairaLedgerEngine API v1");
    });
}

// When TLS terminates at the load balancer, HTTPS is enforced there and the app
// trusts X-Forwarded-Proto. Redirecting again inside the container can loop.
if (!trustForwardedHeaders)
    app.UseHttpsRedirection();

app.UseRateLimiter();
app.UseCors("AllowFrontend");
app.UseDefaultFiles();
app.UseStaticFiles();

app.UseAuthentication();
app.UseAuthorization();

// ── Endpoints ───────────────────────────────────────
app.MapAuthEndpoints();
app.MapWalletEndpoints();
app.MapKycEndpoints();
app.MapTransferEndpoints();
app.MapTransactionEndpoints();
app.MapWebhookEndpoints();
app.MapAdminEndpoints();
app.MapRedisEndpoints();

// ── SignalR Hub ─────────────────────────────────────
app.MapHub<NotificationHub>("/hubs/notifications")
    .RequireCors("AllowFrontend");

// ── Health Checks ───────────────────────────────────
app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false
});
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = _ => true,
    ResponseWriter = UIResponseWriter.WriteHealthCheckUIResponse
});

// ── Hangfire Dashboard (Admin only, opt-in) ─────────
var hangfireDashboardEnabled = builder.Environment.IsDevelopment()
    || builder.Configuration.GetValue<bool>("Hangfire:DashboardEnabled");
if (hangfireDashboardEnabled)
{
    app.UseHangfireDashboard("/hangfire", new DashboardOptions
    {
        Authorization = new[] { new HangfireAuthorizationFilter() }
    });
}

// ── Migrate & Seed ──────────────────────────────────
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<NairaLedger.Infrastructure.Persistence.NairaLedgerDbContext>();
    await db.Database.MigrateAsync();
    await SeedData.InitializeAsync(scope.ServiceProvider);
}

// ── Recurring Jobs ──────────────────────────────────
try
{
    RecurringJob.AddOrUpdate<OutboxPublisherJob>(
        "outbox-publisher",
        job => job.ExecuteAsync(),
        Cron.Minutely);
}
catch (Exception ex)
{
    // Log and continue – the job will be added on next restart or manually
    var logger = app.Services.GetRequiredService<ILogger<Program>>();
    logger.LogWarning(ex, "Could not register recurring job. It may already be present.");
}
await app.RunAsync();

/// <summary>
/// Hangfire dashboard authorization: only authenticated administrators may view it.
/// </summary>
public class HangfireAuthorizationFilter : IDashboardAuthorizationFilter
{
    public bool Authorize(DashboardContext context)
    {
        var httpContext = context.GetHttpContext();
        var user = httpContext.User;
        return user.Identity?.IsAuthenticated == true && user.IsInRole("Admin");
    }
}
