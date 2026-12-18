# Changelog

Chronological log of decisions and verifications. Enough to pick the thread back up from
anywhere without reading the code.

## 2026-12-18 — Session 7: API pause switch, navigable log and sniffer price overflow

- **On-demand API refresh in *Preus***: the detail panel next to **Tancar** now has
  **Actualitza de l'API**, which requests the selected item and quality for every main
  city (including the Black Market), merges the result into SQLite and reloads the list
  while keeping the detail panel open. The *Actualitzant...* state is per item and
  restores even on failure. `AlbionApiClient.GetPricesAsync` accepts
  `failFastOnRateLimit`; when AODP returns 429, the refresh returns immediately with
  `LastError` carrying the `ratelimit-reset` local time instead of waiting through the
  rate-limit window. Single-item refreshes use their own gate so they do not queue behind
  the catalogue explorer.
- **Automatic API updates switch**: *Configuració → Actualització automàtica de l'API*
  (`apiAutoRefresh`, on by default) controls the favourites query on app start and the
  11-minute catalogue explorer. Unticking and saving pauses automatic API calls while the
  app stays fully usable with local data; manual refreshes still work. The explorer fails
  fast on 429 and leaves its cursor untouched when a batch is throttled.
- **Navigable log console**: the log keeps the user's viewport fixed when scrolled up
  while new lines append below; reaching the bottom again resumes auto-follow. Selection
  and copying still work.
- **`UnitPriceSilver` overflow fixed**: raw auction prices are in 1/10,000 silver and
  exceed `Int32` for items above ~214,748 silver. `MarketOrder.Price` is now `long`
  (accepting numbers sent as strings too) and is divided by 10,000 before storage;
  aggregate price fields clamp safely back to `int`. This fixes
  `The JSON value could not be converted to System.Int32. Path: $.Orders[0].UnitPriceSilver`.

Verification:

- `dotnet build` (Debug): 0 warnings, 0 errors; app relaunched and window opened.
- Temporary parser check: `83000000000` and `"83000000000"` both parse and normalise to
  `8,300,000` silver.
- Docs updated (`usage`, `status`); MkDocs validation runs in `scripts/session-end`.

## 2026-12-18 — Session 6: Preus browser, favourites and Black Market sell-only

- **Preus is database-only**: the tab no longer calls the API or offers a refresh action;
  it loads active price rows from `market.db` via `GetPricesAsync(onlyActive: true)`.
  Rows are aggregated into one row per product + enchantment + quality, showing all cities,
  the buy/sell price range (for example `3,000–7,000`) and the oldest timestamp. Clicking a
  row opens a per-city detail panel below the list. The filter searches locally by name,
  ID, enchantment, quality, city or tier.
- **Fixed row-click opening**: `MainTabs_SelectionChanged` was reacting to the
  `SelectionChanged` bubbling from the `DataGrid`, reloading the list and closing the
  detail panel immediately. It now only reacts when a `TabItem` actually changes.
- **Preferits (favourites)**: the `watchlist` setting is migrated to `favorites`; on app
  start the favourites are requested first from the API for all main cities, qualities 1–5
  and every enchantment variant found in the catalogue, and **Importa preferits de l'API**
  refreshes them on demand. Favourites sort first in *Preus*. Every item photo shows a **★**
  overlay at its bottom-right corner, and double-clicking the photo toggles the favourite
  in *Preus*, *Oportunitats* (Flips and Bulk) and the detail panel, persisted in SQLite.
- **UI polish**: quality names are Normal / Good / Outstanding / Excellent / Masterpiece,
  labels read **VENDA INSTANTÀNIA** / **VENDA LENTA**, the listed-sale calculation in
  `FlipAnalyzer` was fixed, and the misleading **Actualitza ara** button was removed.
