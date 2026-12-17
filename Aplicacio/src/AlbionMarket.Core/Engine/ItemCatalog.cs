using System.Globalization;
using System.Xml;
using AlbionMarket.Core.Data;

namespace AlbionMarket.Core.Engine;

/// <summary>
/// Downloads the community item dump (id -> localized name) so the UI can show
/// "Adept's Bag" instead of "T4_BAG", plus each item's weight and maximum stack
/// size from the same dump. Names are fetched only when the table is empty;
/// weight/stack metadata is fetched once (or from the Settings button).
/// </summary>
public static class ItemCatalog
{
    private const string ItemsUrl =
        "https://raw.githubusercontent.com/ao-data/ao-bin-dumps/master/formatted/items.txt";

    private const string MetadataUrl =
        "https://raw.githubusercontent.com/ao-data/ao-bin-dumps/master/items.xml";

    public static async Task<int> SyncAsync(
        MarketDatabase db, Action<string>? log = null, CancellationToken ct = default)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("AlbionMarket/0.1");

        log?.Invoke("Descarregant el catàleg d'items...");
        var text = await http.GetStringAsync(ItemsUrl, ct).ConfigureAwait(false);

        var rows = new List<(string, string)>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0) continue;

            // Format: "   1: T4_BAG                              : Adept's Bag"
            var parts = line.Split(':', 3);
            if (parts.Length < 3) continue;

            var id = parts[1].Trim();
            var name = parts[2].Trim();
            if (id.Length == 0 || name.Length == 0) continue;
            if (!id.StartsWith("T", StringComparison.OrdinalIgnoreCase) &&
                !id.StartsWith("UNIQUE", StringComparison.OrdinalIgnoreCase)) continue;

            rows.Add((id, name));
        }

        if (rows.Count == 0)
        {
            log?.Invoke("El catàleg ha arribat buit; es manté l'antic.");
            return 0;
        }

        await db.SaveItemsAsync(rows, ct).ConfigureAwait(false);
        log?.Invoke($"Catàleg actualitzat: {rows.Count} items.");
        await SyncMetadataAsync(db, log, ct).ConfigureAwait(false);
        return rows.Count;
    }

    /// <summary>
    /// Reads weight and max stack size from the raw ao-bin-dumps items.xml
    /// (streaming XmlReader: the file is ~11 MB) and updates the items table.
    /// </summary>
    public static async Task<int> SyncMetadataAsync(
        MarketDatabase db, Action<string>? log = null, CancellationToken ct = default)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("AlbionMarket/0.1");

        log?.Invoke("Descarregant pesos i mides de pila dels items...");
        await using var stream = await http.GetStreamAsync(MetadataUrl, ct).ConfigureAwait(false);
        using var xml = XmlReader.Create(stream, new XmlReaderSettings
        {
            Async = true,
            IgnoreComments = true,
            IgnoreWhitespace = true
        });

        var meta = new Dictionary<string, (double Weight, int StackSize)>(StringComparer.OrdinalIgnoreCase);
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.NodeType != XmlNodeType.Element) continue;
            var id = xml.GetAttribute("uniquename");
            if (string.IsNullOrWhiteSpace(id)) continue;

            var weightText = xml.GetAttribute("weight");
            var stackText = xml.GetAttribute("maxstacksize");
            if (weightText is null && stackText is null) continue;

            var weight = 0.0;
            if (weightText is not null)
                double.TryParse(weightText, NumberStyles.Float, CultureInfo.InvariantCulture, out weight);

            var stack = 1;
            if (stackText is not null)
                int.TryParse(stackText, NumberStyles.Integer, CultureInfo.InvariantCulture, out stack);
            if (stack < 1) stack = 1;

            meta[id] = (weight, stack);
        }

        if (meta.Count == 0)
        {
            log?.Invoke("El dump de pesos ha arribat buit; es manté l'antic.");
            return 0;
        }

        var saved = await db.SaveItemMetadataAsync(
            meta.Select(kv => (kv.Key, kv.Value.Weight, kv.Value.StackSize)), ct).ConfigureAwait(false);
        if (saved > 0) db.SetSetting("itemMetaSynced", "1");
        log?.Invoke($"Pesos i piles actualitzats: {saved} de {meta.Count} items.");
        return saved;
    }
}
