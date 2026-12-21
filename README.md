# Seedline

Seedline is a Slay the Spire 2 mod that keeps same-seed rewards, choices and combat challenges consistent across different routes and decisions. Share a great seed with friends, review the run that ended your win streak or compete fairly on the same seed.

Seedline isolates unrelated random effects inside and outside combat. An extra shuffle in one fight no longer changes your opening hand in the next.

## Gameplay changes

- **NoSL:** Designed for everyday play and win streaks, with unnoticeable probability adjustments.
- **SL:** Much less luck manipulation — fewer within-room rerolls (which identical Strike you play no longer rerolls True Grit's exhaust target) and less control over future luck (reloading to skip Discovery no longer saves its options).

See [detailed gameplay changes](design/DESIGN.md#shared-vanilla-deviations). A vanilla-SL mode is planned.

## Supported setup

- **Requirements:** StS2 **v0.115.0+**, single-player Standard/Dread. Windows supported; macOS (Apple Silicon/Intel) experimental and untested.
- **Custom & inactive** — Supports **Flight, Murderous, Terminal, Night Terrors, Midas, Big Game Hunter, Character Cards, Hoarder, and Draft** in any combination. Inactive in Multiplayer (partners don't need Seedline), Blitz, Daily, and other custom modifiers.
- **Seeded runs** — Right-click **Start** to disable Seedline for one run. If the seed matches a run you played without Seedline, you can also right-click **Play with Seedline** in the warning.
- **Unlocks:** Uses fully unlocked content without altering profile unlocks or Ascension limits. Check **Don't show again** to hide the full-content notice for this profile.
- **Settings → General → Seedline → Reset prompts** restores the full-content and vanilla seed notices for the current profile. It also clears that profile’s saved **Play again** destination.

## Install

Subscribe on [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3843171761) (recommended), or extract `Seedline/` from `Seedline-<version>.zip` ([latest release](https://github.com/asHOH/seedline/releases/latest)) into `mods` while the game is closed:

- **Windows:** `mods` beside `SlayTheSpire2.exe`.
- **macOS:** `SlayTheSpire2.app` → **Show Package Contents** → `Contents/MacOS/mods`.

## Run history

- **Inspect / compare** — Open a completed Seedline run past floor 1 in **Run History**. Seedline finds the newest matching run across all available profiles. Choose either run to change it, or select **Single run**.
- **Room details:** Left-click a room to see your deck and relics on entry. Right-click a room to pin its details.
- **Play again** — Pick another profile or an empty slot to keep replay history and statistics separate. Check **Remember** to skip the chooser next time you replay from this profile. Use the profile icon to change or clear that choice.
- **Live map** — Follow the original route during a replay. **Full route** shows the rest of the act.
- **Eligibility:** Same seed, character, modifiers, Ascension group (`A0`, `A1–6`, `A7–10`), and compatible build ([details](docs/history-comparison.md)). For vanilla runs, use mods like [SeedReview](https://github.com/938936/Sts2-SeedReview).

## Saves & issues

- Keep game version, Seedline, and RitsuLib fixed mid-run ([compatibility and saves](docs/compatibility.md#saves)).
- Report bugs with steps to reproduce in Steam Workshop discussions (preferred) or QQ group **609823795**. **Send the ZIP privately to the maintainer.** Comparison and mid-run exports include a screenshot.
  - **Comparison issues** — Select a floor or pin rooms, then choose **Export diagnostics** above the two runs.
  - **Other issues** — Use **Settings → General → Seedline → Export diagnostics**.

## Learn more

[Gameplay design](design/DESIGN.md) · [Development](docs/development.md) · [Research](research/README.md) · [MIT License](LICENSE)

Builds on Catfood's ideas with broader coverage and vanilla-preserving odds. Design suggestions welcome — CNY 100 per adopted suggestion (excluding [CARD_ORDER](design/CARD_ORDER.md)).
