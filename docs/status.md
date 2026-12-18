# Status

_Last updated: **2026-12-18** (session 7)_

This page is the single source of truth for **what is pending**. It is read at the start
of every work session and updated at the end — see `AGENTS.md`.

## Open tasks

### Next up

- [ ] **History and liquidity** — store `stats/history`, chart volume and 7/30-day
      average, flag low-volume items as "no market".
- [ ] **`file://` end-to-end** — real capture, importer into `market.db`, compare with
      HTTP ingest. Remember: those payloads carry prices in 1/10,000 silver.
- [ ] **Partial sniffer batches** — a capture that only sees part of the market list
      (page not scrolled, filtered by quality) can raise a city's minimum sell price
      until the API or NATS refreshes it. Decide whether to trust sniffer aggregates
      only for items seen in a "complete" batch, or to keep them apart.

### Later

- [ ] **Weight and transport** — item weight is now stored in `items`; use it to compare
      margin against mount capacity on a route.
- [ ] **Alerts** — desktop notification when a watchlist item beats a target ROI.
- [ ] **Gold tab** — `stats/gold` plus history.
- [ ] **Daily dumps import** — `albion-online-data.com/database/` to fill history without
      spending API requests.
- [ ] **Quality of life** — CSV export, persistent filter profiles, dark theme, unit tests
      for `FlipAnalyzer` and `MarketDatabase`.
- [ ] **Packaging** — self-contained `dotnet publish` and a small installer.

### Housekeeping

- [ ] **`Aplicacio/README.md`** — it duplicates part of this site; consider trimming it to
      a pointer.
- [ ] **Fork upstream sync** — `Client/` tracks `ao-data/albiondata-client`; review
      upstream now and then and rebase the `file://` and `-nogui` commits. Last check
      (2026-11-02): 0 commits behind.

## Done

- [x] .NET core, API client, opportunity engine, WPF UI and CLI.
- [x] Local ingest server on port 5099.
- [x] NATS client with one-order-per-message and numeric `LocationId`.
- [x] Fork of `albiondata-client` with `file://` uploader, compiled with cgo.
- [x] Go 1.27.3 + mingw-w64 installed per-user.
- [x] Project relocated to `Documents\Albert\OpenCode\Albion Data Project`.
- [x] Databases merged (8,133 prices / 18,710 orders).
- [x] Old official client removed from the machine.
- [x] MkDocs site published at <https://albertacedo.github.io/albion-data-project/>.
- [x] Repositories created and pushed (project + fork submodule).
- [x] Documentation translated to English.
- [x] Session protocol (`AGENTS.md` + `scripts/session-end.ps1`).
- [x] Full end-to-end test: build, `/health`, synthetic ingest, NATS (547 messages in
      40 s) and real sniffer capture (217 orders from Bridgewatch).
- [x] Headless client `-nogui` in the fork; the app starts it (plus NATS) on launch,
      by default, with a checkbox in *Configuració*.
- [x] Sniffer prices normalised (`/10,000`); existing rows repaired.
- [x] *Orders in DB* counter, which always showed 0.
- [x] Npcap 1.10.6 confirmed working on this machine (wpcap.dll, device
      `\Device\NPF_{DE900BB9-5F2F-4C6B-8572-76EA35DE1A7C}`).
- [x] Handover page for moving machines: [`docs/handover.md`](handover.md) (what is not
      in Git, rebuild steps, settings, traps, data snapshot).
- [x] Dark `ComboBox` template: the *Configuració → Servidor* drop-down was white with
      light text (invisible). Now dark, like the rest of the window.
- [x] *Preus* tab shows the item quality (`Q`); 8 cities × 5 qualities looked like
      duplicated rows. The header also stops saying "dades en caché" after a successful
      on-demand query (`QueryItemAsync` now updates `LastRefreshUtc`).
- [x] Item icons in the *Oportunitats* and *Preus* grids
      (`render.albiononline.com/v1/item/{id}?quality={q}&size=96`), loaded only for
      visible rows, 4 downloads at a time, cached in memory and under
      `Temp\icons` inside the project (~10–15 KB per icon). Transient service failures
      retry after two minutes. Icons are displayed at 60 px.
- [x] Compact opportunity selectors for buy city, sell city, item tier (`T4`–`T8`),
      enchantment (`0`–`4`) and quality (`1`–`5`), saved in SQLite.
