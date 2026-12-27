# Compatibility and saves

See [Supported setup](../README.md#supported-setup) for the minimum game version, platforms and modes. Seedline warns on untested builds.

## Modded characters

With modded characters, rewards, shops, chests, base-game rooms, events and enemies stay aligned. Player-side deck, combat-card, orb, targeting and potion-effect randomness stays unchanged.

## Integrated mods

These mods have dedicated Seedline integration:

- **[Auto-Anthonyology (东尼算法)](https://steamcommunity.com/sharedfiles/filedetails/?id=3786611028)** — Works with **Replace Starting Cards** and **Biweekly (?) Balance Adjustments**. Auto-Anthonyology controls its own randomness, so its adjustments and reward replacements can differ between runs. If it updates ahead of Seedline, integration (including Balance Adjustments, Pandora's Box alignment, comparison and **Play again**) is disabled until Seedline updates.
- **[Better Save Slots](https://steamcommunity.com/sharedfiles/filedetails/?id=3747533700)** — Run comparison and the live map can find runs in extra slots. **Play again** and room replays share the same destination limits. With separate saves and Steam Cloud on, slots above the startup count stay hidden until you restart so their cloud saves can download. The current slot stays listed. If modded and unmodded saves share a folder, only slots 1–3 and the current slot are listed.
- **[Rewind (皮皮倒带)](https://steamcommunity.com/sharedfiles/filedetails/?id=3747557762)** — Supports turn rewinds and room rewinds using checkpoints created with Seedline. Rewinds pause during disposable replays to protect your original run. If Seedline can’t pause Rewind, **Do not save** is unavailable. If Rewind updates ahead of Seedline, avoid turn and room rewinds until Seedline updates. Rewinding a defeat may leave the loss in run history or profile statistics.
- **[RitsuLib](https://steamcommunity.com/sharedfiles/filedetails/?id=3747602295)** — Optional. Seedline preserves compatible RitsuLib run save data and warns on untested versions.

## Other tested mods

Most UI, quality-of-life and library mods work alongside Seedline. These mods were also tested (some on earlier game builds):

- [Act 4 Heart](https://steamcommunity.com/sharedfiles/filedetails/?id=3747537811)
- [Acts from the Past (往昔之章)](https://steamcommunity.com/sharedfiles/filedetails/?id=3839934327)
- [BaseLib](https://steamcommunity.com/sharedfiles/filedetails/?id=3737335127)
- [DanmakuSpire (弹幕尖塔)](https://steamcommunity.com/sharedfiles/filedetails/?id=3779807977)
- [Intent Graph (意图状态机)](https://steamcommunity.com/sharedfiles/filedetails/?id=3747528152)
- [Isolate Character Mods (角色模组隔离)](https://steamcommunity.com/sharedfiles/filedetails/?id=3850255698)
- [JmcModLib](https://steamcommunity.com/sharedfiles/filedetails/?id=3747526103)
- [Loadout 2](https://steamcommunity.com/sharedfiles/filedetails/?id=3756859747) — Only card grants, Innate and event jumps were tested.
- [Minty Spire 2](https://steamcommunity.com/sharedfiles/filedetails/?id=3737336234)
- [Quick Restart 2 (快速重启 2)](https://steamcommunity.com/sharedfiles/filedetails/?id=3737322022)
- [Quick SL (快速SL)](https://steamcommunity.com/sharedfiles/filedetails/?id=3747539544)
- [RegentFX (万象辉星)](https://steamcommunity.com/sharedfiles/filedetails/?id=3747497501)
- [SpireAdvisor (AI 决策顾问 & 自动打牌)](https://steamcommunity.com/sharedfiles/filedetails/?id=3845124339)
- [Spirebird Stats](https://spirebird.com/archive.html#mod)
- [The Minions (仆从们)](https://steamcommunity.com/sharedfiles/filedetails/?id=3783781372)
- [劣人TV之尖塔MOD](https://steamcommunity.com/sharedfiles/filedetails/?id=3787753911)

## Auto-disabled and incompatible mods

- **Auto-disabled** — Seedline turns itself off automatically when [HextechRunes (海克斯大乱斗)](https://steamcommunity.com/sharedfiles/filedetails/?id=3747501308) or [CardAscension (Ascended Expansion)](https://steamcommunity.com/sharedfiles/filedetails/?id=3801467393) is enabled.
- **Incompatible** — Do not enable [Combat Solver (战斗求解器)](https://steamcommunity.com/sharedfiles/filedetails/?id=3790899961) or [Random Foreseer (随机数预测)](https://steamcommunity.com/sharedfiles/filedetails/?id=3747531952) alongside Seedline.

## Saves

- **Mid-run setup** — Switching Seedline on or off lets the run continue without it. Resume older saves once with the latest Seedline before disabling it. Disabling your last mod can switch save folders. Keep the game, RitsuLib and Auto-Anthonyology unchanged.
- **Saved room replays** — Keep Seedline enabled until the [replay](history-comparison.md#replay-from-a-floor) ends. Otherwise the destination profile can also count floors and playtime from before the replay started.
- **Run history** — If you play on several devices, update Seedline on each one. Versions before 0.4.3 may not show comparison details or room replays for newer runs.
- **Backups** — Before updating, copy `modded/profileN/saves/current_run.save` and its `.backup` file outside the save folder. If Spirebird Stats unifies save profiles, omit `modded/`. Steam Cloud can overwrite local saves.
- **Game updates** — Saves can carry over between compatible patch updates. Start a new run after a major or minor game update, or when switching between beta and main branches.