- **Black Market is sell-only**: in-game players cannot buy at the Black Market, even
  though the feed contains player sell orders (`offer`) there. Added
  `Locations.CanBuyIn`/`Locations.BlackMarket`; `FlipAnalyzer` never picks it as a buy
  city, the buy-city filter no longer offers it, stale buy filters and saved routes with it
  are cleaned up, and *Preus* excludes it from buy prices/timestamps (detail shows `-` in
  **COMPRA**). It remains available as a sell destination and sell price source.

Verification:

- `dotnet build` for the WPF app and CLI: 0 warnings, 0 errors.
- Local `market.db` check confirmed Black Market has both `sell_price_min` (1,111 rows)
  and `buy_price_max` (3,385 rows), and raw orders include `offer` and `request` types;
  the engine and UI now enforce its sell-only role.
- User confirmed the redesigned *Preus* detail panel and star placement in the app.

## 2026-12-17 — Session 5: flips/bulk, per-side ages, cleanup and routes

- **Flips vs bulk split**: `items` now stores `weight` and `stack_size` from ao-bin-dumps
  `items.xml` (streaming XML, fetched once and tracked by `itemMetaSynced`; older
  databases get the columns on startup). `FlipAnalyzer` classifies stackable items with a
  unit buy price ≤ 10,000 silver as **bulk** and ranks them by profit per full stack;
  everything else is a **flip**, ranked by profit per unit. The UI has separate **Flips**
  and **Bulk** tabs, and the CLI prints both sections.
- **Per-city age filters**: the general max age remains, and optional **Antig. compra** /
  **Antig. venda** limits can tighten each side independently (empty = no extra limit).
  The grids now show `EDAT C/V` (buy/sell age separately) instead of only the worst age.
  Values persist as `maxBuyAge` / `maxSellAge`.
- **Configurable database cleanup**: *Configuració → Esborrar dades antigues de la BD*
  offers `Mai` (default, keeps the previous decision to retain data), `Cada dia`,
  `Cada 7 dies` and `Cada 30 dies`. When due, old rows are removed from `prices` and
  `orders` and `VACUUM` runs; `items` and `settings` are never touched. The cadence and
  the retention window are the same value, stored as `cleanupDays` plus
  `lastCleanupUtc`.
- **Named city-pair routes**: a new `routes` table stores a name, one buy city, one sell
  city and the tier/enchantment/quality selection. The *Oportunitats* route bar can save,
  reload and delete them; reloading applies the filters immediately.

Verification:

- `dotnet build`: 0 warnings, 0 errors (WPF XAML included).
- Synthetic `FlipAnalyzer` tests: `T4_WOOD` becomes bulk with 509.49 kg per stack;
  non-stackable `T4_BAG` and a 20,000-silver stackable artefact stay flips; buy 5 h / sell
  10 h data is accepted with a 6 h buy limit and rejected with 4 h, an 8 h sell limit or
  an 8 h general limit.
- Temporary database test: purge removes old prices/orders, keeps `items`; route save,
  overwrite and delete work.
- Real database metadata sync: 4,733 catalogue items received weight/stack metadata
  (11,146 names in total); the remaining ao-bin-dumps entries are quest items filtered
  out by the catalogue importer.
- The WPF window was not relaunched because an `albiondata-client` process was already
  running; the build compiled the new XAML and event handlers.

## 2026-11-03 — Session 4: catalogue exploration, filters and icons

- Added a background catalogue explorer: every 11 minutes it fetches the next 100 items
  from the 11,132-item catalogue, all eight cities and qualities 1–5, with a persistent
  SQLite cursor. The watchlist refresh remains separate.
- Added item icons to the opportunity and price grids, with a project-local `Temp\icons`
  cache and 60 px display size.
- Added compact multi-select dark filters for buy/sell cities, tier, enchantment and
  quality; selections are saved in SQLite. Added the visible count of distinct items with
  market prices in Settings.
- Kept market data indefinitely by user decision; the proposed automatic seven-day
  deletion was removed before closing the session.

Verification: `dotnet build` completed with 0 warnings and 0 errors; the WPF app started
successfully after the multi-select control fix and was closed cleanly.

