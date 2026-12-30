# Seedline

[简体中文](README.zh-CN.md)

Seedline is a Slay the Spire 2 mod that keeps same-seed rewards, choices and combat challenges consistent across different routes and decisions. Share a great seed with friends, review the run that ended your win streak or compete fairly on the same seed.

Unrelated random effects stay separate. An extra shuffle in one fight no longer changes your opening hand in the next.

## Gameplay changes

- **Without reloading (NoSL)** — Probability adjustments should go unnoticed in everyday play and win streaks.
- **Saving and reloading (SL)** — Switching between identical Strikes won’t change which card True Grit exhausts. Reloading to skip Discovery won’t save its options for a later fight.

See [detailed gameplay changes](design/DESIGN.md#shared-vanilla-deviations).

## Supported setup

Requires StS2 **v0.115.0+**. Windows is supported. macOS (Apple Silicon and Intel) is experimental and untested. Check [mod compatibility](docs/compatibility.md) before playing.

**Android is experimental.** Tested on MuMu Player (Android 12) with [Sts2MobileLauncher](https://github.com/ModinMobileSTS/Sts2MobileLauncher) v0.1.15, compatibility pack 0.8.1 and StS2 v0.115.0. Physical devices are untested.

- **Single-player** — Standard, Dread and Custom runs with any combination of Flight, Murderous, Terminal, Night Terrors, Midas, Big Game Hunter, Character Cards, Hoarder and Draft.
- **Inactive** — Multiplayer, Blitz, Daily and runs with other custom modifiers. Multiplayer partners don’t need Seedline.

## Install

On desktop, subscribe on [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3843171761) (recommended). For manual installation, download `Seedline-<version>.zip` from the [latest release](https://github.com/asHOH/seedline/releases/latest), close the game and extract `Seedline/` into `mods`.

- **Windows** — `mods` beside `SlayTheSpire2.exe`.
- **macOS** — `SlayTheSpire2.app` → **Show Package Contents** → `Contents/MacOS/mods`.

On **Android**, download the [latest release ZIP](https://github.com/asHOH/seedline/releases/latest) without extracting it. In a separate Sts2MobileLauncher profile, choose **Mods → Import MOD**, select the ZIP and enable both mod loading and Seedline.

## Starting a run

- **Unlocks** — All content is available without changing profile unlocks or Ascension limits. Check **Don’t show again** to hide the notice for this profile.
- **Seeded runs** — Right-click **Start** to disable Seedline for one run. If you played the seed without Seedline before, you can also right-click **Play with Seedline** in the warning.

## Run history

- **[Share runs](docs/history-comparison.md#share-runs)** — Export a run with its available checkpoints or import a friend’s run to compare routes or replay it. Imports stay out of your personal history and statistics.
- **Inspect / compare** — Open a Seedline run that ended past floor 1. Choose **Single run** or compare with a [matching run](docs/history-comparison.md#partner-selection) from your profiles or imports. Click either run to replace it.
- **Route** — Hover the heart to see [HP trends](docs/history-comparison.md#hp-trends) or the timer to see [time per floor](docs/history-comparison.md#time-per-floor).
- **[Compare decisions](docs/history-comparison.md#decisions-and-rewards) (experimental)** — With two runs selected, compare options, choices and results in **Cards**, **Potions** or **Rooms & Rewards**. These tabs share the **Differences only** filter with [Inventory](docs/history-comparison.md#route-and-inventory) (decks and relics).
- **Room details** — Left-click to see your deck and relics on entry. Double-click to pin details. Right-click a room here or in Run History to replay it from a recorded checkpoint.
- **[Play again](docs/history-comparison.md#play-again)** — Start over without saving or choose a profile to keep the replay.
- **Live map** — [Replay from room…](docs/history-comparison.md#replay-from-a-floor) works on random seeds too. Choose a disposable replay or save to another profile. When comparing routes, **Full route** reveals the rest of the act.

**Settings → General → Seedline → Reset prompts** restores the full-content and vanilla seed notices and clears this profile’s saved replay destination.

For vanilla runs, try [SeedReview](https://github.com/938936/Sts2-SeedReview).

## Saves & issues

- Check [save compatibility](docs/compatibility.md#saves) before changing mods mid-run.
- Post steps to reproduce bugs in [Workshop discussions](https://steamcommunity.com/sharedfiles/filedetails/discussions/3843171761/) or QQ group **609823795**. **Send the ZIP privately to the maintainer via QQ.** Comparison and mid-run reports include a screenshot.
  - **Two-run comparisons** — Select a floor or pin rooms, then choose **Export diagnostics** (top right).
  - **Other issues** — In **Settings → General**, choose **Export diagnostics** beside **Seedline**.
  - **Android** — If the file manager doesn’t open, go to **Game → Browse files** in the launcher. Long-press the `BugReport-Seedline-…zip` file in the top folder and choose **Export**.

## Learn more

[Gameplay design](design/DESIGN.md) · [Development](docs/development.md) · [Research](research/README.md) · [MIT License](LICENSE)

Builds on Catfood's ideas with broader coverage and vanilla-preserving odds. Design suggestions welcome — CNY 100 per adopted suggestion (excluding [CARD_ORDER](design/CARD_ORDER.md)).
