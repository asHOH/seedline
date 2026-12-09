# Seedline

A Slay the Spire 2 mod that gives same-seed runs similar gameplay experiences — rewards, choices and combat challenges — across different routes and decisions.

This makes shared seeds more relatable, win-streak reviews more useful, and same-seed competition fairer. Coverage spans all randomness.

Seedline achieves this by reducing the influence of unrelated actions on later luck. For example, in the base game, reshuffling your deck an extra time in one fight can change your opening hand in the next. Seedline keeps each fight's shuffles separate, so that extra shuffle alone won't change your next opening hand.

## Gameplay changes

**NoSL** — Designed for everyday play and win streaks, with unnoticeable probability adjustments.

**SL** — Substantially less room to manipulate luck, mainly through two changes.

- **Fewer within-room rerolls.** Example: choosing which identical Strike to play no longer rerolls unupgraded True Grit's exhaust target.
- **Less control over future luck.** Example: reloading to leave Discovery unplayed no longer saves its favorable card options for a later fight.

See the [detailed gameplay changes](design/DESIGN.md#shared-vanilla-deviations). A mode preserving vanilla-style SL is planned.

## Supported setup

Requires **StS2 v0.114.0+** for standard and Dread single-player. Windows is supported. macOS support (Apple Silicon and Intel) is experimental and has not been tested on a Mac.

Custom runs may have any combination of **Flight, Murderous, Terminal, Night Terrors, Midas, Big Game Hunter, Character Cards, Hoarder and Draft**.

Multiplayer, Blitz, Daily and runs containing any other modifier play normally with Seedline inactive. Other multiplayer players do not need Seedline installed.

To play a specific seed without Seedline, enter the seed, right-click **Start**, then confirm.

Seedline runs use fully unlocked content without changing profile unlocks or Ascension limits.

## Install

Subscribe on [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3843171761) (recommended).

For manual installation, download `Seedline-<version>.zip` from the [latest release](https://github.com/asHOH/seedline/releases/latest) on either platform. Close the game and extract the `Seedline` folder into `mods`, creating `mods` if needed.

- **Windows:** Use the `mods` folder next to `SlayTheSpire2.exe`.
- **macOS:** In Finder, right-click `SlayTheSpire2.app`, choose **Show Package Contents**, and open `Contents/MacOS/mods`.

## Run history

In **Run History**, open a completed Seedline run and choose **Inspect / compare**. Runs ending on floor 1 are excluded from inspection and comparison, but remain eligible for **Play again** under its usual rules. Use the right selector to change partners or choose **Single run** to inspect the left run alone. Click on a floor to see the deck and relics on entry. Older histories may lack floor details.

Both runs need the same seed, character, custom modifiers and settings, and Ascension group (A0, A1–6 or A7–10). A known game-build mismatch blocks comparison. If the build is unknown for part of either run, you can still compare them with a warning.

Choose **Play again** to replay the same seed. Unless the run ended on floor 1, its route is marked on your map. Hover over a marked room to see what happened there. If you enter a seed yourself or replay a floor-1 run, turn on **Compare** below the map legend to choose a matching run from your ten most recent runs. Turn on **Full route** to see its remaining route in this act.

For vanilla runs, please use other mods like [SeedReview](https://github.com/938936/Sts2-SeedReview).

## Saves

Keep the game version, Seedline and RitsuLib setup fixed during a run. A Seedline run may load with Seedline disabled but show a black screen on Save and Quit. See [compatibility and save guidance](docs/compatibility.md).

## Report a problem

Report problems in Steam Workshop discussions (preferred) or QQ group **609823795**: describe expected versus actual behavior and steps to reproduce.

In Settings, choose **Seedline diagnostics → Export diagnostics** and send the generated ZIP privately to the maintainer.

## Learn more

- [Gameplay design](design/DESIGN.md) — rules and tradeoffs.
- [Development](docs/development.md) — building, testing and releases.
- [Research](research/README.md) — evidence and methods.

Catfood pioneered same-seed consistency. Seedline builds on those ideas with broader coverage and a focus on preserving vanilla probability to make it suitable for everyday and win-streak play.

Design suggestions are welcome. The maintainer offers CNY 100 for each suggestion adopted (excluding [CARD_ORDER](design/CARD_ORDER.md)).

## License

[MIT](LICENSE).
