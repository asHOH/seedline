# Research

## Findings

| Study | Finding | Evidence |
|---|---|---|
| [Card rarity](../design/DESIGN.md#rarity-calibration) | v0.111.0 calibration matches vanilla Uncommon and shop Rare averages. | [A7+](reward-calibration/act3-results.json), [A0–6](reward-calibration/a6-results.json), [sensitivity](reward-calibration/results.json) |
| [Crystal Sphere](../design/DESIGN.md#crystal-sphere-minigame) | Uniform discovery order changes the Rare recovery chance on an opening big divination by **less than 0.25 percentage points**. | [Maps and method](crystal-sphere/README.md), [Cell probabilities](crystal-sphere/crystal-sphere-cells.csv) |
| [Event selection](#event-selection) | Retained vs. refreshed priorities trade relative order against mismatch timing. | [Alternatives](../design/DESIGN.md#event-selection-alternatives) |
| [Multi-Rare offers](#multi-rare-offers) | v0.111.0: **65 / 33,022 runs (0.1968%)** confirmed (**0.1968–0.2150%** with 6 unresolved). | [Results](run-history/results.json), [cases](run-history/findings.json), [rejections](run-history/rejected.json) |
| [Relic Trader](../design/DESIGN.md#outgoing-relic-assignment) | Maximizes expected outgoing overlap under one inventory substitution among symmetric rules. | [Results](relic-trader/results.json), [checks](relic-trader/validate.cjs) |
| [Performance](#performance) | Median added time < **1.5 ms** (30 cards) and **11–25 ms** for whole-deck ops at 2,000 cards. | [Results](performance/results.json), [samples](performance/samples.jsonl.gz) |
| [Comparison save size](comparison-save-size/README.md) | Full A7 run added **43.1 KiB** (+9.2 KiB inventory history); compacted histories still save **13.7%** vs. uncompacted vanilla. | [Full run](comparison-save-size/full-run-results.json), [fixtures](comparison-save-size/recorded-results.json) |

## Methods

Run commands from the repository root.

### Performance

Headless StS2 v0.113.1 Release builds on Ryzen 9 8940HX; 3 paired Ironclad runs × 10 measurements after 3 warmups (1,800 samples) comparing 30-card and 2,000-card decks (no combat powers). Excludes fixture setup, rendering, disk writes, and reshuffles; opening shuffle is included in combat entry.

| Operation (median ms) | 30c vanilla | 30c Seedline | 2,000c vanilla | 2,000c Seedline |
|---|---:|---:|---:|---:|
| Enter combat (incl. shuffle) | 0.34 | 0.97 | 17.22 | 31.88 |
| Opening shuffle | 0.02 | 0.62 | 0.30 | 11.66 |
| Choose from hand | 0.12 | 0.41 | 0.16 | 1.11 |
| Retrieve from discard | 0.28 | 1.04 | 1.69 | 26.33 |
| Prepare save data | 0.56 | 2.02 | 1.20 | 19.26 |

```powershell
./research/performance/run.ps1 -GameDir 'D:/Games/Slay the Spire 2'
node research/performance/summarize.mjs '<printed evidence directory>'
```

### Rarity calibration

[calibrate.cjs](reward-calibration/calibrate.cjs) runs 200,000 calibration + 200,000 validation runs per difficulty on v0.111.0 with shared [projected routes](reward-calibration/environment.cjs) (A3+ gold main; A0–2 gold in [sensitivity](reward-calibration/results.json); approximated eligibility/events).

### [Event selection](../design/DESIGN.md#ordinary-event-selection)

Fixed-seed simulations (write ignored `*-results.json` beside each script; run e.g. `node research/event-overlap/within-act-chain.mjs`):

- [within-act-chain.mjs](event-overlap/within-act-chain.mjs) — retained, refreshed, and hybrid priorities across three acts.
- [within-act-sequences.mjs](event-overlap/within-act-sequences.mjs) — persistence, exact small-case distributions, shared helpers.
- [insertion-coupling.mjs](event-overlap/insertion-coupling.mjs) — uniformity vs. weighted merging on insertion.
- [wrap-comparison.mjs](event-overlap/wrap-comparison.mjs) — exposure differences after refill and wrapping.

### Multi-Rare offers

Cohort: v0.111.0 standard single-player A7–10 runs reaching the first Act 3 boss from the Nov 10, 2026 [Spire Codex](https://github.com/ptrlrd/spire-codex#api-endpoints) snapshot (397,829 records), screened for vanilla-compatible runs and deduplicated against [reference-v0.111.0.json](run-history/reference-v0.111.0.json).

```powershell
New-Item -ItemType Directory -Force .cache/run-history | Out-Null
Invoke-WebRequest https://spire-codex.com/api/exports/runs/manifest -OutFile .cache/run-history/source-manifest.json -ErrorAction Stop
curl.exe --fail --location --output .cache/run-history/runs-v0.111.0.jsonl.gz https://spire-codex.com/exports/runs-v0.111.0.jsonl.gz
node --test research/run-history/count.test.cjs
node research/run-history/count.cjs
```
