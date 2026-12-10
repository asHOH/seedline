# Comparison save-size study

Measures storage added by `seedline_comparison` in histories and checkpoints.

## Full-run measurement

Ironclad A7 win at floor 48 (82 offers, 73 checkpoints; [full-run-results.json](full-run-results.json)):

| Save | Without comparison (compact) | With comparison | Added |
|---|---:|---:|---:|
| Final history | 91,831 B | 134,924 B | +43,093 B (+46.93%) |
| Largest checkpoint | 155,033 B | 198,057 B | +43,024 B (+27.75%) |

Compacting Seedline histories saves 21,326 B (13.65%) versus an uncompacted vanilla history (156,250 B).

### Checkpoint inventory history

Re-encoding the 73 inventories added **9,161 B** to final history and largest checkpoint:

| Workload | Extra comparison bytes |
|---|---:|
| Recorded run (11–41 cards) | 9,161 B |
| +200 identical Strikes carried throughout | 9,602 B |
| +200 Strikes alternating first/last upgrade each boundary | 40,646 B |

Repeat via [InventoryArchiveStudy.cs](../../tests/Seedline.Tests/InventoryArchiveStudy.cs) with `SEEDLINE_INVENTORY_ARCHIVE=<archive>` and `dotnet run --project tests/Seedline.Tests -c Release -- -explicit only -showLiveOutput`.

## Fixtures and baseline projections

- **In-engine fixtures:** 8 targeted fixtures (1–21 offers, +1.1–13.0 KiB) in [recorded-results.json](recorded-results.json), verified by [recorded.test.cjs](recorded.test.cjs).
- **Pre-implementation projections:** 21 v0.114.0 histories estimated **26–32 KiB** compact vs. 52–63 KiB pretty-printed per run (retaining 46–67 vs. 24–32 runs under Steam Cloud's 5 MiB / 100-file limit); see [results.json](results.json), [model.cjs](model.cjs), [measure.ps1](measure.ps1), and [model.test.cjs](model.test.cjs).
