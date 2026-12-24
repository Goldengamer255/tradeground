using System.Text.Json;
using Tradeground.Game.Charts;

namespace Tradeground.Game.History;

/// <summary>
/// One real stretch of market history for Trade Through History: a warm-up shown before trading
/// starts, then the candles that are played one by one. Prices are the real quotes as integers
/// (quote x 10^decimals); a room rebases them before anyone sees them.
/// </summary>
/// <remarks>
/// Everything that identifies the market (symbol, name, dates, title, story) stays on the server
/// until the game is over, so a player can't look up what happened next.
/// </remarks>
public sealed record HistoryScenario(
    string Id,
    string Title,
    string Story,
    string Symbol,
    string Name,
    string Timeframe,
    int Decimals,
    int WarmupCandles,
    IReadOnlyList<Candle> Candles,
    string Source)
{
    public const int MinWarmup = 20;
    public const int MaxWarmup = 40;
    public const int MinPlay = 60;
    public const int MaxPlay = 120;

    public int PlayCandles => Candles.Count - WarmupCandles;

    /// <summary>The real price when trading starts: the close of the last warm-up candle.</summary>
    public long StartPrice => Candles[WarmupCandles - 1].Close;

    /// <summary>When trading starts: the open of the first play candle.</summary>
    public DateTimeOffset PlayFrom => Candles[WarmupCandles].OpenTime;

    /// <summary>When the last play candle closes.</summary>
    public DateTimeOffset PlayTo => Candles[^1].OpenTime + Length;

    public TimeSpan Length => Timeframe switch
    {
        "1d" => Charts.Timeframe.D1.Length,
        "1w" => Charts.Timeframe.W1.Length,
        _ => throw new InvalidOperationException($"{Id}: unknown timeframe {Timeframe}."),
    };
}

public sealed record HistoryDataset(IReadOnlyList<HistoryScenario> Scenarios);

/// <summary>
/// The scenarios shipped inside this assembly (History/history-scenarios.json), checked on load.
/// Regenerate the file with tools/Tradeground.ChartData (the "history" command).
/// </summary>
public sealed class HistoryLibrary
{
    public const string ResourceName = "Tradeground.Game.History.history-scenarios.json";

    public HistoryLibrary(HistoryDataset dataset)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        if (dataset.Scenarios.Count == 0)
        {
            throw new InvalidOperationException("The history library has no scenarios.");
        }

        foreach (var scenario in dataset.Scenarios)
        {
            Validate(scenario);
        }

        var duplicate = dataset.Scenarios.GroupBy(s => s.Id).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw new InvalidOperationException($"Two scenarios share the id {duplicate.Key}.");
        }

        Scenarios = dataset.Scenarios;
    }

    public IReadOnlyList<HistoryScenario> Scenarios { get; }

    public static HistoryLibrary LoadBuiltIn()
    {
        using var stream = typeof(HistoryLibrary).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Missing resource {ResourceName}.");
        var dataset = JsonSerializer.Deserialize<HistoryDataset>(stream, ChartLibrary.JsonOptions)
            ?? throw new InvalidOperationException($"Resource {ResourceName} is empty.");
        return new HistoryLibrary(dataset);
    }

    public HistoryScenario Pick(DeterministicRandom random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return Scenarios[random.Next(0, Scenarios.Count)];
    }

    /// <summary>
    /// Bad data should stop the app at startup, not surprise a player mid-game: the right number of
    /// candles, every candle possible, and every candle exactly one timeframe after the previous one
    /// (a gap would show as a sudden jump that never happened).
    /// </summary>
    public static void Validate(HistoryScenario scenario)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        var where = $"Scenario {scenario.Id}";

        if (string.IsNullOrWhiteSpace(scenario.Id) || string.IsNullOrWhiteSpace(scenario.Title) ||
            string.IsNullOrWhiteSpace(scenario.Story) || string.IsNullOrWhiteSpace(scenario.Symbol) ||
            string.IsNullOrWhiteSpace(scenario.Name) || string.IsNullOrWhiteSpace(scenario.Source))
        {
            throw new InvalidOperationException($"{where}: id, title, story, symbol, name and source are all required.");
        }

        if (scenario.Decimals is < 0 or > 8)
        {
            throw new InvalidOperationException($"{where}: decimals must be between 0 and 8.");
        }

        if (scenario.WarmupCandles is < HistoryScenario.MinWarmup or > HistoryScenario.MaxWarmup)
        {
            throw new InvalidOperationException($"{where}: needs {HistoryScenario.MinWarmup} to {HistoryScenario.MaxWarmup} warm-up candles.");
        }

        if (scenario.PlayCandles is < HistoryScenario.MinPlay or > HistoryScenario.MaxPlay)
        {
            throw new InvalidOperationException($"{where}: needs {HistoryScenario.MinPlay} to {HistoryScenario.MaxPlay} play candles.");
        }

        var length = scenario.Length;
        for (var i = 0; i < scenario.Candles.Count; i++)
        {
            if (!scenario.Candles[i].IsValid)
            {
                throw new InvalidOperationException($"{where}: candle {i} has impossible prices.");
            }

            if (i > 0 && scenario.Candles[i].OpenTime - scenario.Candles[i - 1].OpenTime != length)
            {
                throw new InvalidOperationException($"{where}: candle {i} opens at {scenario.Candles[i].OpenTime:u}, not one {scenario.Timeframe} after the previous one.");
            }
        }
    }
}
