# Mechanics clarifications

v0.115.0/5b7e59a8

- Players cannot choose Overgrowth or Underdocks (`NCharacterSelectScreen.ShouldShowActDropdown` is always false). Vanilla prioritizes unlocked, undiscovered Underdocks; [Seedline lobby starts](../src/Seedline/RunContent.cs) skip that priority. **Play again** reuses the recorded acts.
- `LastingCandy` requires positive odd `CombatRewardsSeen`, initially zero. Acquiring it cannot append to that combat's reward.
- `RelicTrader` replacements cannot grant child relics. [Replacement rarities](../src/Seedline/RelicRewards.cs) exclude Shop/Ancient.
- `WingedBoots.TimesUsed` persists in final inventory, not per-room history. It identifies total uses, not their floors.
- `CrystalSphereMinigame.PopulateItems` always succeeds on the first attempt. Once the three cards are placed, the 2×2 curse has at least five legal positions. All seven gold piles fit afterward.
