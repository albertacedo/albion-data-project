# Usage

## Start

```powershell
cd "C:\Users\alber\OneDrive\Documents\Albert\OpenCode\Albion Data Project\Aplicacio"
.\run.ps1
```

The **Albion Market** window opens and, if the cache is empty, downloads the catalogue
and prices.

The UI and logs are in Catalan (the tool is personal); this documentation is in English.

## The four tabs

| Tab | What you find |
|---|---|
| **Opportunities** | Cross-city buy/sell grid, split into **Flips** and **Bulk** tabs. |
| **Prices** | All products stored in the local database, one row per product/enchantment/quality with city prices aggregated; click a row for the per-city detail. |
| **Local sniffer** | Start/stop the client, connect NATS, watch ingest status. |
| **Settings** | Region, taxes, max investment, max age, minimum ROI, client path, favourites and automatic database cleanup. |

Item icons come from the community render service (`render.albiononline.com`). They are
downloaded only when a row becomes visible (~10–15 KB each) and cached in
`Temp\icons` inside the project; deleting that folder is safe and only costs a
re-download.

The *Oportunitats* tab also has compact persistent selectors for **Compra**, **Venda**,
**Nivell** (`T1`–`T8`), **Encanteri** (`0`–`4`) and **Qualitat** (**Normal**, **Good**,
**Outstanding**, **Excellent**, **Masterpiece**). Choose a route such as
`Martlock → Black Market`, optionally choose one tier, enchantment or quality, and press
**Aplica filtres**. The Black Market can only be used as a sell destination (players cannot
buy there), so it is not offered as a buy city. The level and enchantment are read from the
item ID; no extra columns are needed. The selection is saved in the local SQLite settings
and restored next time.
Quality is still stored as its numeric value `1`–`5` so saved filters and routes stay
compatible.

At the bottom there is a log: every line says what happened (requests, ingests, errors).
If something looks wrong, read that first. If you scroll up to read older lines, new
messages keep appending below without moving your view; scroll back to the bottom to
resume following new lines. The text can be selected and copied as usual.

### Updating prices and favourites

- Every time the app opens, the **favourites** list is requested from the API first, for
  all cities, qualities 1–5 and every enchantment variant found in the catalogue
  (subject to the rate limit described in [Data sources](data-sources.md)).
- *Configuració → Actualització automàtica de l'API* (ticked by default) controls both
  the favourites refresh on app start and the background catalogue explorer (one batch
  of 100 items every 11 minutes). Untick and **Desar** to pause automatic API calls;
  the rest of the app keeps working with local data. Manual refreshes (**Importa
  preferits de l'API**, **Actualitza de l'API** in *Preus*) still work while paused.
  The setting is stored in SQLite.
- **Importa preferits de l'API** in *Local sniffer* requests the favourites again on
  demand.
- There is no "refresh now" button in *Oportunitats*: the opportunity grid is recalculated
  automatically from the local SQLite database whenever the sniffer or NATS stores new
  orders, and when filters/settings change.
- Favourites are configured in *Configuració → Preferits* (one item ID per line) or by
  double-clicking an item's photo in *Preus* or *Oportunitats*. Favourites are stored in
  SQLite and appear at the top of the *Preus* list. Every item photo shows a small **★**
  at its bottom-right corner when the item is a favourite.

### Prices tab (product browser)

*Preus* loads every active price row with stored data from the local database, grouped into
one row per product + enchantment + quality. Each row shows the item icon, item id, name,
tier, enchantment, quality (Normal–Masterpiece), the cities (for example `Thetford +3`), the
buy price range and oldest timestamp, the sell price range and oldest timestamp, weight,
stack size and source; favourites are listed first. The **Filtra** box filters this list
locally by name, id, enchantment, quality, city or tier, and **Actualitza** reloads the list
from the database.

Clicking a row opens a detail panel below the list with that exact product + enchantment +
quality broken down per city, with each city's buy price and date, sell price and date, and
source. Next to **Tancar**, **Actualitza de l'API** asks the API for the selected item in
every main city (including the Black Market) for that quality, merges the result into SQLite
and reloads the list while keeping the detail panel open. The *Actualitzant...* state belongs
only to the item being refreshed; the result or any API rate-limit message (with the reset
time) is shown next to the button. Double-clicking any item photo (in *Preus* or
*Oportunitats*) toggles the item as a favourite.

Because the Black Market is sell-only, it never contributes buy prices or buy timestamps in
*Preus* (its row and per-city detail show `-` in **COMPRA**) and it never appears as a buy
city or saved-route buy city anywhere; it remains available as a sell destination and as a
sell price source.

### Flips and Bulk

The *Oportunitats* tab has two inner tabs:

- **Flips** — expensive items and non-stackable gear (few units; margin per unit matters).
  Columns show net per unit, **VENDA INSTANTÀNIA** (instant-sale ROI), **NET LENT** and
  **VENDA LENTA** (slow/listed sale profit and ROI) and the item's unit weight. Sorted by
  profit per unit.
- **Bulk** — stackable items with a unit buy price of at most 10,000 silver (cheap raw
  materials, consumables…). These only pay off in large stacks and are heavy to haul, so
  the grid adds **PILA** (stack size), **PES/PILA** (weight of a full stack), **NET/PILA**
  and **NET LENT/PILA** (profit of a full stack, instant and slow sale). Sorted by profit
  per stack.

Both tabs share the same filters above them; the tab headers show how many opportunities
each list has.

### Saved routes

