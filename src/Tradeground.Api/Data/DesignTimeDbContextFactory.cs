using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Tradeground.Api.Accounts;

namespace Tradeground.Api.Data;

/// <summary>
/// Used only by the "dotnet ef" tool when it creates a migration. Without it the tool would start the
/// whole app to find the DbContext, which needs a real database. Creating a migration only compares
/// the C# model with the last snapshot, so a placeholder connection string is enough: nothing connects.
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args) =>
        new(AccountSetup.Configure(new DbContextOptionsBuilder<AppDbContext>(), "Host=localhost;Database=tradeground").Options);
}
