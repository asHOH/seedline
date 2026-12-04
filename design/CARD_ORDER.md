# Card processing order

Ranking for the [card processing order policy](DESIGN.md#card-processing-order).

## Property scope

**Lasting properties** are current card properties with modifiers that survive turn boundaries until this instance's next play within the combat. Include card-specific effects such as Bookmark and upgraded Enlightenment, and persistent shared effects such as Spiked Gauntlets' +1 Power cost and Corruption's free Skills. Exclude shared charges another card can consume, including Pounce's next-Skill discount. Burst and Echo Form contribute no replay; Ringing Triangle contributes no Retain.

**Turn effects** expire at a turn boundary, such as unupgraded Enlightenment. Stages 4–5 include them explicitly.

Other comparisons use lasting properties. Apply the [scope exclusions](#scope-exclusions) throughout.

## Identity-only order

For [transformation batches](DESIGN.md#transformation-batches), evaluate stages 1–3 using each identity's unupgraded, unenchanted base properties, excluding instance state and combat effects. Break remaining ties between distinct identities with stage 3's identity row.

Treat Mad Science as unconfigured, with no draw effect. Deck and combat ranking evaluate its configured rider.

## Comparison order

Compare stages 1–6 from top to bottom. The first difference decides rank; ties follow the [card processing order policy](DESIGN.md#card-processing-order).

### 1. Category

Curses and Quests < Status < Strike < Mighty Weapon < Defend < Mighty Shield < Other Basic < Other Attack < Other Skill < Conditionals < Power.

Strike/Defend means starter identities. With replay >= 1, they promote to Other Attack/Skill.

Rank these Skills as **Other Attack**: Blade Dance, Bouncing Flask, Darkness, Deadly Poison, Death, End of Days, God Byrd, Knife Trap, No Escape, Oblivion, Outbreak, Snakebite, Tempest, The Bomb, The Moon, Zap.

**Conditionals:** setup-dependent payoffs, combo enablers and selected conditional discounts. Membership follows this fixed list, regardless of combat state:

| Pool | Conditional identities |
|---|---|
| Ironclad | Body Slam, Feed, Fiend Fire, Forgotten Ritual, One-Two Punch, Pact's End, Primal Force, Rage, Second Wind, Stoke, Stomp, Tear Asunder |
| Silent | Anticipate, Bubble Bubble, Bullet Time, Calculated Gamble, Corrosive Wave, Finisher, Grand Finale, Mirage, Murder, Nightmare, Pinpoint, Shadow Step, Shadowmeld, The Hunt |
| Regent | "Decisions, Decisions", Lunar Blast, Monologue, Radiate, Supermassive |
| Necrobinder | Eidolon, Pull from Below, Sacrifice, Transfigure |
| Defect | Barrage, Flak Cannon, Helix Drill, Multi-Cast, Quadcast, Signal Boost, Synchronize, Voltaic |
| Fool | Bounce, Cho Limbs, Coda, Florescence, Growth, Harmonic Shield, Ki Verse, Nail, Quietus, Uproot, Wrest |
| Colorless | Anointed, Beat Down, Gold Axe, Hand of Greed, Hidden Gem, Impatience, Mind Blast, Prolong, Restlessness |
| Event | Clash, Dual Wield, Enlightenment, Entrench, Feeding Frenzy, Stack |
| Token | Judgement, The Devil |

### 2. Replay

Replay `r` counts extra plays. For Curses, Quests and Statuses, compare [identity rank](#identity-and-rarity-ranks) first, then ascending replay count. Compare `r` normally for other cards and `(r - 1) / 2` for promoted starter Strikes/Defends. Preserve fractions: `1, 2, 3` becomes `0, 0.5, 1`.

### 3. Within-category order

Curses, Quests and Statuses use the [identity ranks](#identity-and-rarity-ranks); all other categories use these rows.

| Order | Property | Ascending rule |
|---|---|---|
| 1 | Retain | absent < present; includes qualifying inherent, enchanted and added Retain. |
| 2 | Star cost | `(absent = 0) < X < 1 < 2 < ...` |
| 3 | Rarity band | Below Rare < Rare or higher in the rarity rank. |
| 4 | Energy cost | `0 < X < 1 < 2 < Slither < 3 < ...`; Slither uses this fixed tier. |
| 5 | Draw effect | `absent < only delayed < present`. Present draws immediately on play, including zero-amount draws, Compile Driver, active Swift and Mad Science with Wisdom. Only delayed draws through a granted power or later trigger, with no immediate draw, including Machine Learning, Ennui, Predator and Dark Embrace. Absent has neither. Pile reordering and expired Swift contribute no draw. |
| 6 | Rarity | [Rarity rank](#identity-and-rarity-ranks). |
| 7 | Pool | character < colorless; Event and Token pools count as colorless. |
| 8 | Identity | Fixed English alphabetical order, then card ID. |

### 4. Copy state

| Order | Property | Ascending rule |
|---|---|---|
| 1 | Bound | `Bound < none`. |
| 2 | Carried card value | Higher carried damage, Block or Aim ranks later; includes accumulated in-combat gains. Enchantment-owned bonuses use the enchantment rows. |
| 3 | Enchantment rank | [Enchantment rank](#enchantment-rank). |
| 4 | Enchantment amount | Lower < higher. |
| 5 | Momentum's carried bonus | Lower bonus < higher. |
| 6 | Upgrade state | `unupgraded < temporarily downgraded < upgraded`; definitions below. |
| 7 | Guilty combat count | Guilty: fewer combats completed < more. Ignore Dowsing's room progress. |
| 8 | Ethereal | `none < Ethereal`. |
| 9 | Sly | `none < Sly`. |
| 10 | Fetch / pending-return availability | Fetch's first-play draw this turn: spent < available. Bolas / Thrumming Hatchet's return at the next hand draw: none pending < pending. |
| 11 | Dampen restoration level | Lower < higher; none = 0. |
| 12a | Turn-effect presence | `none < turn effect`. |
| 12b | Star cost with turn effects | If both have turn effects, compare resulting star costs: `(absent = 0) < X < 1 < 2 < ...`. |
| 12c | Energy cost with turn effects | If both have turn effects, compare resulting energy costs: `0 < X < 1 < 2 < 3 < ...`, including Slither's actual cost. |
| 13 | Temporary keywords | `none < temporary Retain < temporary Sly < both`. |
| 14 | Lasting energy cost | Lower < higher (distinguishes Slither cards and Curses/Quests/Statuses skipped in stage 3). |

Carried values include Genetic Algorithm's Block, Show Off's Aim, and damage accumulated by The Scythe, Sovereign Blade, Rampage, Claw, Maul, Kingly Punch and Thrash.

**Upgrade state:** unupgraded = currently unupgraded with no restoration pending; temporarily downgraded = currently downgraded with restoration pending. Exact current upgrade level breaks ties within the upgraded tier.

Rows 12b–12c recalculate costs with turn-limited modifiers included, preserving modifier application order. Row 13 covers Hand Trick's temporary Sly. Per-card temporary Retain has no source in v0.114.0, and whole-hand retention does not qualify.

Row 14 uses the resulting energy cost under [lasting properties](#property-scope), including Slither before its first roll and after later overrides.

### 5. Tie-breaks

Resolve the `=` group in [enchantment rank](#enchantment-rank) using its written order as `<`. Within the expired-enchantment member, use the original active enchantment order.

If still tied, compare stored star-modifier lists, then energy-modifier lists, in application order. Retain stored duplicates and overridden entries.

Compare records lexicographically: stars by `(expiration, value)`; energy by `(expiration, operation, value, reduce-only)`. Shorter tied lists rank first.

Use `turn-or-play < turn-only < until-played < combat-long`, `set < add`, ascending numeric values, and `false < true`.

**Tradeoff:** ordering and [combat-routing equivalence](DESIGN.md#combat-card-routing) can depend on modifier history even when future cost behavior is identical, such as two `−1` modifiers versus one `−2` with the same expiration.

### 6. Origin

Combat-only cards rank before permanent cards and their linked combat instances.

## Identity and rarity ranks

**Curses and Quests:** Bad Luck < Enthralled < Normality < Regret < Debt < Shame < Doubt < Decay < Writhe < Curse of the Bell < Greed < Injury < Quests < Guilty < Spore Mind < Poor Sleep < Ascender's Bane < Folly < Clumsy.

**Quests (alphabetical):** Byrdonis Egg < Dowsing < Lantern Key < Spoils Map.

**Statuses:** Wither < Beckon < Void < Toxic < Infection < Burn < Wound < Soot < Debris < Slimed without replay < Sadness < Dazed < Frantic Escape < Slimed with replay.

**Rarity rank:** Basic < Peck < Trash Heap < Toric Toughness < Common < Other Token < Dingy Dagger (+0/+1) < Uncommon < Other Event A < Rare < Sovereign Blade < Other Event B < Ancient. Other Token includes every Token-rarity card except Sovereign Blade.

| Event tier | Identities |
|---|---|
| Trash Heap | Caltrops, Clash, Distraction, Dual Wield, Entrench, Hello World, Outmaneuver, Rebound, Rip and Tear, Stack |
| Other Event A | Exterminate, Squash, Enlightenment, Feeding Frenzy |
| Other Event B | Byrd Swoop, Dingy Dagger (+2 or higher), God Byrd, Mad Science, Metamorphosis |

## Enchantment rank

Glam < (none = expired enchantment = Spiral = Clone = Imbued) < Momentum (carried bonus = 0) < Soul's Power < Sharp < Tezcatara's Ember < Vigorous < Momentum (carried bonus > 0) < Corrupted < Instinct < Inky < Nimble < Goopy < Adroit < Sown < Slither < Perfect Fit < Steady < Royally Approved < Swift.

Momentum uses the bonus currently carried, including inherited bonus on copies. The expiring enchantments are Glam, Vigorous, Sown and Swift.

## Scope exclusions

Exclude these encounter effects at every stage:

| Effect | Source and scope |
|---|---|
| Smog | Smoggy. |
| Ringing | Ringing. |
| Galvanized | Globe Head's Galvanic; Power cards. |
| Tainted | Infested Prism's Vital Spark; Skill cards. |
| Hex-derived Ethereal | Spectral Knight's Hex. |

**Excluded cards:** Knowledge Demon's menu-only Status cards and multiplayer-only cards.
