# Comparison save-size study

Measures storage growth from `seedline_comparison` in run histories and checkpoints.

## Full-run measurement

SpireAdvisor won an Ironclad A7 run at floor 48, recording 82 offers. All 73 checkpoints and the final history passed structural checks ([measured results](full-run-results.json)).

| Save | Without comparison (compact) | With comparison | Added |
|---|---:|---:|---:|
| Final history | 91,831 B | 134,924 B | 43,093 B (+46.93%) |
| Largest checkpoint | 155,033 B | 198,057 B | 43,024 B (+27.75%) |

Compacting Seedline histories saves 21,326 B (13.65%) versus an uncompacted history without comparison (156,250 B). This is one run, not an upper bound.

### Checkpoint deck and relic history

Re-encoding the 73 inventories added **9,161 B** to both the final history (134,924 → 144,085 B) and largest checkpoint (198,057 → 207,218 B), with every decoded inventory matching its comparison projection.

| Inventory workload | Extra bytes (history / largest checkpoint) |
|---|---:|
| Recorded run (11–41 cards) | 9,161 B |
| +200 identical Strikes carried throughout | 9,602 B |
| +200 Strikes alternating first/last upgrade each boundary | 40,646 B |

Synthetic cases measure the comparison field only; separated changes include intervening unchanged references in the edit. To repeat the [archive study](../../tests/Seedline.Tests/InventoryArchiveStudy.cs), set `SEEDLINE_INVENTORY_ARCHIVE` to the archive directory and run `dotnet run --project tests/Seedline.Tests -c Release -- -explicit only -showLiveOutput`.

## Recorder fixtures

In-engine fixtures measure actual recorder output including the JSON field ([results](recorded-results.json), [checks](recorded.test.cjs)).

| Fixture | Offers | Added history bytes | Added checkpoint bytes |
|---|---:|---:|---:|
| Rewards, shop, transformations, grid and chest | 21 | 12,986 | 12,917 |
| Wongos bargain bin | 2 | 1,535 | 1,466 |
| Wongos featured item | 2 | 1,519 | 1,450 |
| Wongos mystery box | 2 | 1,568 | 1,499 |
| Wongos leave | 1 | 1,104 | 1,035 |
| Fake Merchant purchase and reloaded loot | 2 | 1,838 | 1,769 |
| Ancient with Sea Glass | 1 | 1,430 | 1,361 |
| Relic Trader | 1 | 1,349 | 1,280 |

## Pre-implementation projections

Earlier projections across 21 v0.114.0 histories estimated **26–32 KiB** compact (52–63 KiB pretty-printed) per run, motivating history compaction under vanilla's **5 MiB / 100-file** Steam Cloud limit (46–67 compacted runs vs. 24–32 pretty-printed). [Results](results.json), [model](model.cjs), [serializer](measure.ps1), and [tests](model.test.cjs) retain the baseline evidence.
