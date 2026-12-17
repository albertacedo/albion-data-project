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
| **Prices** | One item across all cities, with the four figures and their dates. |
| **Local sniffer** | Start/stop the client, connect NATS, watch ingest status. |
| **Settings** | Region, taxes, max investment, max age, minimum ROI, client path, watchlist and automatic database cleanup. |

Item icons come from the community render service (`render.albiononline.com`). They are
downloaded only when a row becomes visible (~10–15 KB each) and cached in
`Temp\icons` inside the project; deleting that folder is safe and only costs a
re-download.

The *Oportunitats* tab also has compact persistent selectors for **Compra**, **Venda**,
**Nivell**, **Encanteri** and **Qualitat**. Choose a route such as
`Martlock → Black Market`, optionally choose one tier, enchantment or quality, and press
**Aplica filtres**. The level and enchantment are read from the item ID; no extra columns
are needed. The selection is saved in the local SQLite settings and restored next time.

At the bottom there is a log: every line says what happened (requests, ingests, errors).
If something looks wrong, read that first.

### Flips and Bulk

The *Oportunitats* tab has two inner tabs:

- **Flips** — expensive items and non-stackable gear (few units; margin per unit matters).
  Columns show net per unit, ROI, listed net and the item's unit weight. Sorted by profit
  per unit.
- **Bulk** — stackable items with a unit buy price of at most 10,000 silver (cheap raw
  materials, consumables…). These only pay off in large stacks and are heavy to haul, so
  the grid adds **PILA** (stack size), **PES/PILA** (weight of a full stack), **NET/PILA**
  and **NET LIST/PILA** (profit of a full stack, instant and listed). Sorted by profit per
  stack.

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
ITEM      BUY AT        PAY      SELL AT         INSTANT    NET      ROI   NET LIST   ROI L   AGE
T8_BAG    Thetford      240,000  Black Market    293,016    41,295   17.2% 87,240     36.4%   6h
```

- **BUY AT / PAY**: the city where you buy and the price (`sell_price_min`).
- **SELL AT**: the city where you sell.
- **INSTANT**: the price you get immediately (`buy_price_max`).
- **NET**: profit after taxes when selling instantly.
- **NET LIST**: profit if you place your own sell order (may take a while to sell).
- **EDAT C/V**: age of the buy price and of the sell price, in that order (`5h / 10h`).

If `NET` is negative but `NET LIST` is positive, the opportunity is **not immediate**: you
need a buyer to show up.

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
watchlist and continues from its saved position after restarting the app.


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
| **Listed only** | Also shows sales that require waiting. |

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
