using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace HisabPro.Infrastructure.Persistence;

public sealed class HisabProDesignTimeDbContextFactory : IDesignTimeDbContextFactory<HisabProDbContext>
{
    public HisabProDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<HisabProDbContext>()
            .UseSqlite("Data Source=:memory:")
            .Options;

        return new HisabProDbContext(options);
    }
}
