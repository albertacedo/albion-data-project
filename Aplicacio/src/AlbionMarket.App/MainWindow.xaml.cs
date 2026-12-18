using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using AlbionMarket.Core;
using AlbionMarket.Core.Engine;
using AlbionMarket.Core.Models;

namespace AlbionMarket.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private const string NoRoute = "Cap ruta";

    private MarketService? _svc;
    private bool _busy;
    private int _countTicks;
    private ScrollViewer? _logScroller;
    private bool _logFollowTail = true;
    private double _logPinnedVertical;
    private double _logPinnedHorizontal;
    private bool _logRestoring;
    private bool _loadingRoutes;
    private List<Flip> _allFlips = new();
    private List<SavedRoute> _routes = new();
    private List<PriceItemRow> _allProducts = new();
    private Dictionary<string, List<ProductPriceRow>> _productDetails = new(StringComparer.OrdinalIgnoreCase);
    private string? _detailBaseId;
    private string? _detailKey;
    private bool _loadingProducts;
    private readonly SemaphoreSlim _productsLoadGate = new(1, 1);
    private readonly HashSet<string> _refreshingKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _refreshMessages = new(StringComparer.OrdinalIgnoreCase);

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;
        RegionCombo.ItemsSource = Enum.GetValues<AlbionRegion>();
        _timer.Tick += (_, _) => UpdateCounters();
        _timer.Start();
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        AttachLogScroller();
        _svc = new MarketService();
        _svc.Log += AppendLog;
        _svc.FlipsChanged += OnFlipsChanged;
        _svc.StateChanged += () => Dispatcher.BeginInvoke(RefreshState);

        await _svc.StartAsync();
        _vm.ItemNames = await _svc.Db.GetItemNamesAsync();

        LoadSettingsIntoUi();
        LoadOpportunityFilters();
        await LoadRoutesAsync();
        AppendLog($"Base de dades: {_svc.Db.FilePath}");
        AppendLog($"Catàleg: {_vm.ItemNames.Count} items · preus en caché: {await _svc.Db.CountPricesAsync()}");
        await RefreshApiItemsCountAsync();

        // On every app open, refresh the favourites first: all cities,
        // qualities and enchantment variants. They appear at the top of Preus.
        // Skipped when automatic API updates are paused in Configuració.
        if (_svc.Favorites.Count > 0 && _svc.ApiAutoRefresh)
        {
            AppendLog($"En obrir l'app: consultant {_svc.Favorites.Count} preferits a l'API...");
            await _svc.RefreshFavoritesAsync();
        }
        else if (_svc.Favorites.Count > 0)
        {
            AppendLog("Actualització automàtica de l'API en pausa: no es consulten els preferits en obrir l'app.");
        }
        await _svc.RecomputeFlipsAsync();

        await LoadProductsAsync();
        RefreshState();

        // Default behaviour: the app is the only UI, so the sniffer and the
        // public feed start on their own. The checkbox in Configuració
        // (autoStart) turns this off.
        if (_svc.AutoStart)
        {
            AppendLog("Arrencada automàtica: client local en segon pla i NATS.");
            _svc.StartLocalClient();
            _svc.StartNats();
            RefreshState();
        }
    }

    private void LoadSettingsIntoUi()
    {
        if (_svc is null) return;

        Loaded_Region(_svc.Region);
        TaxBox.Text = (_svc.Options.TaxRate * 100).ToString("0.##", CultureInfo.InvariantCulture);
        SetupBox.Text = (_svc.Options.SetupFee * 100).ToString("0.##", CultureInfo.InvariantCulture);
        MaxInvestBox.Text = _svc.Options.MaxInvestment.ToString(CultureInfo.InvariantCulture);
        MinRoiBox.Text = _svc.Options.MinRoiPercent.ToString("0.#", CultureInfo.InvariantCulture);
        MaxAgeBox.Text = _svc.Options.MaxAgeHours.ToString("0.#", CultureInfo.InvariantCulture);
        MaxBuyAgeBox.Text = _svc.Options.MaxBuyAgeHours > 0
            ? _svc.Options.MaxBuyAgeHours.ToString("0.#", CultureInfo.InvariantCulture)
            : "";
        MaxSellAgeBox.Text = _svc.Options.MaxSellAgeHours > 0
            ? _svc.Options.MaxSellAgeHours.ToString("0.#", CultureInfo.InvariantCulture)
            : "";
        ListedCheck.IsChecked = _svc.Options.IncludeListed;
        ClientPathBox.Text = _svc.ClientPath;
        AlsoPublicCheck.IsChecked = _svc.AlsoUploadToPublicProject;
        AutoStartCheck.IsChecked = _svc.AutoStart;
        ApiAutoRefreshCheck.IsChecked = _svc.ApiAutoRefresh;
        SelectCleanupOption(_svc.CleanupDays);
        FavoritesBox.Text = string.Join(Environment.NewLine, _svc.Favorites);
        PortText.Text = _svc.IngestPort.ToString();
    }

    private void SelectCleanupOption(int days)
    {
        foreach (var item in CleanupCombo.Items.OfType<ComboBoxItem>())
        {
            if (int.TryParse(item.Tag?.ToString(), out var value) && value == days)
            {
                CleanupCombo.SelectedItem = item;
                return;
            }
        }
        if (CleanupCombo.Items.Count > 0) CleanupCombo.SelectedIndex = 0;
    }

    private int SelectedCleanupDays()
    {
        if (CleanupCombo.SelectedItem is ComboBoxItem item &&
            int.TryParse(item.Tag?.ToString(), out var value))
            return value;
        return 0;
    }

    private void Loaded_Region(AlbionRegion region)
    {
        RegionCombo.SelectedItem = region;
        RegionLabel.Text = region.ToString();
    }

    // ---------------------------------------------------------------- events

    private void FlipsGrid_LoadingRow(object? sender, DataGridRowEventArgs e)
    {
        if (e.Row.DataContext is FlipRow row) row.LoadIcon();
    }

    private void ProductsGrid_LoadingRow(object? sender, DataGridRowEventArgs e)
    {
        if (e.Row.DataContext is PriceItemRow row) row.LoadIcon();
    }

    private void ProductPhoto_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount >= 2 && sender is FrameworkElement { DataContext: PriceItemRow row })
        {
            e.Handled = true;
            ToggleFavorite(row.BaseItemId);
        }
        // Single click is left unhandled so the row is selected and the
        // detail panel opens below the list.
    }

    private void FlipPhoto_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount >= 2 && sender is FrameworkElement { DataContext: FlipRow row })
        {
            e.Handled = true;
            ToggleFavorite(BaseItemId(row.ItemId));
        }
    }

    private void DetailPhoto_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount >= 2 && _detailBaseId is not null)
        {
            e.Handled = true;
            ToggleFavorite(_detailBaseId);
        }
    }

    private bool IsFavoriteBase(string itemId)
    {
        var baseId = BaseItemId(itemId);
        return _svc?.Favorites.Any(f =>
            string.Equals(BaseItemId(f), baseId, StringComparison.OrdinalIgnoreCase)) == true;
    }

    private void ToggleFavorite(string baseId)
    {
        if (_svc is null) return;

        var existing = _svc.Favorites.FirstOrDefault(f =>
            string.Equals(BaseItemId(f), baseId, StringComparison.OrdinalIgnoreCase));
        bool nowFavorite;
        if (existing is not null)
        {
            _svc.Favorites.Remove(existing);
            nowFavorite = false;
            AppendLog($"Preferits: tret {baseId}.");
        }
        else
        {
            _svc.Favorites.Add(baseId);
            nowFavorite = true;
            AppendLog($"Preferits: afegit {baseId}.");
        }
        _svc.SaveSettings();

        foreach (var row in _allProducts.Where(r =>
                     string.Equals(r.BaseItemId, baseId, StringComparison.OrdinalIgnoreCase)))
            row.IsFavorite = nowFavorite;
        foreach (var row in _vm.Products.Where(r =>
                     string.Equals(r.BaseItemId, baseId, StringComparison.OrdinalIgnoreCase)))
            row.IsFavorite = nowFavorite;
        foreach (var row in _vm.Flips.Concat(_vm.BulkFlips).Where(r =>
                     string.Equals(BaseItemId(r.ItemId), baseId, StringComparison.OrdinalIgnoreCase)))
            row.IsFavorite = nowFavorite;

        FavoritesBox.Text = string.Join(Environment.NewLine, _svc.Favorites);
        ApplyProductFilter();
        RefreshDetailStar();
        RefreshState();
    }

    private void ProductsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProductsGrid.SelectedItem is PriceItemRow row) ShowProductDetail(row);
    }

    private void ShowProductDetail(PriceItemRow row)
    {
        if (ProductDetailPanel is null) return;
        _detailBaseId = row.BaseItemId;
        _detailKey = row.GroupKey;

        var details = _productDetails.TryGetValue(row.GroupKey, out var found)
            ? found
            : new List<ProductPriceRow>();
        var cityCount = details
            .Select(d => d.City)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        DetailTitle.Text = string.IsNullOrWhiteSpace(row.Name)
            ? row.ItemId
            : $"{row.Name} ({row.ItemId})";
        DetailSubtitle.Text =
            $"Nivell {row.TierText} · Encanteri {row.EnchantmentText} · Qualitat {row.QualityName} · " +
            $"Pes {row.WeightText} · Pila {row.StackText} · {cityCount} ciutats";
        DetailIcon.Source = null;
        ItemIcons.LoadAsync(row.BaseItemId, row.Quality, image => DetailIcon.Source = image);
        DetailStar.Visibility = row.IsFavorite ? Visibility.Visible : Visibility.Collapsed;
        ProductDetailGrid.ItemsSource = details;
        ProductDetailPanel.Visibility = Visibility.Visible;
        UpdateDetailRefreshButton();
    }

    private void UpdateDetailRefreshButton()
    {
        if (RefreshProductButton is null) return;
        var refreshing = _detailKey is not null && _refreshingKeys.Contains(_detailKey);
        RefreshProductButton.Content = refreshing ? "Actualitzant..." : "Actualitza de l'API";
        RefreshProductButton.IsEnabled = !refreshing;
        DetailRefreshStatus.Text = _detailKey is not null &&
            _refreshMessages.TryGetValue(_detailKey, out var message)
            ? message
            : "";
    }

    private void RefreshDetailStar()
    {
        if (_detailBaseId is null || ProductDetailPanel.Visibility != Visibility.Visible) return;
        var favorite = _allProducts.Any(r =>
            string.Equals(r.BaseItemId, _detailBaseId, StringComparison.OrdinalIgnoreCase) && r.IsFavorite);
        DetailStar.Visibility = favorite ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void RefreshProduct_Click(object sender, RoutedEventArgs e)
    {
        if (_svc is null || _detailKey is null) return;
        var key = _detailKey;
        var selected = _allProducts.FirstOrDefault(r =>
            string.Equals(r.GroupKey, key, StringComparison.OrdinalIgnoreCase));
        if (selected is null || !_refreshingKeys.Add(key)) return;

        _refreshMessages.Remove(key);
        UpdateDetailRefreshButton();
        try
        {
            var result = await _svc.RefreshItemAsync(selected.ItemId, selected.Quality);
            _refreshMessages[key] = result.Message;
            if (result.Success && result.Rows > 0)
                await LoadProductsAsync(preserveDetail: true);
        }
        finally
        {
            _refreshingKeys.Remove(key);
            UpdateDetailRefreshButton();
        }
    }

    private void CloseProductDetail_Click(object sender, RoutedEventArgs e) => CloseProductDetail();

    private void CloseProductDetail()
    {
        if (ProductDetailPanel is null) return;
        ProductDetailPanel.Visibility = Visibility.Collapsed;
        ProductDetailGrid.ItemsSource = null;
        DetailStar.Visibility = Visibility.Collapsed;
        _detailBaseId = null;
        _detailKey = null;
        DetailRefreshStatus.Text = "";
        ProductsGrid.SelectedItem = null;
    }

    private void OnFlipsChanged(List<Flip> flips)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _allFlips = flips;
            ApplyOpportunityFilters(save: false);
            RefreshState();
        });
    }

    private void ApplyOpportunityFilters_Click(object sender, RoutedEventArgs e) =>
        ApplyOpportunityFilters(save: true);

    private void ApplyOpportunityFilters(bool save)
    {
        var buyCities = BuyCityFilterCombo.SelectedValues();
        var sellCities = SellCityFilterCombo.SelectedValues();
        var tiers = TierFilterCombo.SelectedValues();
        var enchantments = EnchantmentFilterCombo.SelectedValues();
        var qualities = QualityFilterCombo.SelectedValues();

        var filtered = _allFlips.Where(f =>
            (buyCities.Count == 0 || buyCities.Contains(f.BuyCity)) &&
            (sellCities.Count == 0 || sellCities.Contains(f.SellCity)) &&
            (tiers.Count == 0 || tiers.Contains(ItemTier(f.ItemId))) &&
            (enchantments.Count == 0 || enchantments.Contains(ItemEnchantment(f.ItemId).ToString(CultureInfo.InvariantCulture))) &&
            (qualities.Count == 0 || qualities.Contains(f.Quality.ToString(CultureInfo.InvariantCulture)))).ToList();

        var flips = filtered.Where(f => !f.IsBulk).ToList();
        var bulk = filtered.Where(f => f.IsBulk).ToList();
        _vm.Flips.Clear();
        foreach (var flip in flips)
        {
            var row = _vm.ToRow(flip);
            row.IsFavorite = IsFavoriteBase(flip.ItemId);
            _vm.Flips.Add(row);
        }
        _vm.BulkFlips.Clear();
        foreach (var flip in bulk)
        {
            var row = _vm.ToRow(flip);
            row.IsFavorite = IsFavoriteBase(flip.ItemId);
            _vm.BulkFlips.Add(row);
        }
        FlipsTab.Header = $"Flips ({flips.Count})";
        BulkTab.Header = $"Bulk ({bulk.Count})";
        FlipsCountText.Text = $"{filtered.Count} de {_allFlips.Count} oportunitats";

        if (save && _svc is not null)
        {
            _svc.Db.SetSetting("filterBuyCity", string.Join(",", buyCities));
            _svc.Db.SetSetting("filterSellCity", string.Join(",", sellCities));
            _svc.Db.SetSetting("filterTier", string.Join(",", tiers));
            _svc.Db.SetSetting("filterEnchantment", string.Join(",", enchantments));
            _svc.Db.SetSetting("filterQuality", string.Join(",", qualities));
            AppendLog("Filtres d'oportunitats desats.");
        }
    }

    private void LoadOpportunityFilters()
    {
        if (_svc is null) return;

        // Drop Black Market from any previously saved buy filter.
        var savedBuy = _svc.Db.GetSetting("filterBuyCity") ?? "";
        var buyValues = savedBuy
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(Locations.CanBuyIn)
            .ToList();
        var cleanedBuy = string.Join(",", buyValues);
        if (!string.Equals(savedBuy, cleanedBuy, StringComparison.Ordinal))
            _svc.Db.SetSetting("filterBuyCity", cleanedBuy);

        SetFilterSelection(BuyCityFilterCombo, cleanedBuy);
        SetFilterSelection(SellCityFilterCombo, _svc.Db.GetSetting("filterSellCity"));
        SetFilterSelection(TierFilterCombo, _svc.Db.GetSetting("filterTier"));
        SetFilterSelection(EnchantmentFilterCombo, _svc.Db.GetSetting("filterEnchantment"));
        SetFilterSelection(QualityFilterCombo, _svc.Db.GetSetting("filterQuality"));
        ApplyOpportunityFilters(save: false);
    }

    private static void SetFilterSelection(MultiSelectComboBox filter, string? value) =>
        filter.SetSelectedValues((value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    // ----------------------------------------------------------------- routes

    private async Task LoadRoutesAsync(string? selectName = null)
    {
        if (_svc is null) return;

        var allRoutes = await _svc.Db.GetRoutesAsync();
        var invalidRoutes = allRoutes.Where(r => !Locations.CanBuyIn(r.BuyCities)).ToList();
        foreach (var route in invalidRoutes)
            await _svc.Db.DeleteRouteAsync(route.Name);
        _routes = allRoutes.Except(invalidRoutes).ToList();
        var names = new List<string> { NoRoute };
        names.AddRange(_routes.Select(r => r.Name));

        _loadingRoutes = true;
        try
        {
            RouteCombo.ItemsSource = names;
            RouteCombo.SelectedItem = selectName is not null && names.Contains(selectName)
                ? selectName
                : NoRoute;
        }
        finally { _loadingRoutes = false; }

        RouteHintText.Text = _routes.Count == 0
            ? "Encara no n'hi ha cap de desada."
            : $"{_routes.Count} rutes desades.";
    }

    private void RouteCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingRoutes || _svc is null) return;

        var name = RouteCombo.SelectedItem as string;
        if (string.IsNullOrEmpty(name) || name == NoRoute)
        {
            RouteNameBox.Text = "";
            RouteHintText.Text = _routes.Count == 0
                ? "Encara no n'hi ha cap de desada."
                : $"{_routes.Count} rutes desades.";
            return;
        }

        var route = _routes.FirstOrDefault(r => r.Name == name);
        if (route is null) return;

        RouteNameBox.Text = route.Name;
        RouteHintText.Text = $"{route.BuyCities} → {route.SellCities}";
        SetFilterSelection(BuyCityFilterCombo, route.BuyCities);
        SetFilterSelection(SellCityFilterCombo, route.SellCities);
        SetFilterSelection(TierFilterCombo, route.Tiers);
        SetFilterSelection(EnchantmentFilterCombo, route.Enchantments);
        SetFilterSelection(QualityFilterCombo, route.Qualities);
        ApplyOpportunityFilters(save: true);
        AppendLog($"Ruta aplicada: {route.Name}.");
    }

    private async void SaveRoute_Click(object sender, RoutedEventArgs e)
    {
        if (_svc is null) return;

        var buyCities = BuyCityFilterCombo.SelectedValues();
        var sellCities = SellCityFilterCombo.SelectedValues();
        if (buyCities.Count != 1 || sellCities.Count != 1)
        {
            AppendLog("Una ruta necessita exactament una ciutat de compra i una de venda.");
            return;
        }

        var buy = buyCities.First();
        var sell = sellCities.First();
        if (!Locations.CanBuyIn(buy))
        {
            AppendLog("El Black Market no es pot fer servir com a ciutat de compra.");
            return;
        }
        var name = RouteNameBox.Text.Trim();
        if (name.Length == 0) name = $"{buy} → {sell}";

        var route = new SavedRoute
        {
            Name = name,
            BuyCities = buy,
            SellCities = sell,
            Tiers = string.Join(",", TierFilterCombo.SelectedValues()),
            Enchantments = string.Join(",", EnchantmentFilterCombo.SelectedValues()),
            Qualities = string.Join(",", QualityFilterCombo.SelectedValues())
        };

        await _svc.Db.SaveRouteAsync(route);
        await LoadRoutesAsync(name);
        AppendLog($"Ruta desada: {name} ({buy} → {sell}).");
    }

    private async void DeleteRoute_Click(object sender, RoutedEventArgs e)
    {
        if (_svc is null) return;

        var name = RouteCombo.SelectedItem as string;
        if (string.IsNullOrEmpty(name) || name == NoRoute)
        {
            AppendLog("Selecciona una ruta desada abans d'esborrar-la.");
            return;
        }

        await _svc.Db.DeleteRouteAsync(name);
        RouteNameBox.Text = "";
        await LoadRoutesAsync();
        AppendLog($"Ruta esborrada: {name}.");
    }

    private static string ItemTier(string itemId) =>
        itemId.Split('_', 2)[0].ToUpperInvariant();

    private static int ItemEnchantment(string itemId)
    {
        var at = itemId.LastIndexOf('@');
        return at >= 0 && int.TryParse(itemId[(at + 1)..], out var enchantment)
            ? enchantment
            : 0;
    }

    private void AttachLogScroller()
    {
        if (_logScroller is not null) return;
        LogBox.ApplyTemplate();
        _logScroller = LogBox.Template.FindName("PART_ContentHost", LogBox) as ScrollViewer;
        if (_logScroller is not null) _logScroller.ScrollChanged += LogScroll_ScrollChanged;
    }

    private void LogScroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_logScroller is null || _logRestoring) return;
        var atBottom = _logScroller.ScrollableHeight <= 0 ||
                       _logScroller.VerticalOffset >= _logScroller.ScrollableHeight - 2;
        _logFollowTail = atBottom;
        if (!atBottom)
        {
            _logPinnedVertical = _logScroller.VerticalOffset;
            _logPinnedHorizontal = _logScroller.HorizontalOffset;
        }
    }

    private void AppendLog(string message)
    {
        Dispatcher.BeginInvoke(() =>
        {
            var line = $"{DateTime.Now:HH:mm:ss}  {message}{Environment.NewLine}";
            var follow = _logScroller is null || _logFollowTail;
            var pinnedV = _logPinnedVertical;
            var pinnedH = _logPinnedHorizontal;

            // While text grows below the user's viewport, ignore caret-driven
            // ScrollChanged events until the pinned offset is restored.
            if (!follow) _logRestoring = true;
            LogBox.AppendText(line);
            if (LogBox.Text.Length > 120_000)
            {
                LogBox.Text = LogBox.Text[^80_000..];
                LogBox.CaretIndex = LogBox.Text.Length;
            }

            if (follow)
            {
                LogBox.ScrollToEnd();
                _logFollowTail = true;
                _logRestoring = false;
                return;
            }

            // The user is reading older lines: keep their viewport fixed
            // while new messages are appended below.
            Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
            {
                if (_logScroller is null)
                {
                    _logRestoring = false;
                    return;
                }
                try
                {
                    _logScroller.ScrollToVerticalOffset(Math.Min(pinnedV, _logScroller.ScrollableHeight));
                    _logScroller.ScrollToHorizontalOffset(Math.Min(pinnedH, _logScroller.ScrollableWidth));
                    _logPinnedVertical = pinnedV;
                    _logPinnedHorizontal = pinnedH;
                    _logFollowTail = false;
                }
                finally { _logRestoring = false; }
            });
        });
    }

    private void UpdateCounters()
    {
        if (_svc is null) return;
        IngestRequestsText.Text = _svc.Ingest.RequestCount.ToString("N0");
        IngestOrdersText.Text = _svc.Ingest.OrderCount.ToString("N0");
        NatsCountText.Text = (_svc.Nats?.MessagesReceived ?? 0).ToString("N0");

        // The total keeps changing as NATS writes rows, but counting 20k rows
        // every second is wasted work: refresh it every five ticks.
        if (++_countTicks % 5 == 0) _ = RefreshDbCountAsync();
    }

    private async Task RefreshDbCountAsync()
    {
        if (_svc is null) return;
        try
        {
            var n = await _svc.Db.CountOrdersAsync();
            DbOrdersText.Text = n.ToString("N0");
            await RefreshApiItemsCountAsync();
        }
        catch { /* comptador informatiu: si falla, no destorbem */ }
    }

    private async Task RefreshApiItemsCountAsync()
    {
        if (_svc is null) return;
        try
        {
            var n = await _svc.Db.CountPriceItemsAsync();
            ApiItemsText.Text = n.ToString("N0");
        }
        catch { /* comptador informatiu */ }
    }

    private void RefreshState()
    {
        if (_svc is null) return;

        var apiState = _svc.LastRefreshUtc is { } last
            ? $"API: {last.ToLocalTime():HH:mm:ss}"
            : $"API: dades en caché ({_vm.Flips.Count} oportunitats)";

        StatusText.Text =
            $"{apiState}" +
            $"  ·  Ingesta: {(_svc.Ingest.IsRunning ? "activa" : "aturada")}" +
            $"  ·  NATS: {(_svc.Nats is { IsConnected: true } ? "connectat" : "desconnectat")}";

        SnifferStatusText.Text = _svc.IsLocalClientRunning
            ? $"Client local en marxa (PID {_svc.LocalClientPid})"
            : "Client local aturat";

        ClientButton.Content = _svc.IsLocalClientRunning ? "Aturar client" : "Iniciar client";
        NatsButton.Content = _svc.Nats is null ? "Connectar NATS" : "Desconnectar NATS";
    }

    // --------------------------------------------------------------- actions

    private async void ImportApi_Click(object sender, RoutedEventArgs e)
    {
        if (_svc is null || _busy) return;
        _busy = true;
        try
        {
            ApplyFilters(showLog: false);
            await _svc.RefreshFavoritesAsync();
            await LoadProductsAsync();
        }
        finally { _busy = false; }
    }

    private void MainTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // SelectionChanged bubbles from inner controls (the DataGrid in Preus,
        // the inner Oportunitats tabs, ComboBoxes…). Only react when a tab
        // actually changed; otherwise clicking a price row would reload the
        // list and close the detail panel immediately.
        var tabChanged = e.AddedItems.OfType<TabItem>().Any() || e.RemovedItems.OfType<TabItem>().Any();
        if (!tabChanged) return;
        if (ReferenceEquals(MainTabs.SelectedItem, PricesTab) && _svc is not null && !_loadingProducts)
            _ = LoadProductsAsync();
    }

    private void ProductFilter_TextChanged(object sender, TextChangedEventArgs e) => ApplyProductFilter();

    private async void ReloadProducts_Click(object sender, RoutedEventArgs e) => await LoadProductsAsync();

    private async Task LoadProductsAsync(bool preserveDetail = false)
    {
        if (_svc is null) return;
        await _productsLoadGate.WaitAsync();
        _loadingProducts = true;
        try
        {
            var keepKey = preserveDetail ? _detailKey : null;
            if (_vm.ItemNames.Count == 0)
                _vm.ItemNames = await _svc.Db.GetItemNamesAsync();
            var prices = await _svc.Db.GetPricesAsync(onlyActive: true);
            var built = BuildProducts(prices, _vm.ItemNames, _svc.Favorites);
            _allProducts = built.Rows;
            _productDetails = built.Details;
            CloseProductDetail();
            ApplyProductFilter();
            if (keepKey is not null)
            {
                var row = _vm.Products.FirstOrDefault(p =>
                    string.Equals(p.GroupKey, keepKey, StringComparison.OrdinalIgnoreCase));
                if (row is not null)
                {
                    ProductsGrid.SelectedItem = row;
                    ProductsGrid.ScrollIntoView(row);
                }
            }
            AppendLog($"Preus carregats de la BD: {_allProducts.Count} variants " +
                      $"({_allProducts.Select(r => r.BaseItemId).Distinct(StringComparer.OrdinalIgnoreCase).Count()} productes).");
        }
        catch (Exception ex) { AppendLog($"Error carregant preus: {ex.Message}"); }
        finally
        {
            _loadingProducts = false;
            _productsLoadGate.Release();
        }
    }

    private void ApplyProductFilter()
    {
        var query = ProductFilterBox.Text.Trim();
        var filtered = (query.Length == 0
                ? _allProducts
                : _allProducts.Where(p =>
                    p.ItemId.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    p.BaseItemId.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    p.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    p.EnchantmentText.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    p.QualityName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    p.CitiesSearch.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    p.TierText.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    p.Source.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList())
            .OrderByDescending(p => p.IsFavorite)
            .ThenBy(p => p.BaseItemId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Enchantment)
            .ThenBy(p => p.Quality)
            .ThenBy(p => p.ItemId, StringComparer.OrdinalIgnoreCase)
            .ToList();

        _vm.Products.Clear();
        foreach (var product in filtered) _vm.Products.Add(product);
        var productCount = filtered
            .Select(p => p.BaseItemId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
        ProductsCountText.Text = $"{filtered.Count} variants · {productCount} productes";

        if (_detailKey is not null && !filtered.Any(p =>
                string.Equals(p.GroupKey, _detailKey, StringComparison.OrdinalIgnoreCase)))
            CloseProductDetail();
        else
            RefreshDetailStar();
    }

    private static (List<PriceItemRow> Rows, Dictionary<string, List<ProductPriceRow>> Details) BuildProducts(
        List<MarketPrice> prices, Dictionary<string, string> names, IEnumerable<string> favorites)
    {
        var rows = new List<PriceItemRow>();
        var details = new Dictionary<string, List<ProductPriceRow>>(StringComparer.OrdinalIgnoreCase);
        var favoriteIds = new HashSet<string>(
            favorites.Select(BaseItemId), StringComparer.OrdinalIgnoreCase);

        // One row per product + enchantment + quality; all cities are aggregated
        // into that row (price range and oldest timestamp). The per-city rows are
        // kept in Details and shown when the row is clicked.
        foreach (var group in prices.GroupBy(p =>
                     (Base: BaseItemId(p.ItemId), Enchantment: ItemEnchantment(p.ItemId), p.Quality)))
        {
            var variants = group.ToList();
            var baseId = group.Key.Base;
            var enchantment = group.Key.Enchantment;
            var quality = group.Key.Quality;
            var fullId = variants[0].ItemId;
            var name = names.TryGetValue(fullId, out var found)
                ? found
                : names.TryGetValue(baseId, out found) ? found : "";

            // Black Market is sell-only: it never contributes a buy price or a
            // buy timestamp, only sell prices (what the Black Market pays you).
            var buyVariants = variants
                .Where(p => p.HasSell && Locations.CanBuyIn(p.City))
                .ToList();
            var buyPrices = buyVariants.Select(p => p.SellPriceMin).ToList();
            var sellPrices = variants.Where(p => p.HasBuy).Select(p => p.BuyPriceMax).ToList();
            var buyDate = OldestDate(buyVariants.Select(p => p.SellPriceMinDate));
            var sellDate = OldestDate(variants.Where(p => p.HasBuy).Select(p => p.BuyPriceMaxDate));

            var cities = variants
                .Select(p => p.City)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(CityOrder)
                .ToList();
            var citiesText = cities.Count switch
            {
                0 => "-",
                1 => cities[0],
                _ => $"{cities[0]} +{cities.Count - 1}"
            };

            var weight = variants.Max(p => p.WeightPerUnit);
            var stack = Math.Max(1, variants.Max(p => p.StackSize));
            var detailKey = $"{baseId}|{enchantment}|{quality}";

            rows.Add(new PriceItemRow
            {
                ItemId = fullId,
                BaseItemId = baseId,
                Name = name,
                Tier = ParseTier(baseId),
                Enchantment = enchantment,
                Quality = quality,
                GroupKey = detailKey,
                CitiesText = citiesText,
                CitiesSearch = string.Join(", ", cities),
                BuyPriceText = PriceRange(buyPrices),
                BuyDateText = FmtDate(buyDate),
                SellPriceText = PriceRange(sellPrices),
                SellDateText = FmtDate(sellDate),
                WeightText = weight > 0 ? $"{weight:0.##} kg" : "-",
                StackText = stack > 1 ? stack.ToString("N0") : "-",
                Source = CombineSources(variants),
                IsFavorite = favoriteIds.Contains(baseId)
            });

            details[detailKey] = variants
                .OrderBy(p => CityOrder(p.City))
                .Select(p => new ProductPriceRow
                {
                    EnchantmentText = enchantment.ToString(CultureInfo.InvariantCulture),
                    Quality = quality,
                    City = p.City,
                    BuyPriceText = p.HasSell && Locations.CanBuyIn(p.City)
                        ? p.SellPriceMin.ToString("N0", CultureInfo.CurrentCulture)
                        : "-",
                    BuyDateText = p.HasSell && Locations.CanBuyIn(p.City)
                        ? FmtDate(p.SellPriceMinDate)
                        : "-",
                    SellPriceText = p.HasBuy ? p.BuyPriceMax.ToString("N0", CultureInfo.CurrentCulture) : "-",
                    SellDateText = FmtDate(p.BuyPriceMaxDate),
                    Source = p.Source
                })
                .ToList();
        }

        return (rows, details);
    }

    private static DateTime OldestDate(IEnumerable<DateTime> dates)
    {
        DateTime? oldest = null;
        foreach (var date in dates)
        {
            if (date == DateTime.MinValue) continue;
            if (oldest is null || date < oldest) oldest = date;
        }
        return oldest ?? DateTime.MinValue;
    }

    private static string PriceRange(List<int> prices)
    {
        if (prices.Count == 0) return "-";
        var min = prices.Min();
        var max = prices.Max();
        return min == max
            ? min.ToString("N0", CultureInfo.CurrentCulture)
            : $"{min.ToString("N0", CultureInfo.CurrentCulture)}–{max.ToString("N0", CultureInfo.CurrentCulture)}";
    }

    private static string CombineSources(List<MarketPrice> variants)
    {
        var sources = variants
            .Select(p => p.Source)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (sources.Count == 0) return "";
        if (sources.Count == 1) return sources[0];
        return sources.Contains("api", StringComparer.OrdinalIgnoreCase) &&
               sources.Contains("sniffer", StringComparer.OrdinalIgnoreCase)
            ? "mixed"
            : string.Join("/", sources);
    }

    private static string BaseItemId(string itemId)
    {
        var at = itemId.IndexOf('@');
        return at > 0 ? itemId[..at] : itemId;
    }

    private static int ParseTier(string itemId) =>
        itemId.Length > 1 && (itemId[0] == 'T' || itemId[0] == 't') && char.IsDigit(itemId[1])
            ? itemId[1] - '0'
            : 0;

    private static int CityOrder(string city)
    {
        var i = Array.FindIndex(Locations.MainCities,
            c => string.Equals(c, city, StringComparison.OrdinalIgnoreCase));
        return i >= 0 ? i : int.MaxValue;
    }

    private static string FmtDate(DateTime dt) =>
        dt == DateTime.MinValue ? "-" : dt.ToLocalTime().ToString("dd/MM HH:mm");

    private void Client_Click(object sender, RoutedEventArgs e)
    {
        if (_svc is null) return;
        if (_svc.IsLocalClientRunning) _svc.StopLocalClient();
        else _svc.StartLocalClient();
        RefreshState();
    }

    private async void Nats_Click(object sender, RoutedEventArgs e)
    {
        if (_svc is null) return;
        if (_svc.Nats is null) _svc.StartNats();
        else await _svc.StopNatsAsync();
        RefreshState();
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_svc is null) return;

        if (RegionCombo.SelectedItem is AlbionRegion region) _svc.SetRegion(region);
        _svc.Options.TaxRate = ReadDouble(TaxBox.Text, 4) / 100.0;
        _svc.Options.SetupFee = ReadDouble(SetupBox.Text, 2.5) / 100.0;
        _svc.Options.MaxInvestment = (int)ReadDouble(MaxInvestBox.Text, 0);
        _svc.ClientPath = ClientPathBox.Text.Trim();
        _svc.AlsoUploadToPublicProject = AlsoPublicCheck.IsChecked == true;
        _svc.AutoStart = AutoStartCheck.IsChecked == true;
        var wasApiAutoRefresh = _svc.ApiAutoRefresh;
        _svc.ApiAutoRefresh = ApiAutoRefreshCheck.IsChecked == true;
        _svc.CleanupDays = SelectedCleanupDays();

        _svc.Favorites.Clear();
        _svc.Favorites.AddRange(FavoritesBox.Text
            .Split(new[] { '\r', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase));

        ApplyFilters(showLog: false);
        _svc.SaveSettings();
        if (wasApiAutoRefresh != _svc.ApiAutoRefresh) _svc.ApplyApiAutoRefresh();
        RegionLabel.Text = _svc.Region.ToString();
        AppendLog("Configuració desada.");
        RefreshState();
        await LoadProductsAsync();
        if (_svc.CleanupDays > 0) _ = _svc.CleanupIfDueAsync();
    }

    private async void SyncItems_Click(object sender, RoutedEventArgs e)
    {
        if (_svc is null) return;
        var n = await ItemCatalog.SyncAsync(_svc.Db, AppendLog);
        _vm.ItemNames = await _svc.Db.GetItemNamesAsync();
        await _svc.RecomputeFlipsAsync();
        await LoadProductsAsync();
        AppendLog($"Catàleg sincronitzat ({n} items).");
    }

    private void ApplyFilters(bool showLog)
    {
        if (_svc is null) return;

        _svc.Options.MinRoiPercent = ReadDouble(MinRoiBox.Text, 10);
        _svc.Options.MaxAgeHours = ReadDouble(MaxAgeBox.Text, 48);
        _svc.Options.MaxBuyAgeHours = ReadOptionalAge(MaxBuyAgeBox.Text);
        _svc.Options.MaxSellAgeHours = ReadOptionalAge(MaxSellAgeBox.Text);
        _svc.Options.IncludeListed = ListedCheck.IsChecked == true;
        _svc.SaveSettings();

        _ = _svc.RecomputeFlipsAsync();
        if (showLog) AppendLog("Filtres aplicats.");
    }

    private static double ReadDouble(string text, double fallback)
    {
        text = text.Replace(',', '.');
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;
    }

    /// <summary>Empty box means "no extra limit" (0).</summary>
    private static double ReadOptionalAge(string text)
    {
        text = (text ?? "").Replace(',', '.').Trim();
        if (text.Length == 0) return 0;
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0
            ? v
            : 0;
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _timer.Stop();
        try { _svc?.DisposeAsync().AsTask().Wait(3000); }
        catch { /* al tancar, no val la pena molestar l'usuari */ }
    }
}
