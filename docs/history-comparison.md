# Run comparison and replay

Once you unlock **Compendium**, open **Run History** and select a Seedline run. Choose **Inspect / compare** to review the route and inventory or [compare decisions](#decisions-and-rewards) with another run. To try another route yourself, choose [Play again](#play-again) directly in Run History.

**Right-click a room** in Run History or Inspect / compare to [replay from that floor](#replay-from-a-floor). With a room focused, press **R**. Runs that ended on floor 1 can qualify for Play again but can’t be inspected, replayed from a room or selected as partners.

## Share runs

- **Export run** — Select one of your Seedline runs and choose a folder on your first export. Seedline remembers the folder across profiles on this device. On desktop, the file manager shows the new `.seedline` file. On Android, choose a subfolder of Downloads and look for the file at the path shown in the game. Use the folder icon on **Export run** to export to a different folder and make it the default.
- **Import file** — Choose a file or drag one `.seedline` file onto Run History. You can also import from **Pause → Compendium → Run History** during a run. A down arrow into a tray marks imports in comparisons, room replay and the live map.

When you have both personal and imported runs, check **View shared runs** to browse imports. Uncheck it to return to your own runs. Reimporting the original file opens your copy or restores it if damaged. Unreadable or different intact copies stay untouched.

After a transfer, check the message below the buttons. An export showing **3/5 checkpoints** includes three of the five recorded checkpoints. A file with none can still qualify for comparison and Play again, but you can’t replay from a room in that file.

Imports are read-only copies shared by your profiles on this device. They stay out of personal history, statistics and Steam Cloud. If you save a replay, the new run belongs to the profile you choose.

If the checkpoint format is too new, you can still view the run and use it for comparisons it qualifies for. If the comparison format is too new, you can only view the history. Replaying a room requires a compatible game build and Seedline version even when the file includes checkpoints.

Share only with people you trust. The file includes the run history and available saves, which can contain data from other mods. If a game update makes an import unreadable, ask the sender to export it again on your game version.

## Partner selection

Your personal history lists the active profile’s runs. Seedline looks for partners among imports and across all available profiles, including enabled [Better Save Slots](compatibility.md#integrated-mods). A profile icon marks other profiles, with numbers for slots above 3. Viewing a run never switches profiles or changes its history.

- Seedline normally selects the newest matching playthrough. It pairs an import with a copy of the same run only if no other playthrough matches. You can still select either copy yourself.
- For a [room replay](#replay-from-a-floor), Seedline selects the original run instead. If you started from the live map or the original is missing or ineligible, you can choose a match manually.
- Choose a run on either side to replace it. Changing the left run keeps the right one if it still qualifies. Otherwise Seedline searches again. Choose **Single run** on the right to inspect one run, or continue alone if no partner qualifies.
- You can start browsing immediately. Inspecting a room or item, scrolling or opening a selector stops the automatic search. Open a selector to load more runs.
- Both runs must be single-player Seedline runs with the same seed, character, modifier settings and Ascension group (A0, A1–6 or A7–10). Standard and Dread can pair. Daily and Blitz cannot. Auto-Anthonyology’s balance setting must match, though adjusted cards can differ.
- Conflicting game builds rule out a pair. Missing build information or a Seedline update that could affect the comparison prompts a warning. You can still compare. See [version checks](comparison-rules.md#partner-selection).

## Route and inventory

Gold marks the left run, blue the right. A white outline marks a shared room. Hover the circled **?** below the heart for room controls.

Hover an act title to see the routes on the map, side by side if the layouts differ. Hover a room to find [related visits](comparison-rules.md#routes-and-room-highlights) in the other run. A reward can turn up on a different floor or even in another act.

**Click a room** to see your inventory on entry, before the room’s effects. Each run keeps its own item order without gaps for the other run. The heading shows both floors if they differ. **No node** means there’s no corresponding visit. **Entry not recorded** means the visit is known but its inventory is missing.

In Inventory, press **←** or **→** to move one route column at a time across acts. From **Final**, press **←** to inspect the last room. Press **→** there to return to Final, or click the floor number or the selected room from any floor.

With two runs selected, the funnel toggles **Differences only** across Inventory and all three decision tabs. A split gold and blue underline shows it’s on. Changing the filter returns each list to the top. Otherwise each tab remembers its scroll position. Swapping runs keeps the tab and filter.

Hover **%** beside Inventory for an experimental summary of both runs. Filtering doesn’t change the scores. Agreement counts only comparable visits or opportunities. **—** means there isn’t enough evidence to calculate a measure.

**Route** starts with **Node mix** and lowers the score when matching visits change order. Only matched visits count toward distance. Moving a shop past four shared fights costs more than moving it past one. Each act is scored separately and weighted by the number of comparable visits, so an unfinished act counts only for the visits both runs reached. A question mark counts as **?** even if it led to different rooms.

- **Node mix** counts how many visits match by map symbol within each act, in any order. It leaves out matching [landmarks](comparison-rules.md#agreement-prototype) such as opening fights and bosses, even on different paths.
- **In order** shows how many of those matches can keep their relative order, allowing gaps. Only acts with at least two shared symbol types count. For example, Shop → Fight → Elite and ? → Shop → Fight match 2/3 by type and 2/2 in order.
- **Rewards** counts exact matches among paired rewards, regardless of what you took. Rewards can pair across floors.
  - **Coverage** shows how many reward opportunities paired out of all known opportunities. **Card coverage** counts only card offers. Four shared offers and one extra in each run give 4/6. Unpaired rewards beyond the shorter run don’t count. Incomplete histories leave coverage unknown.
  - **Exact offers** compares whole card offers, including upgrades and enchantments. **Items and gold** compares individual item draws and base gold.
  - **Base card overlap** ignores upgrades and enchantments. Three shared choices out of three in one offer and four in the other give 75%. A bundle counts as one choice. Each paired offer has equal weight, even when the menus differ in size.
- **Decisions** compares card picks, events and Ancient choices only when the options were equivalent. Prompts that let you choose a card from your deck don’t count because the history doesn’t show every eligible card. Partial matches count as different. Rerolling and choosing from the replacement are separate decisions.
  - **Take or skip** counts how often both players took a card or bundle, or both skipped. **Same pick** compares what they chose only when both took something. If you took different cards, you agree on taking and disagree on the pick.
  - Both card measures use offers where the only choices were to take one option or skip. Offers with Reroll, Sacrifice or multiple picks still count toward **Decisions** when comparable.
  - **Events/Ancients** compares each eligible prompt once, even if the choices led to different results. The breakdowns overlap, so their counts don’t add up to the total.

Each changed reward counts once, even if several cards in the offer changed. **Unexplained** counts rewards where the same draw produced different items in otherwise comparable records. This alone doesn’t prove a bug.

**Unchecked** groups the remaining rewards by what changed, without guessing why. For example, if only Burning Pact became Burning Pact+, the whole offer counts once under **Upgrades only**. **Other** includes mixed or ambiguous changes. The indented counts add up to the unchecked total.

In **Final** and filtered room entries, **×** means the runs chose different options at the same Ancient, event or card reward and only this run kept the item. Hover it to highlight the other pick. **+** marks other items unique to that run, including a removed card that never appeared in the other run’s deck.

Relics stay in pickup order. A lost relic dims in place. If it was replaced, the new relic appears when you picked it up.

When you compare two runs in **Final**, copies of the same card sit together. The original comes first, followed by upgraded copies, enchanted copies and copies with both changes. Extra copies, upgrades and enchantments alone don’t count as unique.

Icons after a card name compare all copies of a card that appeared in both decks. Overlapping squares mean this run kept more copies. Double chevrons mean more upgraded copies or a higher upgrade level. Sparkles flag extra copies with a particular enchantment and strength. Both runs can show sparkles if their enchantments differ. A trash can means more copies were removed or transformed away.

The filter compares each version of a card separately. If both runs have one Strike+ but different numbers of Strike, you’ll see both stacks of Strike and neither Strike+. It also keeps removal differences, unique relics and the other pick from a linked choice. If one entry is missing, the other stays visible in full. Totals always count everything you still have. Removed items appear from the next floor onward.

Hover a card or relic in Inventory to preview it and find where either run gained or lost it. Click to inspect it. Hover a room to highlight gains, losses and upgrades. Hover a gained or lost relic in room details to locate it in that run’s inventory.

### Pin rooms

Double-click a room to pin or unpin its details. A shared room fills both sides, or just the empty side if one is pinned. Pinning another room on the same side replaces the pin. Use each panel’s pin or close button to change that side alone.

Drag panels to move them. With one pinned, hover or click another room to preview it alongside. With both pinned, hovering highlights matches without replacing either panel. Pins stay open across tabs. The on-screen Back button or Escape dismisses them before closing comparison.

### Back and forward

Press **Backspace**, **Ctrl+Z** or **Mouse Back** to undo the last tab, floor or pin change. Press **Ctrl+Y** or **Mouse Forward** to redo it. These shortcuts never close comparison.

Consecutive arrow presses count as one step. If you browse from floor 4 to 6 and open Potions, going back once returns to floor 6 and going back again returns to floor 4. Dismissing both pins together also counts as one step.

Changing tabs, floors or pins after going back clears the forward steps. Scrolling, filtering and dragging panels stay out of the history. Changing or swapping runs clears it.

### HP trends

Hover the heart to the right of the route to trace exit HP. Numbers appear at the start of each act and whenever HP changes. The higher value sits above the room icons, the lower below. A single white number means both runs had the same HP.

Colors show absolute HP up to 20, then how close you were to full health. In **Single run**, red fades through orange to green. With two runs, follow the yellow and blue lines. Equal vertical distances mean equal HP changes within a chart.

## Decisions and rewards

With two runs selected, choose the cards, flask or chest below the route. The character returns to **Inventory**. Each row compares both runs. On two-column tabs, read each column independently. Hover the symbol at the right edge for its meaning.

| Mark | How to read it |
|---|---|
| ✓ Match | The decisions and their recorded results agree. An automatic gain can match on the result alone. |
| × Choice | The players chose differently from equivalent options. |
| ≈ Partial | Part of the decision agrees, such as Smith on different cards. |
| Purple squares · Offer | The options, prices or rewards differed. Inside the squares, ✓ means the choices matched, ≈ means they partly matched and × means they differed. Empty squares show no choice comparison. |
| Fork · Result | The outcome differed. Hover to see whether the actions matched. |
| + Extra | Only the run in that color had this opportunity. |
| ? Unknown | The record is incomplete or the match is ambiguous. |

The [Differences only](#route-and-inventory) funnel hides matching rows. Different offers stay visible even when the choices match. A match stays with a related difference in a shop or linked potion group.

- Hover a row to locate its rooms. Hover a floor or room icon to inspect that visit. A shared icon previews both. Hover a route node to highlight visible matches and other tabs with matching rows under the current filter.
- Hover an item to preview it. Click a card or relic for details and use the arrows to browse that row. Hovering can reveal a relic’s description even if your profile hasn’t discovered it. Click a potion for its rarity and tips.
- Gold and cyan outlines mark picks unique to each side. Silver marks a shared pick. Unchosen options are dimmed. A gray trash can marks removal or discard. An arrow connects an item to its replacement or what you received in exchange.

A notice below the list flags incomplete histories. Past the earlier end, only opportunities with a counterpart appear. See [how decisions pair](comparison-rules.md#decisions-and-evidence) for the exact rules.

### Cards

Read one offer per row. Shared options appear once. Changed options stack with gold above blue. Green names indicate upgrades. Each version has its own preview. Picking the same card can show a ✓ inside the squares even if only one run offered it upgraded or enchanted.

**Unopened** marks a card reward left behind without a recorded action. It counts as **Skip** for comparison, but only an explicit skip highlights Skip. An unfinished choice selects neither.

**No cards** means the player confirmed Sea Glass without selecting any cards.

**Sacrifice** and **Reroll** can match a skip by someone who had neither Pael’s Wing nor Driftwood. Follow a curved arrow to the replacement offer. Each offer has its own verdict. When rerolls lead to different rows, follow each run’s colored arrows. White links a shared reroll to a shared replacement.

### Potions

**Usage** on the left lists potions in the order used during each visit. **Acquisition** on the right covers drops, grants, purchases, pickups, discards, replacements and belt size changes. A replacement reads **new ← discarded**. Taking the same potion but giving up different ones is a partial match.

Read across for the same drop check. **No drop** means a recorded miss. **Early drop** means one run received the same draw on an earlier check. Follow the curved band to compare what each player did with that potion. **Dropped** means the action appears with other belt changes.

**Left** means unclaimed without a confirmed skip. **Lost** means a potion disappeared without a confirmed discard. A dash means no corresponding action. A **?** beside a known pickup can mean the history doesn’t show what the player kept.

If one run offers two potions together and the other offers them in separate fights, each potion can still match when the records show what happened to it. The same floor can appear on both rows.

If you take one of two identical potions offered together, the comparison puts the pickup first and the skip second, whichever copy you clicked. A confirmed replacement shows the potion you discarded beside the one you took.

Hover a pickup to find where that copy was used or discarded, or follow the link backward. The tip names both floors even if the other row is offscreen or filtered out. Each side of a replacement has its own link.

### Shops

Find shops below rest sites in **Rooms & Rewards**. The shelf includes unsold items at their initial prices. Purchases show what each player paid. Hover a price to compare the two amounts, or the purchase mark to read the receipt in order with removal last.

The Courier marks restocks, including unsold replacements. **Loot** marks a relic claimed after fighting the Fake Merchant. A Membership Card or Courier beside a floor identifies a discount only that player brought in. Stock and purchases can have separate verdicts.

### Rest sites, Ancients and events

A card after Smith shows the upgrade. Different healing amounts can still match. A result mark flags a confirmed Rest bonus on just one side. Dimmed buttons may have been unavailable.

On the right, inspect the recorded options and targets for each Ancient or event. Parentheses group automatic results. Slippery Bridge, Endless Conveyor and Abyssal Baths give each decision a row. Slashes separate grouped steps at other events.

At Wongos, Leave shows the card that lost an upgrade. If you bought a Mystery Ticket, follow the arrow to the floor and relics it offered. Hover that floor to inspect the fight. Check **Relic rewards** to see which relics each player took.

### Relics and other rewards

**Relic rewards** includes standalone gains from chests, elites and Dig. Purchases, trades and fixed rewards stay with their choices. A colored label identifies a source for one run, white for both. **Auto** marks a grant without a recorded source. **Unclaimed** identifies who left a relic behind.

Toy Box shows its wax relics in pickup order on one row. They melt in that order, so taking the same relics in a different order counts as one different choice.

**Other rewards** includes gold differences, separate card changes and stolen cards. For Thieving Hopper, compare what changed between theft and recovery. Returning two different cards unchanged counts as a match.

## Room details

Inspect a room for changes in order, including effects the decision tabs can’t attribute to a choice. Hearts show current HP as a fraction of maximum HP, with larger hearts for higher maximums. Combat details separate losses and healing by turn. The belt shows slot order and changes around combat. Reloads without a known location appear only in the run total.

### Room and reward numbers

Hover the room name or icon for its position within the act. Normal fights and elites count separately, including those behind **?** nodes. Bosses and fights inside events don’t count. A **?** can have both a room-type roll and an ordinary event number. Hover an Endless Conveyor dish to see its draw number. Rejected dishes can leave gaps.

Hover rewards to follow the same sequence across different routes. Sequence numbers appear in white and start at 1. They can differ from the order you saw the items. A missing number means the position is unknown or the item has no roll.

- A chest’s gold and relic share a chest number. The relic also has its own position within its rarity. Shop potions and the shop-exclusive relic show the shop number.
- A combat potion has a drop check and a separate draw number. A crossed flask marks a missed check. Guaranteed drops have no check number.
- Hover a used, discarded or traded potion for its effect number. Each card-generating potion type and Snecko Oil count separately. Picking one up doesn’t advance its count, but skipping one or being blocked by Sozu does. Cauldron can prevent an advance. A complete tip shows all three generated cards, with the recorded pick in green.
- Hover gold for the base amount and reward number. Bonuses can change the floor total. If you collected a reward but gained no gold, hover the starting total.

For relics, potions, card groups and separately drawn cards, the stairs icon shows where each run saw the same reward at the same position in its sequence. Skipped rewards count. An extra card can match even when the rest of the offer differs. Shop stock has no floor comparison.

**7 / 5** means floor 7 on the left and floor 5 on the right. **(Options differ)** means the same cards appeared with different upgrades or enchantments. A colored **-** means there’s no visible match. If the other run’s recording is incomplete and no match is known, the floor row stays hidden.

On the live map, gold is your run and blue is your partner’s. Matches include earlier acts and visible rooms in the current act. A dash can turn into a floor number as you progress or reveal more of the route.

### Card reward tips

Hover a card group for its source, names and group number. **No Rares** can include three Commons. **Common only** identifies a fixed-rarity group. Rerolling can advance the group or switch to **One Rare**. **(all characters)** marks a separate pool.

Hover separately drawn cards for their own positions, including Lasting Candy’s Power and extra Rares. Dingy Rug replacements keep the original positions. Transformations and direct additions share a count within each pool. In card reward tips, green names mean cards that entered your deck. See [how numbers are assigned](comparison-rules.md#room-and-reward-numbers).

## Replay from a floor

Start a separate Custom Run from a room you visited. To leave floor 19 by another path, replay floor 19. For a shared room, choose the run by its date and a distinguishing detail such as Ascension or outcome. Otherwise the source is shown automatically.

**Room entry** starts when you enter the room. **After combat** resumes before any rewards, without repeating the fight or counting it again. The boss that ends the run only offers room entry.

The heart beside the room icon shows your HP at the selected checkpoint. **Replay** stays disabled until the checkpoint loads. If you see **Could not load checkpoint**, choose another run or checkpoint. To retry, reselect the checkpoint or reopen the room.

Starting a replay keeps the reload count up to that checkpoint. Only continuing the replay adds a reload.

The two choices appear when at least one run recorded a playable post-combat checkpoint for that room. If the selected run has only one checkpoint, it’s selected automatically and both choices are disabled.

While playing, choose **Replay from room…** below the map legend. Pick a recorded visit from any act you’ve reached. This works with random seeds too, even with Compare off. Right-click still draws on the live map.

Your original run stays at its usual **Continue** checkpoint, just like Save & Quit. To return, switch back to its profile if needed and choose **Continue**. You can’t start another replay inside a disposable run.

- **Do not save** starts a disposable replay without needing a free profile. It adds no save, history or progress. Choose **Exit replay** in Pause to leave. Winning, losing or closing the game also ends the replay. If you see **Rewind conflict**, choose an available profile instead. See [Rewind compatibility](compatibility.md#integrated-mods).
- **A profile** keeps its own Continue and history. With [Seedline enabled](compatibility.md#saves), only new visits, playtime and earnings count toward progress. The destination stays active. This choice does not change your Play again preference.

You need a compatible checkpoint on this device. A synced history alone isn’t enough. An imported run uses only the checkpoints in its file.

While playing a saved replay, you can also pick recorded rooms before its starting floor. Its own Run History and any export of that replay only offer rooms from that floor onward. If an older replay shows **not recorded**, try the original Run History.

## Play again

Start a fresh Custom Run with the original seed, character, acts, mode, Ascension and modifiers. **Play again** appears only if the game build is compatible and Seedline can restore the starting settings. Enable Auto-Anthonyology for balance-adjusted runs. Seedline restores the switch with a fresh card pool. Match other mod settings yourself.

Choose **Do not save** to play without adding a save, history or progress, even if every profile has an unfinished run. Choose **Exit replay** in Pause to leave. If Play again has a remembered profile, use the profile icon to choose **Do not save** just this once.

To keep the replay, choose the current profile, another profile or an empty slot. Confirming switches to that profile and leaves it active for **Continue**. It receives the save, history and some statistics. Replays leave win streaks and Ascension progress unchanged.

- **Remember** saves the destination for the profile you replay from. Use the profile icon to change it. To choose each time, uncheck **Remember** and start a replay in a profile. If your saved destination is [hidden until restart](compatibility.md#integrated-mods), leaving **Remember** unchecked keeps your default. **Settings → General → Seedline → Reset prompts** clears it without starting a run and restores hidden notices.
- A single-player save blocks only its own profile. Choose another destination once or cancel without changing your default. If either profile was deleted or replaced, Seedline asks again. During a run you can inspect history but can’t start a replay from it.

## Live map comparison

On manually seeded runs and replays, **Compare** appears below the map legend when Seedline finds a partner. It checks all imports and the ten newest personal runs across profiles. For **Play again** and room replays from history, Seedline selects the original run if it qualifies, even outside the latest ten.

Turn on **Compare** to choose a partner. A warning triangle beside the result means the game build is unverified or Seedline versions may affect the comparison. Open the partner list for details. For room replays, pick one yourself if you started from the live map or the original run is missing or ineligible.

The map shows earlier partner visits by default. **Full route** reveals the rest of the act. Hover a visited room or visible partner room for details. Green means both completed visits agree. Blue also covers unfinished visits and missing evidence. A matching decision alone doesn’t make the room green. See [live map agreement](comparison-rules.md#live-map-agreement).

Turning comparison off and on or continuing on the same device preserves the partner and route settings while the history is available. If a saved run ends in victory or defeat past floor 1, you can open comparison with **Compare** on and a partner selected.

## Reporting a difference

With both runs open, select a floor or pin rooms. Choose **Export diagnostics** (top right). The ZIP includes a screenshot, both histories, your selections and available decision records. [Post steps to reproduce](../README.md#saves--issues) and **send the ZIP privately**.

See [comparison rules](comparison-rules.md) for exact matches and exceptions, and the [roadmap](../PLAN.md) for planned improvements.
