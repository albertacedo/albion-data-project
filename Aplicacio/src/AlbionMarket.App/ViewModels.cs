using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using AlbionMarket.Core.Models;

namespace AlbionMarket.App;

public static class QualityNames
{
    /// <summary>Official Albion quality names for the numeric quality 1–5.</summary>
    public static string Display(int quality) => quality switch
    {
        1 => "Normal",
        2 => "Good",
        3 => "Outstanding",
        4 => "Excellent",
        5 => "Masterpiece",
        _ => quality.ToString()
    };
}

public sealed class FlipRow : INotifyPropertyChanged
{
    private ImageSource? _icon;
    private bool _isFavorite;

    public string ItemId { get; init; } = "";
    public string Name { get; init; } = "";
    public int Quality { get; init; }
    public string QualityName => QualityNames.Display(Quality);

    public bool IsFavorite
    {
        get => _isFavorite;
        set
        {
            if (_isFavorite == value) return;
            _isFavorite = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StarVisibility));
        }
    }

    public Visibility StarVisibility => IsFavorite ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Filled in the background by <see cref="LoadIcon"/>.</summary>
    public ImageSource? Icon
    {
        get => _icon;
        private set
        {
            _icon = value;
            OnPropertyChanged();
        }
    }

    /// <summary>Called when the grid realises the row (see <c>LoadingRow</c>).</summary>
    public void LoadIcon() => ItemIcons.LoadAsync(ItemId, Quality, image => Icon = image);

    public string BuyCity { get; init; } = "";
    public int BuyPrice { get; init; }
    public string SellCity { get; init; } = "";
    public int InstantSellPrice { get; init; }
    public int InstantNetProfit { get; init; }
    public double InstantRoiPercent { get; init; }
    public int ListedNetProfit { get; init; }
    public double ListedRoiPercent { get; init; }
    public double BuyAgeHours { get; init; }
    public double SellAgeHours { get; init; }
    public double WorstAgeHours { get; init; }
    public string AgeText => $"{BuyAgeHours:0}h / {SellAgeHours:0}h";
    public string Source { get; init; } = "";
    public double WeightPerUnit { get; init; }
    public int StackSize { get; init; } = 1;
    public long InstantStackProfit { get; init; }
    public long ListedStackProfit { get; init; }

    public string WeightText => WeightPerUnit > 0 ? $"{WeightPerUnit:0.##} kg" : "-";
    public string StackWeightText => WeightPerUnit > 0 ? $"{WeightPerUnit * StackSize:0.#} kg" : "-";

    public Brush InstantBrush =>
        InstantNetProfit > 0 ? Brushes.MediumSpringGreen
                             : Brushes.IndianRed;

    public Brush ListedBrush =>
        ListedNetProfit > 0 ? Brushes.MediumSpringGreen
                            : Brushes.IndianRed;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class PriceItemRow : INotifyPropertyChanged
{
    private ImageSource? _icon;
    private bool _isFavorite;

    /// <summary>Full item id, including the enchantment suffix (for example T4_BAG@2).</summary>
    public string ItemId { get; init; } = "";
    /// <summary>Base product id without enchantment suffix.</summary>
    public string BaseItemId { get; init; } = "";
    public string Name { get; init; } = "";
    public int Tier { get; init; }
    public string TierText => Tier > 0 ? $"T{Tier}" : "-";
    public int Enchantment { get; init; }
    public string EnchantmentText => Enchantment.ToString();
    public int Quality { get; init; }
    public string QualityName => QualityNames.Display(Quality);
    public string GroupKey { get; init; } = "";
    public string CitiesText { get; init; } = "";
    public string CitiesSearch { get; init; } = "";
    public string BuyPriceText { get; init; } = "-";
    public string BuyDateText { get; init; } = "-";
    public string SellPriceText { get; init; } = "-";
    public string SellDateText { get; init; } = "-";
    public string WeightText { get; init; } = "-";
    public string StackText { get; init; } = "-";
    public string Source { get; init; } = "";

    public bool IsFavorite
    {
        get => _isFavorite;
        set
        {
            if (_isFavorite == value) return;
            _isFavorite = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StarVisibility));
        }
    }

    public Visibility StarVisibility => IsFavorite ? Visibility.Visible : Visibility.Collapsed;

    public ImageSource? Icon
    {
        get => _icon;
        private set
        {
            _icon = value;
            OnPropertyChanged();
        }
    }

    public void LoadIcon() => ItemIcons.LoadAsync(BaseItemId, Quality, image => Icon = image);

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class ProductPriceRow
{
    public string EnchantmentText { get; init; } = "0";
    public int Quality { get; init; }
    public string QualityName => QualityNames.Display(Quality);
    public string City { get; init; } = "";
    public string BuyPriceText { get; init; } = "-";
    public string BuyDateText { get; init; } = "-";
    public string SellPriceText { get; init; } = "-";
    public string SellDateText { get; init; } = "-";
    public string Source { get; init; } = "";
}

