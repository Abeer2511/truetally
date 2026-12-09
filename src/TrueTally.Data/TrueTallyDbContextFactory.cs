using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace TrueTally.Data;

internal sealed class TrueTallyDbContextFactory : IDesignTimeDbContextFactory<TrueTallyDbContext>
{
    public TrueTallyDbContext CreateDbContext(string[] args)
    {
        var connectionString = LocalDbGuard.BuildLocalDbConnectionString("TrueTally_Dev");
        LocalDbGuard.EnsureLocalDb(connectionString);

        var optionsBuilder = new DbContextOptionsBuilder<TrueTallyDbContext>();
        optionsBuilder.UseSqlServer(connectionString);
        return new TrueTallyDbContext(optionsBuilder.Options);
    }
}
