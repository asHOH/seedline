# Compatibility and saves

See [Supported setup](../README.md#supported-setup) for the minimum game version, platforms and modes. Seedline warns on untested builds.

## RitsuLib and modded characters

[**RitsuLib**](https://steamcommunity.com/sharedfiles/filedetails/?id=3747602295) is optional. Version 0.6.23 was tested in both load orders on StS2 v0.115.0.

With [modded characters](implementation.md#modded-characters), rewards, shops, chests, base-game rooms, events and enemies stay aligned. Most randomness from the character's own cards and abilities stays unchanged.

## Tested mods

### StS2 v0.115.0

- [Auto-Anthonyology (东尼算法)](https://steamcommunity.com/sharedfiles/filedetails/?id=3786611028) 0.3.190 — fully compatible in either load order, including **Replace Starting Cards** and **Biweekly (?) Balance Adjustments**. Auto-Anthonyology controls its own randomness, so its adjustments and reward replacements can differ between runs. Pandora's Box leaves temporary Deprecated Cards alone. Keep Auto-Anthonyology on the same version throughout a run. Older balance runs that started without Seedline remain inactive.
- [Better Save Slots](https://steamcommunity.com/sharedfiles/filedetails/?id=3747533700) 1.2.2 — tested with 12 slots in both load orders for **Play again**, run comparison and live map partners.
- [Rewind (皮皮倒带)](https://steamcommunity.com/sharedfiles/filedetails/?id=3747557762) 0.26.21
- [Spirebird Stats](https://spirebird.com/archive.html#mod) 1.3.0

### StS2 v0.114.0

- [Isolate Character Mods (角色模组隔离)](https://steamcommunity.com/sharedfiles/filedetails/?id=3850255698) 0.3.4
- [SpireAdvisor (AI 决策顾问 & 自动打牌)](https://steamcommunity.com/sharedfiles/filedetails/?id=3845124339)

### StS2 v0.113.1

- [BaseLib](https://steamcommunity.com/sharedfiles/filedetails/?id=3737335127)
- [DanmakuSpire (弹幕尖塔)](https://steamcommunity.com/sharedfiles/filedetails/?id=3779807977)
- [Intent Graph (意图状态机)](https://steamcommunity.com/sharedfiles/filedetails/?id=3747528152)
- [JmcModLib](https://steamcommunity.com/sharedfiles/filedetails/?id=3747526103)
- [Loadout 2](https://steamcommunity.com/sharedfiles/filedetails/?id=3756859747) — Only card grants, Innate and event jumps were tested.
- [Minty Spire 2](https://steamcommunity.com/sharedfiles/filedetails/?id=3737336234)
- [Quick Restart 2 (快速重启 2)](https://steamcommunity.com/sharedfiles/filedetails/?id=3737322022)
- [Quick SL (快速SL)](https://steamcommunity.com/sharedfiles/filedetails/?id=3747539544)
- [RegentFX (万象辉星)](https://steamcommunity.com/sharedfiles/filedetails/?id=3747497501)
- [The Minions (仆从们)](https://steamcommunity.com/sharedfiles/filedetails/?id=3783781372) (beta)
- [劣人TV之尖塔MOD](https://steamcommunity.com/sharedfiles/filedetails/?id=3787753911)

## Incompatible mods

- [HextechRunes (海克斯大乱斗)](https://steamcommunity.com/sharedfiles/filedetails/?id=3747501308) and [CardAscension (Ascended Expansion)](https://steamcommunity.com/sharedfiles/filedetails/?id=3801467393) disable Seedline in either load order.
- [Combat Solver (战斗求解器)](https://steamcommunity.com/sharedfiles/filedetails/?id=3790899961)
- [Random Foreseer (随机数预测)](https://steamcommunity.com/sharedfiles/filedetails/?id=3747531952)

## Saves

- **Keep the game version, Seedline and RitsuLib unchanged mid-run.** Disabling Seedline can cause lost progress or a black screen on **Save and Quit**.
- **Back up before updating.** Copy `modded/profileN/saves/current_run.save` and its `.backup` file outside the save folder. If Spirebird Stats unifies save profiles, omit `modded/`. Steam Cloud can overwrite local saves.
- **Game updates.** Saves can carry over between compatible patches. Start a new run if the game's major version, minor version or prerelease label changes.
- **Rewind.** Use only Rewind 0.26.21 and new checkpoints. Rewinding to the start of Crystal Sphere with F9 resets the clues and card rarities you discovered in that room. After **Save and Quit**, the board is hidden again, but those clues and rarities stay fixed. Rewinding a defeat may leave the loss in run history or profile statistics.
