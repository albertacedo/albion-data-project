using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using AlbionMarket.Core.Api;
using AlbionMarket.Core.Data;
using AlbionMarket.Core.Engine;
using AlbionMarket.Core.Models;
using AlbionMarket.Core.Realtime;

namespace AlbionMarket.Core;

/// <summary>
/// Orchestrates the three data sources so the UI only has to talk to one object:
///  1. the public REST API (favourite items snapshots and catalogue explorer),
///  2. the local sniffer (albiondata-client POSTing to our ingest port),
///  3. the public NATS deduped feed (realtime, same data paid tools use).
/// </summary>
public sealed class MarketService : IAsyncDisposable
{
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly SemaphoreSlim _cleanupGate = new(1, 1);
    private readonly SemaphoreSlim _itemRefreshGate = new(1, 1);
    private readonly SemaphoreSlim _explorerWake = new(0, 1);
    private readonly CancellationTokenSource _explorerCts = new();
    private Task? _explorerTask;
    private int _recomputeScheduled;
    private Process? _clientProcess;

    public MarketDatabase Db { get; }
    public AlbionApiClient Api { get; }
    public IngestServer Ingest { get; }
    public NatsClient? Nats { get; private set; }

    public FlipOptions Options { get; } = new();
    public AlbionRegion Region { get; private set; } = AlbionRegion.Europe;
    public List<string> Favorites { get; } = new();
    public string ClientPath { get; set; } = AppPaths.ForkedClientExe;
    public bool AlsoUploadToPublicProject { get; set; }

    /// <summary>
    /// How often old market data is purged: 0 = never, 7 = every 7 days delete
    /// prices/orders older than 7 days. Catalogue items and settings are kept.
    /// </summary>
    public int CleanupDays { get; set; } = 0;

    /// <summary>Start the local client and connect NATS as soon as the app opens.</summary>
    public bool AutoStart { get; set; } = true;

    /// <summary>
    /// Automatic API updates: favourites on app start and the background catalogue
    /// explorer. Manual refreshes remain available when this is off.
    /// </summary>
    public bool ApiAutoRefresh { get; set; } = true;
    public DateTime? LastRefreshUtc { get; private set; }
    public const int CatalogBatchSize = 100;
    public static readonly TimeSpan CatalogInterval = TimeSpan.FromMinutes(11);

    public event Action<List<Flip>>? FlipsChanged;
    public event Action? StateChanged;
    public event Action<string>? Log;
    public event Action<MarketOrder>? OrderReceived;

    public MarketService(string? dbPath = null)
    {
        var path = dbPath ?? AppPaths.DatabaseFile;

        Db = new MarketDatabase(path);
        Api = new AlbionApiClient(Region);
        Ingest = new IngestServer(5099);
        Ingest.Handler = OnIngestAsync;
        Ingest.Log += m => Log?.Invoke(m);
        Api.Log += m => Log?.Invoke(m);

        LoadSettings();
    }

    public int IngestPort => Ingest.Port;

    public async Task StartAsync(CancellationToken ct = default)
    {
        Ingest.Start();

        // Only download the item catalogue once.
        if (await Db.CountItemsAsync(ct).ConfigureAwait(false) == 0)
        {
            try { await ItemCatalog.SyncAsync(Db, m => Log?.Invoke(m), ct).ConfigureAwait(false); }
            catch (Exception ex) { Log?.Invoke($"No s'ha pogut baixar el catàleg: {ex.Message}"); }
        }

        // Existing databases predate item weight/stack metadata: fetch it once.
        if (Db.GetSetting("itemMetaSynced") != "1")
        {
            try { await ItemCatalog.SyncMetadataAsync(Db, m => Log?.Invoke(m), ct).ConfigureAwait(false); }
            catch (Exception ex) { Log?.Invoke($"No s'han pogut baixar els pesos dels items: {ex.Message}"); }
        }

        await CleanupIfDueAsync(ct, recompute: false).ConfigureAwait(false);
        await RecomputeFlipsAsync(ct).ConfigureAwait(false);
        StartCatalogExplorer();
        StateChanged?.Invoke();
    }

    // ------------------------------------------------------------- settings

