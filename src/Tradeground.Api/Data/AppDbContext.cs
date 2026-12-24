using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Tradeground.Api.Data;

/// <summary>
/// The database, as EF Core sees it. IdentityDbContext brings the account tables (users, logins,
/// claims ...); this adds the saved games, and the keys that encrypt sign-in cookies.
/// </summary>
/// <remarks>
/// The schema is changed only through migrations (the Migrations folder, created with
/// "dotnet ef migrations add Name --project src/Tradeground.Api"), so every change is a reviewed file
/// in git and the live database can be brought up to date step by step.
/// </remarks>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityDbContext<AppUser>(options), IDataProtectionKeyContext
{
    public DbSet<ChartCallEntity> ChartCalls => Set<ChartCallEntity>();

    public DbSet<HistoryResultEntity> HistoryResults => Set<HistoryResultEntity>();

    /// <summary>
    /// The sign-in cookie is encrypted with keys ASP.NET Core creates itself. By default they are kept
    /// in the container's own files, which vanish whenever the app scales to zero, and every player
    /// would be signed out. Kept here instead, they survive restarts and new deploys.
    /// </summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        // Identity first: it sets up its own tables, then we add ours.
        base.OnModelCreating(builder);

        // Identity names its tables "AspNetUsers" and so on, which the snake_case convention leaves alone
        // because they are set by name. Renamed so every table reads the same way.
        builder.Entity<IdentityRole>().ToTable("roles");
        builder.Entity<IdentityRoleClaim<string>>().ToTable("role_claims");
        builder.Entity<IdentityUserRole<string>>().ToTable("user_roles");
        builder.Entity<IdentityUserClaim<string>>().ToTable("user_claims");
        builder.Entity<IdentityUserLogin<string>>().ToTable("user_logins");
        builder.Entity<IdentityUserToken<string>>().ToTable("user_tokens");

        builder.Entity<AppUser>(user =>
        {
            user.ToTable("users");
            user.Property(u => u.DisplayName).HasMaxLength(AppUser.DisplayNameMaxLength).IsRequired();
            user.Property(u => u.NormalizedDisplayName).HasMaxLength(AppUser.DisplayNameMaxLength).IsRequired();

            // The database itself refuses a second "ANA", even if two sign-ups arrive at the same instant
            // and both pass the check in DisplayNameValidator.
            user.HasIndex(u => u.NormalizedDisplayName).IsUnique();
        });

        builder.Entity<ChartCallEntity>(call =>
        {
            call.ToTable("chart_calls");
            call.Property(c => c.Symbol).HasMaxLength(20);
            call.Property(c => c.Timeframe).HasMaxLength(8);
            call.Property(c => c.Call).HasMaxLength(8);

            // Deleting a user deletes their calls in the database itself (ON DELETE CASCADE), so no
            // saved game can outlive its account.
            call.HasOne<AppUser>().WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);

            // Stats read one player's calls in time order: this index serves that without a sort.
            call.HasIndex(c => new { c.UserId, c.At });
        });

        builder.Entity<HistoryResultEntity>(result =>
        {
            result.ToTable("history_results");
            result.Property(r => r.ScenarioId).HasMaxLength(64);
            result.Property(r => r.ScenarioTitle).HasMaxLength(200);
            result.Property(r => r.Mode).HasMaxLength(32);

            result.HasOne<AppUser>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);

            // One player's games, newest first (profile page).
            result.HasIndex(r => new { r.UserId, r.FinishedAt });

            // The leaderboard filtered to one scenario.
            result.HasIndex(r => new { r.ScenarioId, r.UserId });
        });
    }
}
