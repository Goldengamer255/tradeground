// Builds the chart data Tradeground plays on. Output files are committed, so the game never calls
// an outside service while people play.
//
//   crypto <download cache folder> <output json>
//       Up or Down's chart moments: BTC, ETH, BNB and XRP at fixed "now" times, each seen at
//       1m, 15m, 30m, 1h and 4h. From Binance public data (data.binance.vision), CC BY-NC-SA 4.0.
//       Downloads what it needs into the cache folder.
//
//   fx <folder of FRED CSVs> <output json>
//       Weekly forex candles from Federal Reserve H.10 daily rates (public domain), kept for Trade
//       Through History. Download each series first, e.g.
//       https://fred.stlouisfed.org/graph/fredgraph.csv?id=DEXUSEU&cosd=2000-01-01 saved as <folder>/DEXUSEU.csv.
//
//   history <download cache folder> <data/fx-weekly.json> <output json>
//       Trade Through History's scenarios: real crashes, rallies and quiet stretches. Daily crypto
//       candles from Binance public data (CC BY-NC-SA 4.0) plus weekly forex from the fx file above
//       (public domain). Writes src/Tradeground.Game/History/history-scenarios.json. Keep the cache
//       outside the repo, e.g. in the system temp folder.

using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using Tradeground.Game.Charts;
using Tradeground.Game.History;

var usage = args switch
{
    ["crypto" or "fx", _, _] => null,
    ["history", _, _, _] => null,
    _ => "Usage: crypto <download cache folder> <output json>\n" +
         "       fx <folder of FRED CSVs> <output json>\n" +
         "       history <download cache folder> <fx-weekly.json> <output json>",
};

if (usage is not null)
{
    Console.Error.WriteLine(usage);
    return 1;
}

object dataset = args[0] switch
{
    "crypto" => await BuildMoments(args[1]),
    "fx" => BuildForex(args[1]),
    _ => await BuildHistory(args[1], args[2]),
};

var outputPath = args[^1];
await using (var output = File.Create(outputPath))
{
    await JsonSerializer.SerializeAsync(output, dataset, dataset.GetType(), ChartLibrary.JsonOptions);
}

Console.WriteLine($"Wrote {outputPath} ({new FileInfo(outputPath).Length / 1024} KB)");
return 0;

// ---------- Crypto moments: Binance public data ----------