## 2026-11-02 — Session 3: end-to-end test, headless client, price unit fix

### Full test

| Item | Result |
|---|---|
| Build | 0 warnings, 0 errors |
| App start | 8,191 prices and 19,314 orders loaded from `market.db` |
| `GET /health` | 200 |
| Synthetic `POST /marketorders.ingest` | 200, row in `orders` (`source=sniffer`) and aggregate in `prices` |
| NATS | 547 messages in ~40 s, all written |
| Real sniffer capture | 217 orders (Bridgewatch) while browsing the in-game market |
| UI | Opportunities, Prices, Local sniffer and Settings tabs load and refresh |

Two things broke during the test and were fixed on the spot:

- The app could not bind port 5099 because the CLI (`nats`) was already listening.
  **Rule**: never run the CLI and the app at the same time.
- `ORDERS IN DB` always showed 0 (`DbOrdersText` was never assigned). It is now
  refreshed every 5 s.

### Headless client and auto-start

- Fork: new `-nogui` flag (`client/config.go`, `albiondata-client.go`). It skips Wails
  entirely — no dashboard, no tray, no console — and runs capture on the main goroutine.
  Commit `6453e74`, pushed to `albertacedo/albiondata-client` (`master`). Rebuilt binary:
  18 MB (with `-s -w`).
- App: `StartLocalClient` now runs `albiondata-client.exe -i … -nogui`, as a child
  process (closing the app stops it, verified).
- App: new `autoStart` setting (**on** by default). On launch it starts the client and
  subscribes to NATS; checkbox in *Configuració*.
- App: if the binary exits within 5 s the log warns that the path may not point at the
  fork.

### Sniffer prices were 10,000x too high

First real capture showed absurd values (`T6_BAG` at 420,000,000, `T6_RUNE` at 1,430,000).

- **Cause**: the game sends `UnitPriceSilver` in its internal unit, **1/10,000 silver**.
  The public AODP ingest normalises it (that is why NATS and the API arrive in silver),
  but the local endpoint received the raw client JSON.
- **Fix**: `MarketService.OnIngestAsync` divides sniffer prices by 10,000. NATS and the
  API are untouched.
- **Verification**: raw 1,234,567,890 → stored as 123,456. Cross-check with other cities:
  `T4_WOOD` 770,000 → 77 (Fort Sterling 90, Lymhurst 86); `T4_RUNE` 120,000 → 10
  (Thetford 6); `T4_SOUL` 1,040,000 → 104 (Thetford 103); `T6_BAG` 420,000,000 → 42,000
  (Thetford 40,952).
- **Repair**: 217 sniffer orders normalised in place and 53 Bridgewatch aggregates
  recomputed from the orders table.
- Documented in [Data sources](data-sources.md); any `file://` importer must divide too.

### Docs

- `handover.md`: new page for continuing on another PC (what is not in Git, rebuild
  steps, `settings` table, traps, data snapshot). Linked from `AGENTS.md`, `index.md`
  and the nav.
- `client.md`: `-nogui`, auto-start, new build size.
- `data-sources.md`: the 1/10,000 unit and the `-nogui` invocation.
- `usage.md`: the routine now starts with "open the app, it does the rest".
- `.gitignore`: `albiondata-client.log*`.

## 2026-11-02 — Session 2: documentation in English, session protocol

- All documentation translated to English and renamed to English slugs
  (`architecture`, `installation`, `data-sources`, `database`, `client`, `usage`,
  `roadmap`, `changelog`, `status`).
- Added `AGENTS.md` at the project root describing the **session protocol**: report open
  tasks at the start, keep `docs/status.md` current, log the session and run
  `scripts/session-end.ps1` at the end.
- Added `scripts/session-end.ps1`: validates the docs build, commits and pushes.
- `README.md` files translated as well. The app UI and logs stay in Catalan.

## 2026-11-02 — Session 1: build, relocation, GitHub

### Initial decisions