public sealed class PriceRow : INotifyPropertyChanged
{
    private ImageSource? _icon;

    public string ItemId { get; init; } = "";
    public int Quality { get; init; }
    public string QualityName => QualityNames.Display(Quality);

    /// <summary>Filled in the background by <see cref="LoadIcon"/>.</summary>
    public ImageSource? Icon
    {
        get => _icon;
        private set
        {
            _icon = value;
            OnPropertyChanged();
        }
    }

    public void LoadIcon() => ItemIcons.LoadAsync(ItemId, Quality, image => Icon = image);

    public string City { get; init; } = "";
    public int SellPriceMin { get; init; }
    public int BuyPriceMax { get; init; }
    public string SellDateText { get; init; } = "";
    public string BuyDateText { get; init; } = "";
    public string Source { get; init; } = "";

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class OrderRow
{
    public string TimeText { get; init; } = "";
    public string ItemId { get; init; } = "";
    public string City { get; init; } = "";
    public string Side { get; init; } = "";
    public int Price { get; init; }
    public int Amount { get; init; }
    public string Source { get; init; } = "";
}

public sealed class MainViewModel
{
    public ObservableCollection<FlipRow> Flips { get; } = new();
    public ObservableCollection<FlipRow> BulkFlips { get; } = new();
    public ObservableCollection<PriceItemRow> Products { get; } = new();
    public ObservableCollection<PriceRow> Prices { get; } = new();
    public ObservableCollection<OrderRow> Orders { get; } = new();

    public Dictionary<string, string> ItemNames { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public string NameOf(string itemId) =>
        ItemNames.TryGetValue(itemId, out var n) ? n : "";

    public FlipRow ToRow(Flip f) => new()
    {
        ItemId = f.ItemId,
        Name = NameOf(f.ItemId),
        Quality = f.Quality,
        BuyCity = f.BuyCity,
        BuyPrice = f.BuyPrice,
        SellCity = f.SellCity,
        InstantSellPrice = f.InstantSellPrice,
        InstantNetProfit = f.InstantNetProfit,
        InstantRoiPercent = f.InstantRoiPercent,
        ListedNetProfit = f.ListedNetProfit,
        ListedRoiPercent = f.ListedRoiPercent,
        BuyAgeHours = f.BuyAgeHours,
        SellAgeHours = f.SellAgeHours,
        WorstAgeHours = f.WorstAgeHours,
        Source = f.Source,
        WeightPerUnit = f.WeightPerUnit,
        StackSize = f.StackSize,
        InstantStackProfit = f.InstantStackProfit,
        ListedStackProfit = f.ListedStackProfit
    };

    public PriceRow ToRow(MarketPrice p) => new()
    {
        ItemId = p.ItemId,
        Quality = p.Quality,
        City = p.City,
        SellPriceMin = p.SellPriceMin,
        BuyPriceMax = p.BuyPriceMax,
        SellDateText = Fmt(p.SellPriceMinDate),
        BuyDateText = Fmt(p.BuyPriceMaxDate),
        Source = p.Source
    };

    public OrderRow ToRow(StoredOrder o) => new()
    {
        TimeText = o.LastSeenUtc == DateTime.MinValue ? "" : o.LastSeenUtc.ToLocalTime().ToString("HH:mm:ss"),
        ItemId = o.ItemId,
        City = o.City,
        Side = o.IsOffer ? "VENDA" : "COMPRA",
        Price = o.Price,
        Amount = o.Amount,
        Source = o.Source
    };

    private static string Fmt(DateTime dt) =>
        dt == DateTime.MinValue ? "-" : dt.ToLocalTime().ToString("dd/MM HH:mm");
}