static async Task<MomentDataset> BuildMoments(string cache)
{
    (string Pair, string Symbol, string Name, int Decimals)[] markets =
    [
        ("BTCUSDT", "BTC/USDT", "Bitcoin / Tether", 2),
        ("ETHUSDT", "ETH/USDT", "Ether / Tether", 2),
        ("BNBUSDT", "BNB/USDT", "BNB / Tether", 4),
        ("XRPUSDT", "XRP/USDT", "XRP / Tether", 5),
    ];

    // Ten months spread over calm and wild markets. Every "now" is on the 12th, so the 4h chart's
    // 10 days of history and 3 days of future both stay inside the month's file.
    string[] months = ["2019-06", "2020-03", "2021-01", "2021-05", "2022-06", "2022-11", "2023-10", "2024-03", "2025-04", "2026-02"];

    // On a 4-hour boundary, so "now" is the start of a candle on every timeframe.
    int[] hours = [4, 12, 20];

    Directory.CreateDirectory(cache);
    using var http = new HttpClient();
    http.DefaultRequestHeaders.UserAgent.ParseAdd("Tradeground-ChartData/1.0");

    var moments = new List<ChartMoment>();
    foreach (var (pair, symbol, name, decimals) in markets)
    {
        foreach (var month in months)
        {
            var frames = new Dictionary<string, List<Candle>>();
            foreach (var timeframe in Timeframe.Intraday)
            {
                var file = timeframe == Timeframe.M1
                    ? $"daily/klines/{pair}/1m/{pair}-1m-{month}-12.zip"
                    : $"monthly/klines/{pair}/{timeframe.Id}/{pair}-{timeframe.Id}-{month}.zip";
                frames[timeframe.Id] = await ReadBinanceKlines(http, cache, file, decimals);
            }

            foreach (var hour in hours)
            {
                var now = DateTimeOffset.ParseExact($"{month}-12 {hour:00}:00", "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
                if (Cut(frames, now) is not { } cut)
                {
                    Console.WriteLine($"  skipped {symbol} {now:u}: not enough candles around it");
                    continue;
                }

                var moment = new ChartMoment(symbol, name, decimals, now, cut);
                try
                {
                    ChartLibrary.Validate(moment);
                    moments.Add(moment);
                }
                catch (InvalidOperationException ex)
                {
                    // Exchanges occasionally pause, leaving a gap; such moments are left out.
                    Console.WriteLine($"  skipped: {ex.Message}");
                }
            }
        }

        Console.WriteLine($"{symbol}: {moments.Count(m => m.Symbol == symbol)} moments");
    }

    return new MomentDataset(
        "Binance public market data (data.binance.vision), licensed CC BY-NC-SA 4.0. This file is a derived work, shared under the same license.",
        moments);
}

/// <summary>For every timeframe: the 60 candles before "now" and the 20 from "now" on.</summary>
static Dictionary<string, IReadOnlyList<Candle>>? Cut(Dictionary<string, List<Candle>> frames, DateTimeOffset now)
{
    var cut = new Dictionary<string, IReadOnlyList<Candle>>();
    foreach (var (id, candles) in frames)
    {
        var at = candles.FindIndex(c => c.OpenTime == now);
        if (at < ChartMoment.HistoryCandles || at + ChartMoment.FutureCandles > candles.Count)
        {
            return null;
        }

        cut[id] = candles.GetRange(at - ChartMoment.HistoryCandles, ChartMoment.CandlesPerFrame);
    }

    return cut;
}

static async Task<List<Candle>> ReadBinanceKlines(HttpClient http, string cache, string file, int decimals)
{
    var local = Path.Combine(cache, file.Replace('/', '_'));
    if (!File.Exists(local))
    {
        var bytes = await http.GetByteArrayAsync(new Uri($"https://data.binance.vision/data/spot/{file}"));
        await File.WriteAllBytesAsync(local, bytes);
    }

    using var zip = ZipFile.OpenRead(local);
    using var reader = new StreamReader(zip.Entries.Single().Open());
    var candles = new List<Candle>();
    while (await reader.ReadLineAsync() is { } line)
    {
        // Columns: open time, open, high, low, close, volume, ... Some files start with a header row.
        var parts = line.Split(',');
        if (!long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var openTime))
        {
            continue;
        }

        // Binance switched spot files from milliseconds to microseconds in 2025.
        var seconds = openTime >= 100_000_000_000_000 ? openTime / 1_000_000 : openTime / 1_000;
        var where = $"{file} {openTime}";
        candles.Add(new Candle(
            DateTimeOffset.FromUnixTimeSeconds(seconds),
            ToTicks(parts[1], decimals, where),
            ToTicks(parts[2], decimals, where),
            ToTicks(parts[3], decimals, where),
            ToTicks(parts[4], decimals, where)));
    }

    return candles;
}

// ---------- Trade Through History: crypto crashes and rallies, forex episodes ----------

