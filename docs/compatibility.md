# Compatibility and saves

Player-facing version, mod, and save guidance. See [setup and installation](../README.md#supported-setup) for supported modes and [Implementation](implementation.md) for developer contracts.

## Game builds

Validated on StS2 `v0.114.0/a7b9a9c0` (requires v0.114.0+). Other builds warn and attempt initialization; incompatible APIs or missing/invalid release metadata block startup. If profile content is missing on a new Seedline run, the startup prompt summarizes the temporary additions.

Saves are interchangeable across patch versions (e.g., `v0.114.0` ↔ `v0.114.1`) when save-format versions match and validation passes. Loading across minor versions (e.g., `v0.114.x` ↔ `v0.115.x`) or different prerelease labels (e.g., `-beta.1` ↔ `-beta.2`) is blocked.

## RitsuLib

[RitsuLib](https://steamcommunity.com/sharedfiles/filedetails/?id=3747602295) is optional and compatible in either load order. See the [supported save-data scope](implementation.md#ritsulib).

RitsuLib 0.6.15 fails to initialize on StS2 v0.114.0 because its patches target removed game methods.

## Modded characters

Rewards, shops, chests, base-game rooms/events, and base-game enemies remain aligned. Most card and player-side combat randomness (shuffles, random targeting, etc.) keeps original game/mod behavior. See the [exact support boundary](implementation.md#modded-characters).

## Tested mods

### Validated on StS2 v0.114.0

- [Isolate Character Mods (角色模组隔离)](https://steamcommunity.com/sharedfiles/filedetails/?id=3850255698) 0.3.4 — tested cross-character card rewards and mid-act event isolation, including after reload.
- [SpireAdvisor — AI 决策顾问 & 自动打牌](https://steamcommunity.com/sharedfiles/filedetails/?id=3845124339)

### Previously tested on StS2 v0.113.1 (not revalidated on v0.114.0)

- **Libraries & QoL:** [BaseLib](https://steamcommunity.com/sharedfiles/filedetails/?id=3737335127), [JmcModLib](https://steamcommunity.com/sharedfiles/filedetails/?id=3747526103), [Quick SL (快速SL)](https://steamcommunity.com/sharedfiles/filedetails/?id=3747539544) *(JmcModLib)*, [Quick Restart 2 (快速重启 2)](https://steamcommunity.com/sharedfiles/filedetails/?id=3737322022) *(BaseLib)*, [Minty Spire 2](https://steamcommunity.com/sharedfiles/filedetails/?id=3737336234) *(BaseLib)*, [Intent Graph (意图状态机)](https://steamcommunity.com/sharedfiles/filedetails/?id=3747528152), [RegentFX (万象辉星)](https://steamcommunity.com/sharedfiles/filedetails/?id=3747497501), [劣人TV之尖塔MOD](https://steamcommunity.com/sharedfiles/filedetails/?id=3787753911), [DanmakuSpire (弹幕尖塔)](https://steamcommunity.com/sharedfiles/filedetails/?id=3779807977), [The Minions (仆从们), beta](https://steamcommunity.com/sharedfiles/filedetails/?id=3783781372).
- [Loadout 2](https://steamcommunity.com/sharedfiles/filedetails/?id=3756859747) *(BaseLib)* — tested only for card grants, adding Innate, and event jumps.
- [Auto-Anthonyology (东尼算法)](https://steamcommunity.com/sharedfiles/filedetails/?id=3786611028) — **Replace Starting Cards** (default) leaves Pandora's Box transforms unaligned; **Biweekly (?) Balance Adjustments** disables Seedline for the run.

## Incompatible mods

- [HextechRunes (海克斯大乱斗)](https://steamcommunity.com/sharedfiles/filedetails/?id=3747501308) and [CardAscension (Ascended Expansion)](https://steamcommunity.com/sharedfiles/filedetails/?id=3801467393) — enabling either disables Seedline regardless of settings or load order.
- [Combat Solver (战斗求解器)](https://steamcommunity.com/sharedfiles/filedetails/?id=3790899961) — rejects Seedline's card-play patches.
- [Random Foreseer (随机数预测)](https://steamcommunity.com/sharedfiles/filedetails/?id=3747531952) — support pending.

## Saves

Saves live at `modded/profileN/saves/current_run.save` inside the game's account storage and use the game's Steam Cloud support.

- Keep Seedline and RitsuLib setup fixed throughout each run. Loading a Seedline save with Seedline disabled can discard Seedline's saved state and show a black screen on Save and Quit.
- Keep backups of `current_run.save` and `current_run.save.backup` outside the save directory; Steam startup sync can replace or remove local saves.
- Start a new run after incompatible updates.
