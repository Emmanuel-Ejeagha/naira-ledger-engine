using Microsoft.EntityFrameworkCore.Design;

namespace NairaLedger.Infrastructure.Persistence;

public class NairaLedgerDbContextFactory : IDesignTimeDbContextFactory<NairaLedgerDbContext>
{
    public NairaLedgerDbContext CreateDbContext(string[] args)
    {
        // Design-time tooling must never embed credentials. Supply the connection
        // string through configuration, for example:
        //   set ConnectionStrings__DefaultConnection=Host=localhost;...
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
            ?? Environment.GetEnvironmentVariable("DefaultConnection");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "A design-time connection string is required. Set the " +
                "ConnectionStrings__DefaultConnection environment variable before running EF commands.");
        }

        var optionsBuilder = new DbContextOptionsBuilder<NairaLedgerDbContext>();
        optionsBuilder.UseNpgsql(connectionString);

        return new NairaLedgerDbContext(optionsBuilder.Options);
    }
}