The *Oportunitats* tab can remember a whole filter configuration as a named route
(`Thetford → Caerleon`, `Martlock → Black Market, T6`…):

1. Choose exactly one **Compra** city and one **Venda** city, plus any tier, enchantment
   or quality filters.
2. Type a name in **Nom** (or leave it empty to get `Compra → Venda` automatically) and
   press **Desar ruta**.
3. Next time, pick the route in **Ruta desada**: the city pair and the tier/enchantment/
   quality filters are restored and applied immediately. **Esborrar ruta** removes the
   selected route.

Routes are stored in the local `routes` table, so they survive restarts and database
copies.

*Configuració → Esborrar dades antigues de la BD* chooses how often old market data is
removed:

| Option | Effect |
|---|---|
| **Mai** (default) | Keep everything. |
| **Cada dia** | Every day, delete prices and orders older than 24 h. |
| **Cada 7 dies** | Every 7 days, delete prices and orders older than 7 days. |
| **Cada 30 dies** | Every 30 days, delete prices and orders older than 30 days. |

Cleanup runs at startup, during the background catalogue loop and right after saving the
setting (when due). It removes old rows from `prices` and `orders` and runs `VACUUM` to
shrink `market.db`; the item catalogue and all settings are kept.

## Reading an opportunity

```
ITEM      BUY AT        PAY      SELL AT         INSTANT    NET      VENDA INST.   NET LENT   VENDA LENTA   AGE
T8_BAG    Thetford      240,000  Black Market    293,016    41,295   17.2%         87,240     36.4%         6h
```

- **BUY AT / PAY**: the city where you buy and the price (`sell_price_min`).
- **SELL AT**: the city where you sell.
- **INSTANT**: the price you get immediately (`buy_price_max`).
- **NET**: profit after market tax when selling instantly.
- **VENDA INSTANTÀNIA**: return on investment of the instant sale (`NET / PAY`, in %).
- **NET LENT**: profit if you place your own sell order just below the cheapest existing
  sell order in that city; this includes the sell-order setup fee and may take a while to
  fill.
- **VENDA LENTA**: return on investment of the slow/listed sale
  (`NET LENT / PAY`, in %).
- **EDAT C/V**: age of the buy price and of the sell price, in that order (`5h / 10h`).

**Incloure vendes lentes** controls whether rows that only reach the minimum ROI through
a slow/listed sale are shown. When unchecked, only opportunities that are profitable (and
above the minimum ROI) through an immediate sale remain; the slow-sale columns are still
calculated for those rows because the numbers come from the same price snapshot.

If `NET` is negative but `NET LENT` is positive, the opportunity is **not immediate**: you
need a buyer to show up. A slow sale means undercutting the cheapest existing sell order in
the destination city.

### Age filters

The toolbar has three age filters:

| Filter | Meaning |
|---|---|
| **Antiguitat màx.** | General limit: both the buy and the sell price must be at most this old. |
| **Antig. compra** | Optional extra limit for the buy price only. Empty = no extra limit. |
| **Antig. venda** | Optional extra limit for the sell price only. Empty = no extra limit. |

The per-city limits can only make the general limit stricter. For example, with general
48 h, **Compra** 6 h and **Venda** empty, a `5h / 10h` opportunity is accepted (buy side
is fresh enough), while a `8h / 10h` one is dropped. Values are saved in SQLite like the
other filters.

## Recommended routine

1. **Open the app**. By default it starts the local client in the background (no window)
   and connects to NATS on its own (*Configuració* → auto-start checkbox).
2. **Play**: open the market for the items you care about. The sniffer POSTs the orders
   and the grid in *Local sniffer* refreshes.
3. If you unticked auto-start, press **Start client** and/or **Connect NATS** in the
   *Local sniffer* tab.
4. When you want a full snapshot, **refresh the API** (carefully: see
   [Data sources](data-sources.md)).

The app also runs a slow background catalogue exploration: every 11 minutes it asks the
API for the next 100 catalogue items and stores their prices. This is independent of the
favourites list and continues from its saved position after restarting the app. Untick
*Configuració → Actualització automàtica de l'API* to pause it (and the favourites query
on app start); manual API refreshes are still available.


## Configure taxes correctly

- **Premium**: 4 % fee. **Without**: 8 %.
- **Setup fee** for sell orders: 2.5 %.

Wrong values mean wrong margins. They change with patches: review them.

## Filters worth tuning

| Filter | Why |
|---|---|
| **Max age** | Drops stale prices (default 48 h). Lower it for safety. |
| **Minimum ROI** | Hides irrelevant margin noise. |
| **Max investment** | Avoids proposing purchases you cannot afford. |
| **Incloure vendes lentes** | Also shows sales that require waiting. |

## CLI (quick checks)

```powershell
cd "…\Albion Data Project\Aplicacio"
dotnet run --project src\AlbionMarket.Cli -- flips
dotnet run --project src\AlbionMarket.Cli -- flips T4_BAG T5_BAG
dotnet run --project src\AlbionMarket.Cli -- show T8_BAG
dotnet run --project src\AlbionMarket.Cli -- fetch
dotnet run --project src\AlbionMarket.Cli -- serve     # ingest without the UI
dotnet run --project src\AlbionMarket.Cli -- nats
dotnet run --project src\AlbionMarket.Cli -- items bag
```

`serve` is the best way to verify the sniffer is sending data: it prints every order to
the console. `flips` and `show` print two sections: **FLIPS** (per unit) and **BULK** (per
full stack).
