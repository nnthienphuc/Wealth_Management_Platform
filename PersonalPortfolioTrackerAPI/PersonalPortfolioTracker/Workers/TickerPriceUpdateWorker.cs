using Microsoft.EntityFrameworkCore;
using PersonalPortfolioTracker.Common.Enum;
using PersonalPortfolioTracker.Common.Helper;
using PersonalPortfolioTracker.Data.Entities;
using PersonalPortfolioTracker.Data.Repositories;
using System;
using System.Globalization;
using System.Text.Json.Serialization;

public class TickerPriceUpdateWorker : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<TickerPriceUpdateWorker> _logger;
    private readonly HttpClient _httpClient;

    public TickerPriceUpdateWorker(IServiceProvider serviceProvider, ILogger<TickerPriceUpdateWorker> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
        _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _httpClient.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await UpdatePricesAsync(); }
            catch (Exception ex) { _logger.LogError(ex, "Worker loop error"); }
            await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);
        }
    }

    private async Task UpdatePricesAsync()
    {
        using var scope = _serviceProvider.CreateScope();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var activeTickers = uow.Repository<Tickers>().FindByCondition(t => t.IsDeleted == false, true).Include(t => t.TickerType).ToList();

        await UpdateStocksAsync(activeTickers);

        await UpdateCryptosAsync(activeTickers);

        await uow.SaveAsync();
    }

    private async Task UpdateStocksAsync(List<Tickers> activeTickers)
    {
        var stocks = activeTickers
            .Where(t =>
                t.TickerType?.Code.ToUpperInvariant() ==
                TickerTypeConstants.STOCK)
            .ToList();

        if (!stocks.Any())
            return;

        var symbols = string.Join(
            ",",
            stocks.Select(t => t.Symbol)
        );

        using var cts =
            new CancellationTokenSource(TimeSpan.FromSeconds(30));

        try
        {
            var url =
                $"https://bgapidatafeed.vps.com.vn/getliststockdata/{symbols}";

            var quotes =
                await _httpClient.GetFromJsonAsync<List<VpsStockData>>(
                    url,
                    cts.Token
                );

            if (quotes == null || quotes.Count == 0)
            {
                _logger.LogWarning(
                    "[VPS] Empty stock-price response."
                );

                return;
            }

            var updatedCount = 0;

            foreach (var ticker in stocks)
            {
                var quote = quotes.FirstOrDefault(q =>
                    string.Equals(
                        q.Symbol,
                        ticker.Symbol,
                        StringComparison.OrdinalIgnoreCase
                    )
                );

                if (quote?.LastPrice > 0)
                {
                    ticker.MarketPrice =
                        quote.LastPrice * 1000;

                    ticker.UpdatedAt =
                        VietnamTime.Now();

                    ++updatedCount;
                }
            }

            _logger.LogInformation(
                "[VPS] Loaded market prices successfully. Updated {UpdatedCount}/{TotalCount} tickers.",
                updatedCount,
                stocks.Count
            );
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "[FAIL] VPS market-data API error."
            );
        }
    }

    private async Task UpdateCryptosAsync(List<Tickers> activeTickers)
    {
        var cryptos = activeTickers
            .Where(t =>
                t.TickerType != null &&
                t.TickerType.Code.ToUpperInvariant() == TickerTypeConstants.CRYPTO)
            .ToList();

        if (!cryptos.Any())
            return;

        const string url = "https://data-api.binance.vision/api/v3/ticker/price";

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        try
        {
            var quotes =
                await _httpClient.GetFromJsonAsync<List<BinanceQuote>>(
                    url,
                    cts.Token
                );

            if (quotes == null || quotes.Count == 0)
            {
                _logger.LogWarning(
                    "[BINANCE] Empty ticker-price response."
                );
                return;
            }

            var quoteDictionary = quotes
                .Where(q => !string.IsNullOrWhiteSpace(q.Symbol))
                .ToDictionary(
                    q => q.Symbol.ToUpperInvariant(),
                    q => q.Price,
                    StringComparer.OrdinalIgnoreCase
                );

            var updatedCount = 0;

            foreach (var ticker in cryptos)
            {
                var symbol = ticker.Symbol
                    .ToUpperInvariant()
                    .Replace("/", "")
                    .Replace("-", "");

                if (!quoteDictionary.TryGetValue(symbol, out var rawPrice))
                {
                    _logger.LogWarning(
                        "[BINANCE] Symbol not found: {Symbol}",
                        symbol
                    );
                    continue;
                }

                if (!decimal.TryParse(
                        rawPrice,
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out var price) ||
                    price <= 0)
                {
                    _logger.LogWarning(
                        "[BINANCE] Invalid price for {Symbol}: {Price}",
                        symbol,
                        rawPrice
                    );
                    continue;
                }

                ticker.MarketPrice = price;
                ticker.UpdatedAt = VietnamTime.Now();

                ++updatedCount;
            }

            _logger.LogInformation(
                "[BINANCE] Loaded market prices successfully. Updated {UpdatedCount}/{TotalCount} tickers.",
                updatedCount,
                cryptos.Count
            );
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "[FAIL] Binance market-data API error."
            );
        }
    }

    //private async Task UpdateCryptosAsync(List<Tickers> activeTickers)
    //{
    //    var cryptos = activeTickers.Where(t => t.TickerType != null && t.TickerType.Code.ToUpper() == TickerTypeConstants.CRYPTO).ToList();
    //    if (!cryptos.Any()) return;

    //    foreach (var ticker in cryptos)
    //    {
    //        string symbol = ticker.Symbol.ToUpper();
    //        var url = $"https://api.mexc.com/api/v3/ticker/price?symbol={symbol}";

    //        try
    //        {
    //            var response = await _httpClient.GetFromJsonAsync<MexcQuote>(url);
    //            if (response != null && decimal.TryParse(response.Price, out decimal price) && price > 0)
    //            {
    //                ticker.MarketPrice = price;
    //                ticker.UpdatedAt = VietnamTime.Now();
    //                _logger.LogInformation($"[MEXC] Updated {ticker.Symbol} to {price}");
    //            }
    //        }
    //        catch (Exception e)
    //        {
    //            _logger.LogWarning($"[FAIL] MEXC API error for {symbol}: {url}\n{e.Message}");
    //        }
    //        await Task.Delay(120);
    //    }
    //}
}

public class VpsStockData
{
    [JsonPropertyName("sym")]
    public string Symbol { get; set; }
    [JsonPropertyName("lastPrice")]
    public decimal LastPrice { get; set; }
}

public class BinanceQuote
{
    [JsonPropertyName("symbol")]
    public string Symbol { get; set; }
    [JsonPropertyName("price")]
    public string Price { get; set; }
}

public class MexcQuote
{
    [JsonPropertyName("symbol")] public string Symbol { get; set; }
    [JsonPropertyName("price")] public string Price { get; set; }
}