# Analyze a Seedline report

Use the analyzer to investigate a [reported difference](../../docs/history-comparison.md#reporting-a-difference) without launching the game. It reads diagnostic ZIPs locally without extracting them. Use the SDK specified in [global.json](../../global.json) and run from the repository root.

## Choose the pair and floors

A **comparison ZIP** already identifies the two runs in display order. Each side uses its pinned room in preference to its selected floor.

```powershell
dotnet run --project tools/Seedline.Diagnostics -- comparison.zip
dotnet run --project tools/Seedline.Diagnostics -- comparison.zip --floors 15 17
```

For a **full ZIP**, list single-player Seedline histories, then supply two distinct start times or run IDs from the list. Use IDs if start times collide.

```powershell
dotnet run --project tools/Seedline.Diagnostics -- full.zip --list
dotnet run --project tools/Seedline.Diagnostics -- full.zip --left 1797618458 --right 1797618460 --floor 15
```

Floors start at 1. With either ZIP, `--floor 15` selects floor 15 on both sides. `--floors 15 17` selects left 15 and right 17. Supply both floors if only one side has a selection. With neither selected, the analyzer scans matching same-floor rooms with recorded draws, potion checks or explicit bypasses.

## Interpret a finding

The seed and character must match. Standard and Dread can pair. Explanations require complete histories, the same Ascension group and modifier settings, and one verified game build and Seedline version across both runs. The [comparison screen](../../docs/comparison-rules.md#partner-selection) can display more pairs than the analyzer can explain.

Read each finding separately. The analyzer uses recorded checks and unique reward addresses without simulating randomness.

- A matching draw on another floor establishes correspondence. It doesn’t explain the timing. An extra fight alone doesn’t establish a drop check.
- An expected difference needs evidence of consumed checks, forcing, effective odds or exclusion.
- Different results under comparable conditions remain unexplained. They alone don’t establish a bug. Missing or ambiguous evidence limits the conclusion.

## Check trace coverage

Counts include lifecycle events. Explanations use records on the [saved path](../../docs/history-recording.md#provenance-and-checkpoints). The analyzer reports later records and unverified attempts separately. It checks each attempt’s retained count against the saved count and flags missing or duplicate evidence.

Legacy records require zero recorded reloads and distinct run IDs. Their coverage remains unknown. Missing records never prove a miss. See [decision evidence](../../docs/implementation.md#auditing-random-decisions) for the fields behind each check.