    private void LoadSettings()
    {
        var region = Db.GetSetting("region");
        if (Enum.TryParse<AlbionRegion>(region, out var r)) Region = r;
        Api.Region = Region;

        Options.TaxRate = GetDouble("tax", Options.TaxRate);
        Options.SetupFee = GetDouble("setup", Options.SetupFee);
        Options.MaxAgeHours = GetDouble("maxAge", Options.MaxAgeHours);
        Options.MaxBuyAgeHours = GetDouble("maxBuyAge", Options.MaxBuyAgeHours);
        Options.MaxSellAgeHours = GetDouble("maxSellAge", Options.MaxSellAgeHours);
        Options.MinRoiPercent = GetDouble("minRoi", Options.MinRoiPercent);
        Options.MaxInvestment = (int)GetDouble("maxInvestment", Options.MaxInvestment);
        Options.IncludeListed = Db.GetSetting("includeListed") != "0";

        ClientPath = AppPaths.ResolveClientExe(Db.GetSetting("clientPath"));
        AlsoUploadToPublicProject = Db.GetSetting("alsoPublic") == "1";
        AutoStart = Db.GetSetting("autoStart") != "0";
        ApiAutoRefresh = Db.GetSetting("apiAutoRefresh") != "0";
        CleanupDays = (int)GetDouble("cleanupDays", CleanupDays);

        var list = Db.GetSetting("favorites");
        if (string.IsNullOrWhiteSpace(list))
        {
            // Migrate the old watchlist setting the first time the new
            // favourites setting is missing.
            list = Db.GetSetting("watchlist");
            if (!string.IsNullOrWhiteSpace(list))
                Db.SetSetting("favorites", list);
        }
        Favorites.Clear();
        if (!string.IsNullOrWhiteSpace(list))
            Favorites.AddRange(list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase));
    }

    public void SaveSettings()
    {
        Db.SetSetting("region", Region.ToString());
        Db.SetSetting("tax", Options.TaxRate.ToString(CultureInfo.InvariantCulture));
        Db.SetSetting("setup", Options.SetupFee.ToString(CultureInfo.InvariantCulture));
        Db.SetSetting("maxAge", Options.MaxAgeHours.ToString(CultureInfo.InvariantCulture));
        Db.SetSetting("maxBuyAge", Options.MaxBuyAgeHours.ToString(CultureInfo.InvariantCulture));
        Db.SetSetting("maxSellAge", Options.MaxSellAgeHours.ToString(CultureInfo.InvariantCulture));
        Db.SetSetting("minRoi", Options.MinRoiPercent.ToString(CultureInfo.InvariantCulture));
        Db.SetSetting("maxInvestment", Options.MaxInvestment.ToString(CultureInfo.InvariantCulture));
        Db.SetSetting("includeListed", Options.IncludeListed ? "1" : "0");
        Db.SetSetting("clientPath", ClientPath);
        Db.SetSetting("alsoPublic", AlsoUploadToPublicProject ? "1" : "0");
        Db.SetSetting("autoStart", AutoStart ? "1" : "0");
        Db.SetSetting("apiAutoRefresh", ApiAutoRefresh ? "1" : "0");
        Db.SetSetting("cleanupDays", CleanupDays.ToString(CultureInfo.InvariantCulture));
        Db.SetSetting("favorites", string.Join(",", Favorites));
        StateChanged?.Invoke();
    }

    /// <summary>
    /// Runs the scheduled cleanup when due. The interval and the retention window
    /// are both <see cref="CleanupDays"/>; 0 disables it completely.
    /// </summary>
    public async Task CleanupIfDueAsync(CancellationToken ct = default, bool recompute = true)
    {
        if (CleanupDays <= 0) return;
        if (!await _cleanupGate.WaitAsync(0, ct).ConfigureAwait(false)) return;

        try
        {
            var lastText = Db.GetSetting("lastCleanupUtc");
            var last = DateTime.TryParse(lastText, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed)
                ? parsed
                : DateTime.MinValue;
            var now = DateTime.UtcNow;
            if (last != DateTime.MinValue && now - last < TimeSpan.FromDays(CleanupDays)) return;

            var (prices, orders) = await Db.PurgeOldMarketDataAsync(CleanupDays, ct).ConfigureAwait(false);
            Db.SetSetting("lastCleanupUtc", now.ToString("o", CultureInfo.InvariantCulture));
            Log?.Invoke($"Neteja de la BD: esborrades {prices:N0} files de preus i {orders:N0} ordres " +
                        $"de més de {CleanupDays} dies.");
            if (recompute && (prices > 0 || orders > 0))
                await RecomputeFlipsAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { Log?.Invoke($"Error netejant la BD: {ex.Message}"); }
        finally { _cleanupGate.Release(); }
    }

    public void SetRegion(AlbionRegion region)
    {
        Region = region;
        Api.Region = region;
        SaveSettings();
    }

    private double GetDouble(string key, double fallback) =>
        double.TryParse(Db.GetSetting(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    // ---------------------------------------------------------------- flips

    public async Task<List<Flip>> RecomputeFlipsAsync(CancellationToken ct = default)
    {
        var prices = await Db.GetPricesAsync(ct: ct).ConfigureAwait(false);
        var flips = FlipAnalyzer.Analyze(prices, Options);
        flips = flips.Where(f => !f.IsStale(Options.MaxAgeHours)).ToList();
        FlipsChanged?.Invoke(flips);
        return flips;
    }

    private async Task ScheduleRecomputeAsync()
    {
        if (Interlocked.Exchange(ref _recomputeScheduled, 1) == 1) return;
        try
        {
            await Task.Delay(750).ConfigureAwait(false);
            await RecomputeFlipsAsync().ConfigureAwait(false);
        }
        catch (Exception ex) { Log?.Invoke($"Error recalculant oportunitats: {ex.Message}"); }
        finally { Interlocked.Exchange(ref _recomputeScheduled, 0); }
    }

    // ------------------------------------------------------------------ api

    /// <summary>
    /// Refreshes the favourite items from the API: all main cities, qualities 1–5
    /// and every enchantment variant that exists in the catalogue.
    /// </summary>
    public async Task RefreshFavoritesAsync(CancellationToken ct = default)
    {
        if (!await _refreshGate.WaitAsync(0, ct).ConfigureAwait(false))
        {
            Log?.Invoke("Ja hi ha una actualització en curs.");
            return;
        }

        try
        {
            if (Favorites.Count == 0)
            {
                Log?.Invoke("Preferits: no n'hi ha cap; no es consulta l'API.");
                return;
            }

            var expanded = await ExpandFavoriteItemsAsync(ct).ConfigureAwait(false);
            Log?.Invoke($"Actualitzant {Favorites.Count} preferits ({expanded.Count} variants amb encanteris) des de {Api.BaseUrl}...");
            var prices = await Api.GetPricesAsync(
                    expanded, Locations.MainCities, new[] { 1, 2, 3, 4, 5 }, ct,
                    failFastOnRateLimit: true)
                .ConfigureAwait(false);

            if (prices.Count == 0 && !string.IsNullOrWhiteSpace(Api.LastError))
            {
                Log?.Invoke($"Preferits no actualitzats: {Api.LastError}");
                return;
            }

            var usable = prices.Where(p => p.City.Length > 0).ToList();
            await Db.MergePricesAsync(usable, "api", ct).ConfigureAwait(false);

            LastRefreshUtc = DateTime.UtcNow;
            Log?.Invoke($"Preferits: rebut {usable.Count} files de preus.");

            await RecomputeFlipsAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            Log?.Invoke($"Error actualitzant preferits: {ex.Message}");
        }
        finally
        {
            _refreshGate.Release();
            StateChanged?.Invoke();
        }
    }

    /// <summary>
    /// On-demand refresh for a single item variant selected in the UI: asks the API
    /// for its current prices in every main city (including the Black Market, which
    /// is sell-only) and stores them in the local database. It does not wait for the
    /// API rate-limit window: if the API throttles, it returns the reset time so the
    /// UI can tell the user instead of staying stuck on "Actualitzant...".
    /// </summary>
    public async Task<(bool Success, int Rows, string Message)> RefreshItemAsync(
        string itemId, int? quality = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(itemId))
            return (false, 0, "No hi ha cap article seleccionat.");

        await _itemRefreshGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var qualities = quality is > 0 ? new[] { quality.Value } : new[] { 1, 2, 3, 4, 5 };
            Log?.Invoke($"Actualitzant {itemId} (Q{string.Join("/Q", qualities)}) des de l'API per a totes les ciutats...");
            var prices = await Api.GetPricesAsync(
                    new[] { itemId.Trim() }, Locations.MainCities, qualities, ct,
                    failFastOnRateLimit: true)
                .ConfigureAwait(false);

            if (prices.Count == 0 && !string.IsNullOrWhiteSpace(Api.LastError))
            {
                Log?.Invoke(Api.LastError);
                return (false, 0, Api.LastError!);
            }

            var usable = prices.Where(p => p.City.Length > 0).ToList();
            await Db.MergePricesAsync(usable, "api", ct).ConfigureAwait(false);

            LastRefreshUtc = DateTime.UtcNow;
            var message = usable.Count == 0
                ? "L'API no ha retornat preus per a aquest article."
                : $"Preus actualitzats: {usable.Count} files de " +
                  $"{usable.Select(p => p.City).Distinct(StringComparer.OrdinalIgnoreCase).Count()} ciutats.";
            Log?.Invoke($"API: {itemId} — {message}");

            await RecomputeFlipsAsync(ct).ConfigureAwait(false);
            return (true, usable.Count, message);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            var message = $"Error actualitzant l'article: {ex.Message}";
            Log?.Invoke(message);
            return (false, 0, message);
        }
        finally
        {
            _itemRefreshGate.Release();
            StateChanged?.Invoke();
        }
    }

    /// <summary>
    /// Expands each favourite base id into every existing enchantment variant
    /// (for example T4_BAG, T4_BAG@1 … T4_BAG@4) using the local catalogue.
    /// </summary>
    private async Task<List<string>> ExpandFavoriteItemsAsync(CancellationToken ct)
    {
        var favorites = Favorites
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Select(f => f.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var catalogue = await Db.GetItemIdsAsync(ct).ConfigureAwait(false);
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var favorite in favorites)
        {
            result.Add(favorite);
            var baseId = BaseItemId(favorite);
            foreach (var id in catalogue)
            {
                if (id.Equals(baseId, StringComparison.OrdinalIgnoreCase) ||
                    id.StartsWith(baseId + "@", StringComparison.OrdinalIgnoreCase))
                    result.Add(id);
            }
        }

        return result.OrderBy(id => id, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string BaseItemId(string itemId)
    {
        var at = itemId.IndexOf('@');
        return at > 0 ? itemId[..at] : itemId;
    }

    /// <summary>
    /// Slowly walks the full item catalogue after the favourite snapshots.
    /// AODP Europe has recently allowed only one request per
    /// ten-minute window, so the deliberate eleven-minute interval is conservative.
    /// The cursor is stored in SQLite and survives restarts.
    /// </summary>
    private void StartCatalogExplorer()
    {
        if (_explorerTask is not null) return;
        _explorerTask = Task.Run(() => CatalogExplorerLoopAsync(_explorerCts.Token));
        Log?.Invoke(ApiAutoRefresh
            ? $"Exploració API automàtica activada: un lot de {CatalogBatchSize} items cada 11 minuts."
            : "Exploració API automàtica en pausa (Configuració → Actualització automàtica de l'API).");
    }

    /// <summary>Wakes the explorer loop after the setting changes, or stops it at the next check.</summary>
    public void ApplyApiAutoRefresh()
    {
        StartCatalogExplorer();
        if (_explorerWake.CurrentCount == 0) _explorerWake.Release();
        Log?.Invoke(ApiAutoRefresh
            ? "Actualització automàtica de l'API activada; el pròxim lot es farà ara."
            : "Actualització automàtica de l'API en pausa; les dades locals i les consultes manuals segueixen disponibles.");
    }

    private async Task CatalogExplorerLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(CatalogInterval, ct).ConfigureAwait(false);
                while (_explorerWake.Wait(0)) { /* consume wake-up signal */ }
                if (!ApiAutoRefresh) continue;
                await CleanupIfDueAsync(ct).ConfigureAwait(false);
                if (!ApiAutoRefresh) continue;
                await RefreshCatalogBatchAsync(ct).ConfigureAwait(false);
                while (_explorerWake.Wait(0)) { /* ignore stale wake-up after a batch */ }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) { Log?.Invoke($"Exploració API aturada: {ex.Message}"); }
    }

    private async Task RefreshCatalogBatchAsync(CancellationToken ct)
    {
        if (!ApiAutoRefresh) return;
        if (!await _refreshGate.WaitAsync(0, ct).ConfigureAwait(false))
        {
            Log?.Invoke("Exploració API ajornada: ja hi ha una actualització en curs.");
            return;
        }

        try
        {
            if (!ApiAutoRefresh) return;
            var ids = await Db.GetItemIdsAsync(ct).ConfigureAwait(false);
            if (ids.Count == 0) return;

            var cursor = int.TryParse(Db.GetSetting("catalogCursor"), out var saved) ? saved : 0;
            cursor = ((cursor % ids.Count) + ids.Count) % ids.Count;
            var batch = ids.Skip(cursor).Take(CatalogBatchSize).ToList();
            if (batch.Count == 0) return;

            var prices = await Api.GetPricesAsync(
                    batch, Locations.MainCities, new[] { 1, 2, 3, 4, 5 }, ct,
                    failFastOnRateLimit: true)
                .ConfigureAwait(false);
            if (!ApiAutoRefresh)
            {
                Log?.Invoke("Exploració API aturada: actualització automàtica en pausa.");
                return;
            }
            if (prices.Count == 0 && !string.IsNullOrWhiteSpace(Api.LastError))
            {
                Log?.Invoke($"Exploració API ajornada: {Api.LastError}");
                return;
            }

            var usable = prices.Where(p => p.City.Length > 0).ToList();
            await Db.MergePricesAsync(usable, "api", ct).ConfigureAwait(false);

            var next = (cursor + batch.Count) % ids.Count;
            Db.SetSetting("catalogCursor", next.ToString(CultureInfo.InvariantCulture));
            LastRefreshUtc = DateTime.UtcNow;
            Log?.Invoke($"Exploració API: {cursor + 1}-{cursor + batch.Count} de {ids.Count} items; " +
                        $"rebudes {usable.Count} files. Proper lot en 11 minuts.");
            await RecomputeFlipsAsync(ct).ConfigureAwait(false);
            StateChanged?.Invoke();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { Log?.Invoke($"Error en l'exploració API: {ex.Message}"); }
        finally { _refreshGate.Release(); }
    }

    // -------------------------------------------------------------- sniffer

    private async Task OnIngestAsync(string topic, string body)
    {
        if (!topic.StartsWith("marketorders", StringComparison.OrdinalIgnoreCase))
            return;

        MarketUpload? upload;
        try { upload = JsonSerializer.Deserialize<MarketUpload>(body); }
        catch (Exception ex) { Log?.Invoke($"JSON d'ordres no vàlid: {ex.Message}"); return; }
        if (upload?.Orders is null || upload.Orders.Count == 0) return;

        // The game sends auction prices in its internal unit, 1/10,000 silver
        // (the client divides by 10000 for mail notifications for the same
        // reason). The public AODP ingest normalises them before publishing;
        // our endpoint gets the raw client JSON, so normalise here. Without
        // this every sniffer price lands 10,000x too high.
        foreach (var order in upload.Orders) order.Price /= 10_000;

        await HandleOrdersAsync(upload.Orders, "sniffer").ConfigureAwait(false);
    }

    private async Task HandleOrdersAsync(List<MarketOrder> orders, string source)
    {
        var saved = await Db.SaveOrdersAsync(orders, source).ConfigureAwait(false);
        await Db.RebuildPricesFromOrdersAsync(orders, source).ConfigureAwait(false);
        Ingest.AddOrders(saved);

        foreach (var order in orders.Take(50))
            OrderReceived?.Invoke(order);

        Log?.Invoke($"[{source}] {saved} ordres rebudes ({string.Join(", ", orders.Select(o => o.City).Distinct().Take(3))})");
        await ScheduleRecomputeAsync().ConfigureAwait(false);
        StateChanged?.Invoke();
    }

    public bool IsLocalClientRunning => _clientProcess is { HasExited: false };
    public int? LocalClientPid => IsLocalClientRunning ? _clientProcess!.Id : null;

    public void StartLocalClient()
    {
        if (IsLocalClientRunning) return;
        if (!File.Exists(ClientPath))
        {
            Log?.Invoke($"No trobo el client a '{ClientPath}'. Configura'n la ruta.");
            return;
        }

        // A client started by the Windows task scheduler (or by the user) is not
        // pointing at us. Two packet captures would duplicate everything, so the
        // one already running is replaced by ours.
        var existing = Process.GetProcessesByName("albiondata-client");
        foreach (var p in existing)
        {
            try
            {
                Log?.Invoke($"Hi ha un client en marxa (PID {p.Id}) que no envia dades aquí; el reinicio.");
                p.Kill(entireProcessTree: true);
                p.WaitForExit(4000);
            }
            catch (Exception ex) { Log?.Invoke($"No s'ha pogut aturar el client {p.Id}: {ex.Message}"); }
        }

        var ingest = $"http://localhost:{Ingest.Port}";
        if (AlsoUploadToPublicProject)
            ingest += "," + Region.PublicPowIngest();

        var psi = new ProcessStartInfo
        {
            FileName = ClientPath,
            // -nogui: no dashboard window, no tray icon, nothing on screen.
            // The app is the only UI; the process just sniffs and POSTs here.
            Arguments = $"-i \"{ingest}\" -nogui",
            UseShellExecute = false,
            CreateNoWindow = true,
            // Keeps albiondata-client.log next to the binary instead of in
            // whatever folder the app happened to be launched from.
            WorkingDirectory = Path.GetDirectoryName(ClientPath) ?? AppPaths.ClientDir
        };

        try
        {
            _clientProcess = Process.Start(psi);
            Log?.Invoke($"Client local iniciat en segon pla (ingesta: {ingest}).");

            var started = _clientProcess;
            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                if (started is { HasExited: true })
                    Log?.Invoke($"El client ha sortit de seguida (codi {started.ExitCode}). " +
                                "Comprova que la ruta apunti al fork amb suport -nogui.");
            });

            StateChanged?.Invoke();
        }
        catch (Exception ex)
        {
            Log?.Invoke($"No s'ha pogut iniciar el client: {ex.Message}");
        }
    }

    public void StopLocalClient()
    {
        try
        {
            if (_clientProcess is { HasExited: false }) _clientProcess.Kill(entireProcessTree: true);
        }
        catch (Exception ex) { Log?.Invoke($"Error aturant el client: {ex.Message}"); }
        finally
        {
            _clientProcess = null;
            StateChanged?.Invoke();
        }
    }

    // ----------------------------------------------------------------- nats

    public void StartNats()
    {
        if (Nats is not null) return;

        Nats = new NatsClient(Region.NatsUrl(), "marketorders.deduped");
        Nats.Log += m => Log?.Invoke(m);
        Nats.Message += (subject, json) => { _ = HandleNatsMessageAsync(json); };
        Nats.Start();
        StateChanged?.Invoke();
    }

    public async Task StopNatsAsync()
    {
        if (Nats is null) return;
        await Nats.StopAsync().ConfigureAwait(false);
        Nats = null;
        StateChanged?.Invoke();
    }

    private async Task HandleNatsMessageAsync(string json)
    {
        try
        {
            // marketorders.deduped publishes ONE order per message, while the
            // local HTTP ingest sends {"Orders":[...]}. Support both.
            var single = JsonSerializer.Deserialize<MarketOrder>(json);
            if (single is { } o && o.Id != 0 && !string.IsNullOrWhiteSpace(o.ItemId))
            {
                await HandleOrdersAsync(new List<MarketOrder> { o }, "nats").ConfigureAwait(false);
                return;
            }
        }
        catch (JsonException) { /* potser és un lot */ }
        catch (Exception ex) { Log?.Invoke($"Missatge NATS no processat: {ex.Message}"); return; }

        try
        {
            var upload = JsonSerializer.Deserialize<MarketUpload>(json);
            if (upload?.Orders is { Count: > 0 })
                await HandleOrdersAsync(upload.Orders, "nats").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log?.Invoke($"Missatge NATS no processat: {ex.Message}");
        }
    }

    // --------------------------------------------------------------- teardown

    public async ValueTask DisposeAsync()
    {
        _explorerCts.Cancel();
        if (_explorerTask is not null)
        {
            try { await _explorerTask.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
        _explorerCts.Dispose();
        _cleanupGate.Dispose();
        _itemRefreshGate.Dispose();
        _explorerWake.Dispose();
        StopLocalClient();
        if (Nats is not null) await Nats.DisposeAsync().ConfigureAwait(false);
        await Ingest.DisposeAsync().ConfigureAwait(false);
        Api.Dispose();
    }
}
