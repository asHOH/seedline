# Comparison save-size study

## Full-run measurement

SpireAdvisor won an Ironclad A7 run at floor 48, recording 82 offers. All 73 checkpoints and the final history passed structural checks. [Measured results](full-run-results.json).

| Save | Without comparison, compact | With comparison | Added |
|---|---:|---:|---:|
| Final history | 91,831 B | 134,924 B | 43,093 B (+46.93%) |
| Largest checkpoint | 155,033 B | 198,057 B | 43,024 B (+27.75%) |

The 42.1 KiB history addition exceeds the projection below. Compaction nevertheless saves 21,326 B (13.65%) against the equivalent old-format history without comparison (156,250 B). This is one run, not an upper bound.

### Checkpoint deck and relic history

Re-encoding the 73 inventories above added **9,161 B** to the final history (134,924 → 144,085 B) and the largest checkpoint (198,057 → 207,218 B). Every decoded inventory matched its ordered comparison projection.

| Inventory workload | Extra inventory-history bytes in final history / largest checkpoint |
|---|---:|
| Recorded run, 11–41 cards | 9,161 B |
| 200 additional identical Strikes carried throughout | 9,602 B |
| Same 200, alternating the first and last extra card's upgrade at every boundary | 40,646 B |

The synthetic cases measure only the comparison field, excluding the extra cards' ordinary save data. Separated changes include the intervening unchanged references in the edit. To repeat the [optional archive study](../Seedline.Tests/InventoryArchiveStudy.cs), set `SEEDLINE_INVENTORY_ARCHIVE` to the full-run archive containing the numbered `checkpoints` directory and its final history. Run `dotnet run --project tests/Seedline.Tests -c Release -- -explicit only -showLiveOutput` with the normal build environment.

## Earlier projections

Candidate records added **52–63 KiB per full-run history (+36–66%)**. Vanilla's **5 MiB / 100-file cloud limit** reduces homogeneous-workload retention from **33–53 to 24–32 runs**, without deleting local files.

Compact JSON with identical fields reduces added data to **26–32 KiB**. Compacting whole histories would retain **46–67 runs** in these workloads.

Projections use 21 v0.114.0 histories, including three modded full runs. Boundaries, addresses and coordinates were modeled. [Results](results.json), [model](model.cjs), [serializer](measure.ps1) and [tests](model.test.cjs) retain evidence.

## Recorder fixtures

In-engine fixtures measure actual recorder output, not complete-run growth. Added bytes include the JSON field. [Recorded results](recorded-results.json) and [checks](recorded.test.cjs).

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
