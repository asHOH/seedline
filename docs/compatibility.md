# Compatibility and saves

Version, mod, and save guidance for players. See [README](../README.md#supported-setup) for modes/install and [Implementation](implementation.md) for developer contracts.

## Game builds

- Requires StS2 v0.115.0 or later. Seedline was validated on `v0.115.0/5b7e59a8`. On other eligible builds it warns and tries to start. Invalid release metadata or incompatible game APIs can prevent startup. If your profile has locked content, Seedline lists temporary unlocks before a run. Select **Don't show again** and proceed to hide this notice for future runs on that profile.
- Saves transfer across patch versions (`v0.115.0` ↔ `v0.115.1`) if formats match and validation passes, but not across minor versions or differing prerelease labels (`-beta.1` ↔ `-beta.2`).

## RitsuLib and modded characters

- **[RitsuLib](https://steamcommunity.com/sharedfiles/filedetails/?id=3747602295):** Optional. Both load orders were tested on v0.114.0 ([scope](implementation.md#ritsulib)). RitsuLib 0.6.15 failed to initialize on that game version. Compatibility on v0.115.0 remains unverified.
- **Modded characters:** Rewards, shops, chests, base rooms/events, and base enemies stay aligned; most player-side combat randomness keeps original behavior ([exact boundary](implementation.md#modded-characters)).

## Tested mods

- **[皮皮倒带 (Rewind)](https://steamcommunity.com/sharedfiles/filedetails/?id=3747557762) 0.26.21 on v0.115.0** — Tested in both load orders with ModConfig 0.2.4. Turn rewind (F4), room rewind (F9), room redo and rewinding after defeat worked in single-player tests. Use new checkpoints. Older ones missing Seedline data cannot be restored. Avoid rewinding with other Rewind versions, which lack Seedline’s compatibility checks.
  - Seedline counts reloads along the saved route. Rewinding twice to the same turn can show one reload in Seedline and two undos in Rewind.
  - If the turn replay belongs to a different fight, Seedline rejects it before leaving combat. Rewind can still count the attempt and disable turn rewinds for that fight.
  - After rewinding a defeat, the loss can remain visible in run history until the run ends again. Don’t rely on rewinding to reverse profile statistics.

- **Validated on v0.114.0:** [Isolate Character Mods (角色模组隔离)](https://steamcommunity.com/sharedfiles/filedetails/?id=3850255698) 0.3.4 (cross-character card rewards and mid-act event isolation, incl. reload); [SpireAdvisor — AI 决策顾问 & 自动打牌](https://steamcommunity.com/sharedfiles/filedetails/?id=3845124339).
- **Tested on v0.113.1:** [BaseLib](https://steamcommunity.com/sharedfiles/filedetails/?id=3737335127), [JmcModLib](https://steamcommunity.com/sharedfiles/filedetails/?id=3747526103), [Quick SL (快速SL)](https://steamcommunity.com/sharedfiles/filedetails/?id=3747539544) *(JmcModLib)*, [Quick Restart 2 (快速重启 2)](https://steamcommunity.com/sharedfiles/filedetails/?id=3737322022) *(BaseLib)*, [Minty Spire 2](https://steamcommunity.com/sharedfiles/filedetails/?id=3737336234) *(BaseLib)*, [Intent Graph (意图状态机)](https://steamcommunity.com/sharedfiles/filedetails/?id=3747528152), [RegentFX (万象辉星)](https://steamcommunity.com/sharedfiles/filedetails/?id=3747497501), [劣人TV之尖塔MOD](https://steamcommunity.com/sharedfiles/filedetails/?id=3787753911), [DanmakuSpire (弹幕尖塔)](https://steamcommunity.com/sharedfiles/filedetails/?id=3779807977), [The Minions (仆从们), beta](https://steamcommunity.com/sharedfiles/filedetails/?id=3783781372); [Loadout 2](https://steamcommunity.com/sharedfiles/filedetails/?id=3756859747) *(BaseLib — card grants, Innate, event jumps only)*; [Auto-Anthonyology (东尼算法)](https://steamcommunity.com/sharedfiles/filedetails/?id=3786611028) *(**Replace Starting Cards** leaves Pandora's Box unaligned; **Biweekly (?) Balance Adjustments** disables Seedline)*.

## Incompatible mods

- [HextechRunes (海克斯大乱斗)](https://steamcommunity.com/sharedfiles/filedetails/?id=3747501308), [CardAscension (Ascended Expansion)](https://steamcommunity.com/sharedfiles/filedetails/?id=3801467393) — disable Seedline regardless of settings or load order.
- [Combat Solver (战斗求解器)](https://steamcommunity.com/sharedfiles/filedetails/?id=3790899961) — rejects Seedline's card-play patches.
- [Random Foreseer (随机数预测)](https://steamcommunity.com/sharedfiles/filedetails/?id=3747531952) — support pending.

## Saves

Saves use `modded/profileN/saves/current_run.save` with the game's Steam Cloud support.

- Keep Seedline and RitsuLib setup fixed mid-run; disabling Seedline can discard saved state and black-screen on Save and Quit.
- Back up `current_run.save` and `.backup` outside the save folder (Steam Cloud startup sync can overwrite/delete local saves). Start a new run after incompatible updates.