- **Stack**: C# + .NET 10 + WPF + SQLite. Chosen by the user over web or Python
  alternatives.
- **Scope**: phases 0 to 3 — API, opportunity engine, UI and real time (NATS) — plus the
  sniffer fork.
- **Sniffer integration**: the Photon decoder is not rewritten. The official client runs
  with `-i http://localhost:5099` and the app listens through its own `IngestServer`.
- **Language**: UI, logs and (initially) docs in Catalan.

### Build and verification

| Item | Result |
|---|---|
| Prices from the API | 439 rows (later 440) |
| Opportunities found | 46 real ones |
| Example | `T8_BAG` Thetford 240,000 → Black Market 293,016 (+41,295; 17.2 %) |
| `POST /marketorders.ingest` | HTTP 200 |
| NATS | 107 real messages |

### Lessons

- **Europe rate limit**: `ratelimit-limit: 1`, window aligned to `:00/:10/:20`. The app
  waits for `ratelimit-reset` and shows cache. Refreshing in a loop is not an option.
- **NATS is not a batch**: `marketorders.deduped` sends **one order per message** and a
  **numeric** `LocationId`. A flexible converter was needed.
- **Hideouts**: stored in `orders` but excluded from calculations; only the 8 cities
  count.

### Relocation to `Documents\Albert\Albion Data Client`

The user asked to separate application, client and database:

```
Albion Data Client\
├── Aplicacio\
├── Client\
└── Dades\market.db
```

`AppPaths.cs` was added so no path is scattered through the code.

### Go and the fork build

- **Go 1.27.3** installed from the official zip into `%LOCALAPPDATA%\Programs\go`
  (no admin) and added to the user PATH.
- **gcc 16.2 + make 4.4.1** via *w64devkit* in `%LOCALAPPDATA%\Programs\w64devkit`:
  required because `gopacket/pcap` uses cgo and links against `wpcap.dll`.
- Frontend: `npm ci` + `vite build`.
- Binary: `go build` with `CGO_ENABLED=1`, `CGO_CFLAGS` and `CGO_LDFLAGS` pointing at
  `thirdparty/WpdPack`. Result: a 24.5 MB `albiondata-client.exe`.

!!! note "Obstacle"
    `npm` would not run: PowerShell has script execution disabled (`npm.ps1`). Fix: call
    it through `cmd /c "npm …"`.

### Relocation to `OpenCode\Albion Data Project`

The user moved everything to `Documents\Albert\OpenCode\Albion Data Project`.
`AppPaths` and the README were updated; no other code changed because everything goes
through `AppPaths`.

### Database merge

There were two databases: the new one (440 prices) and the old one (8,133 prices and
18,710 orders, still growing while the project was being moved). The large one wins:

- `Dades\market.db` → 8,133 prices, 18,710 orders, 11,132 items (7.9 MB).
- Copy of the small one at `Dades\backup\market-440-files-2026-11-02.db`.

### Removing the old official client

`Albion Data Client` was installed in `C:\Program Files`. We:

1. stopped the `albiondata-client` process (PID 28216),
2. deleted `C:\Program Files\Albion Data Client`,
3. removed the **Albion Data Client** scheduled task,
4. removed the uninstall entry from `HKLM\SOFTWARE\WOW6432Node\…\Uninstall`.

All with UAC elevation. Only `%APPDATA%\albiondata-client\window.json` is left (window
position, regenerated by itself).

### Documentation and GitHub

- MkDocs Material site with the pages you are reading, deployed automatically to GitHub
  Pages.
- Repository `albertacedo/albion-data-project` (public) containing `Aplicacio/` and
  `docs/`.
- The fork lives in its own repository and is linked as a **submodule** at `Client/`.

## How to resume

1. Clone with submodules:
   ```powershell
   git clone --recurse-submodules https://github.com/albertacedo/albion-data-project.git
   ```
2. Follow [Installation](installation.md).
3. `dotnet build` and `.\run.ps1`.

The database is not in the repository: it is rebuilt from the API and the sniffer.
