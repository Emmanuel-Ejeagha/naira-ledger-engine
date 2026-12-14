namespace NairaLedger.Infrastructure.Data;

public static class SeedData
{
    public static async Task InitializeAsync(IServiceProvider serviceProvider)
    {
        using var scope = serviceProvider.CreateScope();
        var services = scope.ServiceProvider;
        var userManager = services.GetRequiredService<UserManager<AppUser>>();
        var roleManager = services.GetRequiredService<RoleManager<AppRole>>();
        var context = services.GetRequiredService<NairaLedgerDbContext>();
        var configuration = services.GetRequiredService<IConfiguration>();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("SeedData");

        if (!await roleManager.RoleExistsAsync("Admin"))
            await roleManager.CreateAsync(new AppRole("Admin"));
        if (!await roleManager.RoleExistsAsync("User"))
            await roleManager.CreateAsync(new AppRole("User"));

        var adminEmail = configuration["Seed:AdminEmail"];
        if (string.IsNullOrWhiteSpace(adminEmail))
            adminEmail = "admin@nairawallet.ng";

        // Never ship a default administrator password. Operators must provide one via
        // configuration (Seed__AdminPassword) before an admin account is provisioned.
        var adminPassword = configuration["Seed:AdminPassword"];
        var admin = await userManager.FindByEmailAsync(adminEmail);

        if (admin is null && !string.IsNullOrWhiteSpace(adminPassword))
        {
            admin = new AppUser
            {
                UserName = adminEmail,
                Email = adminEmail,
                FullName = "NairaWallet Admin",
                EmailConfirmed = true
            };

            var result = await userManager.CreateAsync(admin, adminPassword);
            if (!result.Succeeded)
                throw new InvalidOperationException(
                    $"Failed to create seed admin user: {string.Join(", ", result.Errors.Select(e => e.Description))}");
        }
        else if (admin is null)
        {
            logger.LogWarning(
                "Seed admin account was not created because Seed:AdminPassword is not configured. " +
                "Set the Seed__AdminPassword environment variable (or Secrets Manager equivalent) to provision one.");
        }

        if (admin is not null)
        {
            if (!await userManager.IsInRoleAsync(admin, "Admin"))
            {
                var roleResult = await userManager.AddToRoleAsync(admin, "Admin");
                if (!roleResult.Succeeded)
                    throw new InvalidOperationException(
                        $"Failed to assign Admin role: {string.Join(", ", roleResult.Errors.Select(e => e.Description))}");
            }

            var adminWallet = await context.Wallets.FirstOrDefaultAsync(w => w.UserId == new UserId(admin.Id));
            if (adminWallet is null)
            {
                adminWallet = new Wallet(new UserId(admin.Id), new WalletTag("Admin Wallet"));
                context.Wallets.Add(adminWallet);
                await context.SaveChangesAsync();
            }
        }

        var systemEmail = configuration["Seed:SystemEmail"];
        if (string.IsNullOrWhiteSpace(systemEmail))
            systemEmail = "system@nairawallet.ng";

        var systemUser = await userManager.FindByEmailAsync(systemEmail);
        if (systemUser is null)
        {
            // The bank-float account is never used to sign in. If no password is
            // supplied, create it with an unguessable random secret that is discarded.
            var systemPassword = configuration["Seed:SystemPassword"];
            if (string.IsNullOrWhiteSpace(systemPassword))
                systemPassword = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) + "aA1!";

            systemUser = new AppUser
            {
                UserName = systemEmail,
                Email = systemEmail,
                FullName = "NairaWallet System Bank",
                EmailConfirmed = true
            };

            var result = await userManager.CreateAsync(systemUser, systemPassword);
            if (!result.Succeeded)
                throw new InvalidOperationException(
                    $"Failed to create seed system user: {string.Join(", ", result.Errors.Select(e => e.Description))}");
        }

        var bankWalletId = new Guid("00000000-0000-0000-0000-000000000001");
        if (!await context.Wallets.AnyAsync(w => w.Id == bankWalletId))
        {
            var bankWallet = new Wallet(new UserId(systemUser.Id), new WalletTag("Bank Float"));
            typeof(Wallet).GetProperty(nameof(Wallet.Id))!
                .SetValue(bankWallet, bankWalletId);

            context.Wallets.Add(bankWallet);
            await context.SaveChangesAsync();
        }
    }
}
