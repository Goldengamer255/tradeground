using System.Diagnostics;
using Tradeground.Api.Charts;
using Tradeground.Game.History;

namespace Tradeground.Api;

/// <summary>
/// Reads and checks the built-in market data (the Up or Down charts, the ticker highlights and the Trade
/// Through History scenarios) in the background, as soon as the server is up.
/// </summary>
/// <remarks>
/// <para>
/// The data is registered as singletons, so without this it would be read by the first request that
/// needs it: the home page's ticker. Parsing the 2 MB chart file takes about a quarter of a second on
/// Azure's quarter of a CPU, and the first visitor would wait for it. Instead it happens while that
/// visitor's browser is still downloading the app, so the ticker's request finds it ready.
/// </para>
/// <para>
/// It waits for "application started" so it never slows the server's own startup (or its health check).
/// Bad data still stops the app: the checks in ChartLibrary and HistoryLibrary throw, and an exception
/// here stops the host, a second or so after starting instead of at the first request. The unit tests
/// load the same files, so bad data fails the build long before that.
/// </para>
/// </remarks>
public sealed partial class MarketDataWarmup(
    IServiceProvider services,
    IHostApplicationLifetime lifetime,
    ILogger<MarketDataWarmup> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using (lifetime.ApplicationStarted.Register(() => started.TrySetResult()))
        {
            await started.Task.WaitAsync(stoppingToken);
        }

        var timer = Stopwatch.StartNew();
        try
        {
            // The container builds each singleton once and makes any request that asks at the same moment
            // wait for this one, so nothing is ever read twice.
            services.GetRequiredService<ChartHighlights>(); // also reads the ChartLibrary it is built from
            services.GetRequiredService<HistoryLibrary>();
        }
        catch (Exception e)
        {
            LogBadData(logger, e);
            Environment.ExitCode = 1; // so the container platform sees a failure and restarts it
            throw;
        }

        LogReady(logger, timer.ElapsedMilliseconds);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Market data loaded and checked in {Milliseconds} ms.")]
    private static partial void LogReady(ILogger logger, long milliseconds);

    [LoggerMessage(Level = LogLevel.Critical, Message = "The built-in market data failed its checks; stopping.")]
    private static partial void LogBadData(ILogger logger, Exception exception);
}
