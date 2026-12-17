namespace AlbionMarket.Core.Models;

/// <summary>
/// A named opportunity filter: the city pair plus the tier/enchantment/quality
/// selection that was active when it was saved. Values use the same
/// comma-separated format as the filter settings.
/// </summary>
public sealed class SavedRoute
{
    public string Name { get; init; } = "";
    public string BuyCities { get; init; } = "";
    public string SellCities { get; init; } = "";
    public string Tiers { get; init; } = "";
    public string Enchantments { get; init; } = "";
    public string Qualities { get; init; } = "";

    public override string ToString() => Name;
}