static async Task<HistoryDataset> BuildHistory(string cache, string fxPath)
{
    const string binance = "Binance public market data (data.binance.vision), licensed CC BY-NC-SA 4.0. Derived data, shared under the same license.";
    const string fed = "Board of Governors of the Federal Reserve System (US), H.10 Foreign Exchange Rates, retrieved from FRED, Federal Reserve Bank of St. Louis. Public domain.";

    // Thirty candles of warm-up give players a feel for the market before they trade.
    const int warmup = 30;

    // Each episode: where trading starts and how many candles are played. The stories are short and
    // stick to widely reported facts; players only see them after the game.
    var crypto = new (string Id, string Title, string Story, string Pair, string Symbol, string Name, int Decimals, string Start, int Play)[]
    {
        ("covid-crash-2020", "The COVID crash",
            "In March 2020, as COVID-19 spread and countries went into lockdown, markets crashed worldwide. Bitcoin lost about half its value in two days, then won it back within weeks.",
            "BTCUSDT", "BTC/USDT", "Bitcoin / Tether", 2, "2020-02-15", 90),
        ("bitcoin-rally-2020", "Bitcoin's 2020 rally",
            "In late 2020 Bitcoin climbed past its 2017 record of about 20,000 dollars, as large companies and investment funds started buying it.",
            "BTCUSDT", "BTC/USDT", "Bitcoin / Tether", 2, "2020-10-01", 100),
        ("crypto-crash-may-2021", "The May 2021 crypto crash",
            "Ether hit a record in early May 2021. Then Tesla stopped accepting Bitcoin and China warned against crypto, and prices tumbled, with 19 May the worst day.",
            "ETHUSDT", "ETH/USDT", "Ether / Tether", 2, "2021-04-15", 90),
        ("crypto-collapse-2022", "The 2022 crypto collapse",
            "In May 2022 the TerraUSD stablecoin collapsed, and in June the crypto lender Celsius froze withdrawals. Bitcoin fell below 20,000 dollars for the first time since 2020.",
            "BTCUSDT", "BTC/USDT", "Bitcoin / Tether", 2, "2022-05-01", 92),
        ("ftx-collapse-2022", "The FTX collapse",
            "In November 2022 FTX, one of the biggest crypto exchanges, ran out of money within days and filed for bankruptcy, dragging the whole crypto market down.",
            "BNBUSDT", "BNB/USDT", "BNB / Tether", 4, "2022-10-01", 92),
        ("quiet-summer-2023", "A quiet summer",
            "For much of mid-2023 crypto had no big story: Ether drifted sideways for months with no lasting trend either way.",
            "ETHUSDT", "ETH/USDT", "Ether / Tether", 2, "2023-06-15", 100),
        ("xrp-rally-2024", "XRP's late-2024 rally",
            "After the US election in November 2024, XRP took off: its price multiplied several times over in a few weeks, reaching levels last seen in 2018.",
            "XRPUSDT", "XRP/USDT", "XRP / Tether", 5, "2024-10-15", 100),
    };

    // Forex episodes on weekly candles: slower, calmer moves driven by economies and central banks.
    var forex = new (string Id, string Title, string Story, string Symbol, string Start, int Play)[]
    {
        ("euro-2008", "The euro and the 2008 crisis",
            "The euro reached a record of about 1.60 dollars in mid-2008. When the global financial crisis struck that autumn, investors rushed into the dollar and the euro fell fast.",
            "EUR/USD", "2008-01-07", 75),
        ("pound-brexit-2016", "The Brexit vote",
            "On 23 June 2016 the UK voted to leave the European Union. Overnight the pound fell to its lowest level against the dollar in more than 30 years.",
            "GBP/USD", "2016-01-04", 70),
        ("yen-2022", "The yen slide of 2022",
            "In 2022 the US raised interest rates fast while Japan kept its near zero. The dollar rose to around 150 yen, a level last seen in 1990, and Japan stepped in to support its currency.",
            "USD/JPY", "2022-01-03", 65),
    };

    Directory.CreateDirectory(cache);
    using var http = new HttpClient();
    http.DefaultRequestHeaders.UserAgent.ParseAdd("Tradeground-ChartData/1.0");

    var scenarios = new List<HistoryScenario>();

    foreach (var c in crypto)
    {
        var start = DateTimeOffset.ParseExact(c.Start, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
        var first = start.AddDays(-warmup);
        var last = start.AddDays(c.Play - 1);

        // One monthly file per month the episode touches.
        var candles = new List<Candle>();
        for (var month = new DateTime(first.Year, first.Month, 1); month <= last.UtcDateTime; month = month.AddMonths(1))
        {
            var file = $"monthly/klines/{c.Pair}/1d/{c.Pair}-1d-{month:yyyy-MM}.zip";
            candles.AddRange(await ReadBinanceKlines(http, cache, file, c.Decimals));
        }

        var window = candles.Where(k => k.OpenTime >= first && k.OpenTime <= last).OrderBy(k => k.OpenTime).ToList();
        AddIfValid(scenarios, new HistoryScenario(c.Id, c.Title, c.Story, c.Symbol, c.Name, Timeframe.D1.Id, c.Decimals, warmup, window, binance));
    }

    var fx = JsonSerializer.Deserialize<ForexDataset>(await File.ReadAllTextAsync(fxPath), ChartLibrary.JsonOptions)
        ?? throw new InvalidDataException($"{fxPath} is empty.");

    foreach (var f in forex)
    {
        var series = fx.Series.Single(s => s.Symbol == f.Symbol);
        var start = DateTimeOffset.ParseExact(f.Start, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
        var at = series.Candles.ToList().FindIndex(k => k.OpenTime == start);
        if (at < warmup || at + f.Play > series.Candles.Count)
        {
            Console.WriteLine($"  skipped {f.Id}: not enough weekly candles around {f.Start}");
            continue;
        }

        var window = series.Candles.Skip(at - warmup).Take(warmup + f.Play).ToList();
        AddIfValid(scenarios, new HistoryScenario(f.Id, f.Title, f.Story, series.Symbol, series.Name, Timeframe.W1.Id, series.Decimals, warmup, window, fed));
    }

    return new HistoryDataset(scenarios);
}

/// <summary>A scenario with a gap or an impossible candle is left out, with a note, never patched up.</summary>
static void AddIfValid(List<HistoryScenario> scenarios, HistoryScenario scenario)
{
    try
    {
        HistoryLibrary.Validate(scenario);
        scenarios.Add(scenario);
        var start = scenario.StartPrice;
        var end = scenario.Candles[^1].Close;
        var low = scenario.Candles.Skip(scenario.WarmupCandles).Min(k => k.Low);
        var high = scenario.Candles.Skip(scenario.WarmupCandles).Max(k => k.High);
        Console.WriteLine(
            $"{scenario.Id}: {scenario.Symbol} {scenario.PlayFrom:yyyy-MM-dd} to {scenario.PlayTo:yyyy-MM-dd}, " +
            $"{scenario.PlayCandles} candles, start {start} end {end} ({(end - start) * 100m / start:0.0}%), low {low} high {high}");
    }
    catch (InvalidOperationException ex)
    {
        Console.WriteLine($"  skipped: {ex.Message}");
    }
}

// ---------- Forex: Federal Reserve H.10 ----------

static ForexDataset BuildForex(string folder)
{
    // FRED id, symbol, name, decimals. Each pair is quoted the way traders quote it.
    (string FredId, string Symbol, string Name, int Decimals)[] pairs =
    [
        ("DEXUSEU", "EUR/USD", "Euro / US dollar", 4),
        ("DEXUSUK", "GBP/USD", "British pound / US dollar", 4),
        ("DEXJPUS", "USD/JPY", "US dollar / Japanese yen", 2),
        ("DEXUSAL", "AUD/USD", "Australian dollar / US dollar", 4),
        ("DEXCAUS", "USD/CAD", "US dollar / Canadian dollar", 4),
        ("DEXSZUS", "USD/CHF", "US dollar / Swiss franc", 4),
    ];

    var series = pairs.Select(p =>
    {
        var daily = ReadFredDaily(Path.Combine(folder, $"{p.FredId}.csv"), p.Decimals);
        var candles = WeeklyCandles.FromDaily(daily);
        if (candles.Any(c => !c.IsValid))
        {
            throw new InvalidDataException($"{p.Symbol}: a weekly candle has impossible prices.");
        }

        Console.WriteLine($"{p.Symbol}: {daily.Count} days -> {candles.Count} weekly candles");
        return new ForexSeries(p.Symbol, p.Name, Timeframe.W1.Id, p.Decimals, candles);
    }).ToList();

    return new ForexDataset(
        "Board of Governors of the Federal Reserve System (US), H.10 Foreign Exchange Rates, retrieved from FRED, Federal Reserve Bank of St. Louis. Public domain.",
        series);
}

static List<(DateOnly Date, long Price)> ReadFredDaily(string path, int decimals)
{
    var rows = new List<(DateOnly, long)>();
    foreach (var line in File.ReadLines(path).Skip(1))
    {
        var parts = line.Split(',');

        // Holidays have no rate: FRED leaves the value empty (older files use ".").
        if (parts.Length != 2 || parts[1] is "" or ".")
        {
            continue;
        }

        var date = DateOnly.ParseExact(parts[0], "yyyy-MM-dd", CultureInfo.InvariantCulture);
        rows.Add((date, ToTicks(parts[1], decimals, $"{path} {date}")));
    }

    return rows;
}

// ---------- Shared ----------

/// <summary>"1.0850" with 4 decimals -> 10850. Refuses to round: a price that doesn't fit is a bug.</summary>
static long ToTicks(string text, int decimals, string where)
{
    var quote = decimal.Parse(text, NumberStyles.Number, CultureInfo.InvariantCulture);
    var ticks = quote * (decimal)Math.Pow(10, decimals);
    if (ticks != decimal.Truncate(ticks))
    {
        throw new InvalidDataException($"{where}: {text} has more than {decimals} decimals.");
    }

    return (long)ticks;
}

internal sealed record ForexSeries(string Symbol, string Name, string Timeframe, int Decimals, IReadOnlyList<Candle> Candles);

internal sealed record ForexDataset(string Source, IReadOnlyList<ForexSeries> Series);
