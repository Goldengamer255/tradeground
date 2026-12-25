using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Tradeground.Api.Data;
using Tradeground.Contracts;

namespace Tradeground.Api.Accounts;

/// <summary>
/// Brings the database schema up to date in the background while the server already serves the web page,
/// and holds back only the requests that can use the database until it has finished.
/// </summary>
/// <remarks>
/// <para>
/// Why not simply migrate before starting, as before? On Azure's quarter of a CPU, getting Entity
/// Framework ready (building its model of the tables, opening the first connection, checking which
/// migrations ran) took about 2.7 seconds, and the server answered nothing at all until it was done: not
/// the health check, not the page. Every visitor after the app had scaled to zero waited for it.
/// </para>
/// <para>
/// Now the page and its files go out at once, and only requests under /api and the live-updates hub (the
/// only ones that can read or write the database) wait for the migration. By the time the browser has
/// downloaded and started the app and makes its first API call, the migration is usually done.
/// </para>
/// <para>
/// A failed migration still stops the app, as it did when it ran before startup, so a broken database
/// is never hidden: the platform sees the exit and restarts the container.
/// </para>
/// <para>
/// Still safe because at most one copy of the app runs (maxReplicas: 1 in infra/main.bicep). With
/// several copies starting at once they could race to change the schema; then migrations would become a
/// separate deploy step (dotnet ef migrations bundle) that runs once before the new version starts.
/// </para>
/// </remarks>
public sealed partial class DatabaseMigration(
    IServiceScopeFactory scopes,
    IHostApplicationLifetime lifetime,
    ILogger<DatabaseMigration> logger)
{
    private Task? _completed;

    /// <summary>Finishes when the schema is up to date; faults if the migration failed.</summary>
    public Task Completed => _completed ?? throw new InvalidOperationException("The migration hasn't been started.");

    /// <summary>
    /// True for the requests that can touch the database: the API and the live-updates hub. The web page,
    /// its files and /health never do, so they are answered straight away.
    /// </summary>
    public static bool NeedsDatabase(PathString path) =>
        path.StartsWithSegments("/api") || path.StartsWithSegments(MarketEvents.HubPath);

    /// <summary>Starts the migration on a background thread and returns at once.</summary>
    public void Start() => _completed ??= Task.Run(MigrateAsync);

    private async Task MigrateAsync()
    {
        var timer = Stopwatch.StartNew();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.MigrateAsync(lifetime.ApplicationStopping);
        }
        catch (Exception e)
        {
            LogFailed(logger, e);
            Environment.ExitCode = 1; // so the container platform sees a failure and restarts it
            lifetime.StopApplication();
            throw;
        }

        LogReady(logger, timer.ElapsedMilliseconds);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Database schema is up to date ({Milliseconds} ms).")]
    private static partial void LogReady(ILogger logger, long milliseconds);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Updating the database schema failed; stopping.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
