# Comparison UI prototype

Open **Run History → Compare runs**. Selectors show result, floor and duration; the arrow swaps A/B. Routes distinguish different positions from different outcomes of one `?`. Shared-node hover shows both histories. Item hover highlights matching identities; click to inspect. Back or Escape returns to history.

Neither real fixture owns Winged Boots. A synthetic fixture tests its saved-use counter; use floors aren't recorded.

This prototype does not yet compare corresponding offers or explain reward differences. Localization, controller navigation and other aspect ratios still need work.

## Real records

SpireAdvisor 1.2.0 played both Ironclad A7 runs on `SEEDLINEIRONCLADFAST3`, using Seedline 0.1.10 and game v0.114.0/a7b9a9c0. Run A followed its recommendations. Run B substituted four reachable, same-room-type route choices. Both won at floor 48 without reloads.

| Run | Cards | Relics | Offers |
|---|---:|---:|---:|
| A | 41 | 22 | 82 |
| B | 45 | 23 | 95 |

The histories are unchanged game output. [Evidence](evidence.json) records hashes and checks. [Route interventions](route-interventions.jsonl) record the four substitutions.

## Reproduce screenshots

Run `scripts/check-comparison-ui.ps1 -GameDir <game directory>` from this checkout. It builds the prototype, opens an isolated rendered game, loads these fixtures, exercises hover/inspection/selection/Back, verifies histories remain unchanged, and saves screenshots with its results. It does not alter installed mods or player saves.

[Overview](screenshots/overview.png) · [Room hover](screenshots/map-hover.png) · [Shared room](screenshots/shared-room-hover.png) · [Different resolutions](screenshots/different-resolution-hover.png) · [Card hover](screenshots/card-hover.png) · [Relic hover](screenshots/relic-hover.png)
