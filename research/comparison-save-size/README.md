# Comparison save-size study

For storage across visits, see [floor checkpoint archives](checkpoint-archives.md). The measurements below concern individual saves.

## Full-run measurement

One [Ironclad A7 win](full-run-results.json) on v0.114.0 reached floor 48 with 82 offers and 73 checkpoints. These sizes use compact JSON before inventory tracking.

| Save | Without comparison | With comparison | Added |
|---|---:|---:|---:|
| Final history | 91,831 B | 134,924 B | +43,093 B (+46.93%) |
| Largest checkpoint | 155,033 B | 198,057 B | +43,024 B (+27.75%) |

In vanilla formatting without comparison, the same history took 156,250 B. Compact JSON with comparison saved 21,326 B (13.65%).

### Checkpoint inventory history

For the recorded deck, adding all 73 inventories increased the final history and largest checkpoint equally.

| Workload | Extra comparison bytes |
|---|---:|
| Recorded run (11–41 cards) | 9,161 B |
| +200 identical Strikes carried throughout | 9,602 B |
| +200 Strikes alternating first/last upgrade each boundary | 40,646 B |

The original archive is not in Git. To [measure another run](../../tests/Seedline.Tests/InventoryArchiveStudy.cs), use an extracted directory containing exactly one `.run` file anywhere under it and `checkpoints/*.json` named to sort in play order. Run from the repository root with the [test prerequisites](../../docs/development.md#build-validate-and-deploy).

```powershell
$env:STS2_GAME_DIR = '<game directory>'
$env:SEEDLINE_INVENTORY_ARCHIVE = '<full-run directory>'
dotnet run --project tests/Seedline.Tests -c Release -- -explicit only -showLiveOutput
```

## Supporting data

- [Eight in-engine fixtures](recorded-results.json) added 1.1–12.7 KiB per history ([checks](recorded.test.cjs)).
- [Pre-implementation projections](results.json) · [model](model.cjs) · [measurements](measure.ps1) · [tests](model.test.cjs)