- [x] API watchlist refresh requests all qualities 1–5 instead of only quality 1, so
      enchanted and quality variants are available for route filters.
- [x] Background catalogue explorer: every 11 minutes it requests the next 100 catalogue
      items (all 8 cities and qualities 1–5), stores the cursor in SQLite and wraps around
      after the 11,132-item catalogue. The watchlist refresh remains available separately.
- [x] Route filters use compact multi-select drop-downs for cities, tiers, enchantments and
      qualities instead of separate checkboxes or comma-separated text.
- [x] Flips vs bulk split: item weight and stack size downloaded from ao-bin-dumps
      `items.xml` into the `items` table; opportunities split into separate **Flips** and
      **Bulk** tabs (bulk = stackable and unit price ≤ 10,000 silver), with stack size,
      stack weight and profit per full stack, ranked by stack profit. CLI prints both
      sections.
- [x] Configurable database cleanup: *Configuració → Esborrar dades antigues de la BD*
      (`Mai`, `Cada dia`, `Cada 7 dies`, `Cada 30 dies`) purges old prices/orders on that
      cadence and runs `VACUUM`, keeping catalogue and settings.
- [x] Per-city age filters in *Oportunitats*: optional **Antig. compra** and
      **Antig. venda** limits on top of the general max age, saved in SQLite; the grid
      shows `EDAT C/V` (buy/sell side separately) instead of only the worst age.
- [x] Named city-pair routes: save one buy city + one sell city (plus tier/enchantment/
      quality filters) under a name in the `routes` table, reload them from
      *Oportunitats* and delete them.
- [x] *Preus* redesign: local-database-only product browser (no API calls), one row per
      product + enchantment + quality with cities, price ranges and oldest timestamps
      aggregated; clicking a row opens a per-city detail panel below the list; fixed the
      row-click bug caused by bubbling `SelectionChanged`. Local filter by name, ID,
      enchantment, quality, city or tier.
- [x] *Preferits* (favourites): renamed from watchlist with automatic migration; refreshed
      from the API on every app start (and manually via **Importa preferits de l'API**) for
      all main cities, qualities 1–5 and catalogue enchantment variants; star overlay at
      the bottom-right of every item photo; double-click photo toggles favourite in
      *Preus*, *Oportunitats* (Flips and Bulk) and the detail panel; favourites sort first.
- [x] UI polish in *Oportunitats* and *Preus*: quality names Normal–Masterpiece, clearer
      **VENDA INSTANTÀNIA** / **VENDA LENTA** labels, fixed listed-sale calculation, removed
      the misleading **Actualitza ara** button.
- [x] Black Market is sell-only everywhere: excluded from buy opportunities, the buy-city
      filter, saved-route buy cities and *Preus* buy prices/timestamps; remains a sell
      destination and sell price source. Docs updated (`usage`, `data-sources`, `database`,
      `handover`).
- [x] On-demand API refresh for the selected *Preus* row: **Actualitza de l'API** next to
      **Tancar** requests the selected item and quality for every main city, merges it into
      the database and reloads the list keeping the detail panel open. The *Actualitzant...*
      state is tracked per item, and API rate limits fail fast with the reset time shown next
      to the button.
- [x] *Configuració → Actualització automàtica de l'API* checkbox: pauses the favourites
      refresh on app start and the 11-minute catalogue explorer without blocking local use
      or manual API refresh buttons; stored in SQLite (`apiAutoRefresh`). Explorer now fails
      fast on rate limits and does not advance its cursor when a batch is throttled.
- [x] Log console is navigable: when scrolled up, incoming lines no longer drag the view to
      the bottom; auto-follow resumes when scrolled back to the end.
- [x] `UnitPriceSilver` parsed as `long` (with reading from string allowed): raw game prices
      in 1/10,000 silver overflow `Int32` for items over ~214,748 silver, which produced
      `The JSON value could not be converted to System.Int32. Path: $.Orders[0].UnitPriceSilver`.

## How to update this page

- When a task is finished, move it from **Open tasks** to **Done** with a short note.
- When a new idea appears, add it under the right heading (not in the roadmap only).
- Bump the _Last updated_ line.
- `docs/roadmap.md` explains the longer-term ideas; this page tracks the actionable
  state.
