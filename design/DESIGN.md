# Seedline — design

**Reading guide:**

Start with [Goals](#goals-and-principles), [Scope](#scope) and [Global rules](#global-rules), which apply across source policies. [Document hierarchy](#document-hierarchy) explains how the rule layers fit together.

[Save/load (SL) compatibility](SL.md) specifies which rules change on reload.

Find source policies in the [Architecture overview](#architecture-overview). Its [dependency paths](#dependency-paths) connect policies to their shared rules and mechanisms; [Generation sharing](#generation-sharing) compares rarity and identity sharing.

See [Reference](#reference) for deviation grading, supporting analysis and rejected alternatives, [Research](../research/README.md) for methods, and [Appendix](#appendix-vanilla-mechanics) for vanilla mechanics.

## Goals and principles

**Goal:** give same-seed runs similar gameplay experiences — rewards, choices and combat challenges — across different routes and decisions. Align corresponding opportunities, such as each run's first shop or third normal-fight reward.

**Fairness principle:** preserve meaningful consequences while minimizing unrelated future gameplay changes.

**Preservation:** retain vanilla gameplay except for deliberate alignment tradeoffs or corrections to unintended behavior.

**Same-seed divergence (歪种):** outcome differences from uncontrolled randomness that make same-seed gameplay experiences diverge, often early or mid-game. Differences caused solely by unequal consumption of intentionally shared sequences are benign, including late-game divergence.

**Batch-order neutrality:** changing click or enumeration order for the same batch must preserve which identities or statuses are affected and the subsequent random state, unless the effect is explicitly order-dependent. This should preserve presentation order and gameplay effects. Separate reward claims on one screen are sequential, not one batch.

### Vanilla deviations

Vanilla deviations are assessed separately for **NoSL** (no save/loading) and **SL** (save/load exploration). See [grading criteria](#deviation-grading) for presentation, noticeability and strategic impact, and [shared deviations](#shared-vanilla-deviations) for effects referenced across policies.

| Grade | Impact |
|---|---|
| **1** | Presentation only. |
| **2** | Unnoticeable and neutral gameplay changes. |
| **3A** | Noticeable and neutral. |
| **3B** | Unnoticeable and non-neutral. |
| **4** | Noticeable and non-neutral. |

Grade modes independently: `NoSL x, SL y` when they differ, `NoSL x` when equal, and `SL x` when only SL is affected.

**Strategy-change notation:** on 3B/4, **↓** means simpler meaningful decisions, **↑** more complex ones; no direct arrow means altered tradeoffs. For SL, parenthesized arrows describe within-room exploration at any grade: `4(↓)` changes strategy while simplifying exploration.

## Scope

Standalone StS2 v0.115.0 (`public-beta`) mod for everyday play, also suited to competition.

Applies to standard and Dread single-player runs with matching seeds, versions and rules, and fully unlocked, unmodded content.

Grant full content within new runs using this mod, preserving profile unlocks and Ascension limits.

**Exclude:** tutorial overrides (including scripted rewards and boss discovery order), unsupported [custom-run modifiers](#custom-run-modifiers), repeat visits to the same event, and content removed by game updates.

**Numerical scope:** exclude negligible probability differences caused solely by rounding or exact sampling boundaries.

**Default difficulty:** Scarcity (Ascension 7+); below A7, use A0–6 probabilities.

**Discussion boundary:** describe base random outcomes and modifier interactions that affect random operations. Preserve modifiers, including eggs, Fresnel Lens and fixed discounts.

## Concepts and terms

Random operations are grouped into:

- **Rewards:** generated reward identities and amounts, including permanent transformation results.
- **Encounter:** selection of affected cards/items, room content, named event options and combat randomness; divided into **Non-combat** and **Combat**.

[Relic Trader](#relic-trader) groups outgoing selection and replacement relics under Encounter.

Policy category and RNG ownership are separate: a reward can use event RNG.

### Document hierarchy

| Section | Owns |
|---|---|
| **Global rules** | Requirements and defaults that constrain all covered systems. |
| **Reusable mechanisms** | Algorithms for implementing policies. |
| **Shared policies** | Rules shared by source policies within a defined scope. |
| **Source policies** | Rules for named sources or source families, including local exceptions. |

Source policies combine local decisions with applicable global and shared rules and may use mechanisms directly. Exceptions remain explicit in the rules that authorize them.

A source policy may cover:

| Component | Describes |
|---|---|
| Intent | Policy-specific priority or tradeoff. |
| Scope | Covered operations. |
| Purpose | What the randomness determines. |
| Generation | How outcomes are produced. |
| Selection | How eligible candidates are chosen. |
| Sharing scope | Which operations share randomness. |
| Addressing | How corresponding opportunities or entries are identified. |
| State | What information is retained, reset or saved. |
| Consumption | When opportunities or entries are consumed. |
| Deviations | Gameplay changes from the baseline. |
| Rationale | Why these choices were made. |
| Baseline | Existing mechanics. |

### Game context

- **Identity:** which card, item, enemy or event it is. For example, Bash and Bash+ share an identity.
- **ID:** an identifying label.
- **Map type:** the map marker; `Unknown` (`?`) may resolve into different room types.
- **Room type:** the resolved room category. Ancients are counted separately in this design. An event can start combat while retaining its map type.
- **Combat:** any battle, including event battles. **Normal fight:** a battle outside the elite and boss categories.

### Items and rewards

- **Generation / acquisition:** generation determines an item; acquisition means receiving it.
- **Card reward offer:** cards offered together for selection, including supplementary cards and alternative bundles. **Card slot:** one position within an offer.
- **Reward skipping:** an acquisition opportunity ends with its reward unclaimed.
- **Direct card addition:** a card added without an identity choice or an opportunity to skip after seeing it.
- **Ordinary relics:** Common, Uncommon, Rare and Shop rarities.

### Randomness and addressing

- **RNG:** random number generator.
- **[Random state](#rng-derivation-and-addressing):** internal information tracking random processes across operations.
- **Purpose:** what the randomness determines, such as selection, ordering or upgrading.
- **Roll:** sampling a random number, or the resulting number.
- **Renewal:** replacement of a clock or Rare threshold with a fresh value.
- **Pool / sequence:** a pool defines candidate identities; a sequence is an ordered collection of entries, such as random values or item identities. Repeated values or identities are distinct entries.
- **Filter:** conditions determining which candidates or entries are eligible.
- **Draw:** retrieving an item or entry from a pool or sequence.
- **Selection:** choosing a candidate, whether by the game or the player.
- **Partitioning:** separation of random state or finite stock by category, such as source, pool or purpose. Random-state partitions may use overlapping pools.
- **Isolation:** separation of randomness between opportunities, such as combats or potion uses. Consumption within one leaves another's assigned rolls or sequences unchanged.
- **Allocation:** finite relic stock assigned to a source and ordered into sequences.
- **Triple sequence:** a card identity sequence consumed in complete consecutive groups of three entries (**triples**).
- **Ordinal:** an opportunity's position within its category. Counts are run-wide unless scoped; scoped counts reset for each scope instance.
- **Logical occurrence / physical copy:** a logical occurrence is a persistent record for one copy; a physical copy is the card currently associated with that record.
- **[Occurrence address](#card-identifiers):** a logical occurrence's source ID, distinct for each copy.
- **[Card key](#card-identifiers):** a persistent card ID for selection and source-based shuffling.
- **Selection key:** a candidate's ID for a selection purpose.
- **[Selection state](#addressing-and-state):** hidden information carried by a logical occurrence that governs its future selection.
- **Routing:** selecting logical occurrences among eligible cards with the same identity and gameplay-relevant status, then associating them with player-selected physical copies.

## Architecture overview

The mod aligns corresponding opportunities across same-seed runs through addresses, shared state for related sources, and isolation of unrelated random operations. A source may use different sharing scopes and state for whether and when a result appears, and for its rarity, identity and attributes.

### Rewards

| Decision area | Policies |
|---|---|
| Relics and chests | [Relic allocation and borrowing](#relics); [chest rewards and advancement](#chests). |
| Potions | [Generation and drops](#potions). |
| Shops | [Shops, Wongos and Courier](#shops-wongos-and-courier). |
| Cards | [Reward offers and Rare timing](#card-reward-offers); [permanent transformations and direct additions](#permanent-transformations-and-direct-card-additions). |
| Other rewards | [Combat gold](#combat-gold); [event-specific rewards](#event-specific-rewards). |

### Encounter

- **Rooms and events:** correlate normal and Spoils Act 2 maps, align unforced `?` resolutions within each act and improve event agreement as eligible pools change.
- **Selection:** selection keys and [persistent selection state](#persistent-clocks) retain alignment across choices. [Routing](#routing) makes clicks on equivalent copies select the same logical occurrence; eligibility histories and position-dependent effects still matter.
- **Combat:** scope setup, enemy behavior and card randomness to each battle. Potion-generated cards and Oil costs use potion-effect ordinals across battles.

#### Non-combat

| Decision area | Policies |
|---|---|
| Rooms and events | [Spoils Map](#spoils-map); [unknown rooms](#unknown-room-resolution); [ordinary events](#ordinary-event-selection); [Lantern Key](#lantern-key); [Ancient offerings](#ancient-offerings). |
| Event selections and trades | [The Future of Potions](#the-future-of-potions-card-type-assignment); [Ranwid relic sacrifice](#ranwid-relic-sacrifice); [Relic Trader](#relic-trader); [Endless Conveyor](#endless-conveyor). |
| Minigames | [Crystal Sphere](#crystal-sphere-minigame). |
| Card and potion selection | [Wing Charm](#wing-charm); [persistent selection](#persistent-selection). |

#### Combat

| Decision area | Policies |
|---|---|
| Setup and enemies | [Combat setup](#combat-setup); [enemy HP](#enemy-hp); [enemy AI](#enemy-ai). |
| Card piles | [Card shuffling](#card-shuffling); [random pile insertion](#random-pile-insertion). |
| Random selection | [Combat cards](#random-combat-card-selection); [Thieving Hopper](#thieving-hopper); [enemy targets](#random-enemy-targets). |
| Generation and effects | [Card generation and transformations](#combat-card-generation-and-transformations); [random energy costs](#random-energy-costs); [random orb types](#random-orb-types); [potion-generated cards](#potion-generated-cards). |

### Dependency paths

| Topic | Reading order |
|---|---|
| Sequence-backed rewards | [Entry addresses](#entry-addresses) → [filtered draws](#filtered-draws) → [rarity and identity sequences](#rarity-and-identity-sequences). |
| Permanent card state | [Card identifiers](#card-identifiers) → [occurrence addresses](#card-occurrence-addresses) → [card keys](#card-keys) → [card lifetime](#out-of-combat-card-lifetime). |
| Combat card state | [Card identifiers](#card-identifiers) → [card keys](#card-keys) → [processing order](#card-processing-order) → [key assignment](#combat-card-key-assignment) → [selection state](#combat-card-selection-state). |
| Clock-based card selection | Permanent or combat card state above → [persistent clocks](#persistent-clocks) → [permanent selection](#persistent-selection) or [combat selection](#random-combat-card-selection). |
| Player-selected cards | Permanent or combat card state above → [equivalence](#card-equivalence) → [persistent clocks](#persistent-clocks) → [routing](#routing) → [out-of-combat](#out-of-combat-card-routing) or [combat routing](#combat-card-routing). |
| Card shuffling | [Card identifiers](#card-identifiers) → [card keys](#card-keys) → [processing order](#card-processing-order) → [key assignment](#combat-card-key-assignment) → [shuffling](#card-shuffling). |

### Generation sharing

Sources sharing a sequence advance a common progression. Separate supplies limit that interference; finite relic allocations can still interact through [borrowing](#borrowing). Ordinal addressing gives opportunities their own randomness, as with initial shop cards.

"Shared" spans each row's named sources or offer category, within the stated partitions. Source policies supply local exceptions.

Rules: [rarity and identity sequences](#rarity-and-identity-sequences).

#### Relics, potions and event-specific rewards

| Sources | Rarity | Identity supply |
|---|---|---|
| [Ordinary relics](#allocation): generic rewards / shop / Courier | Separate source sequences. | Disjoint finite allocations. |
| [Relic Trader](#replacement-relics) | By event ID and reward slot. | Courier allocation. |
| [Potions](#generation): generic rewards / shop / Courier / generating effects | Per-source sequences; generic rewards split standard-weight and uniform-identity modes. | Per-source, per-rarity sequences. |
| [Event-specific rewards](#event-specific-rewards) | Event RNG. | Event RNG. |

#### Card offers and shop cards

| Sources | Rarity | Identity supply |
|---|---|---|
| [Initial shop cards](#stock-and-prices) | Shop ordinal; fixed colorless rarities. | Shop ordinal. |
| [Courier cards](#stock-and-prices) | Per-type sequences; fixed colorless rarities. | Character: per-type, per-rarity sequences. Colorless: per-rarity sequences. |
| [Own-character random-rarity offers](#offer-groups), such as fight rewards and Orrery | Shared luck and thresholds; source Rare odds. | Shared triple sequences, split by offers with or without a Rare; shared extra-Rare sequence for A0–6 replacements. |
| [Own-character fixed-rarity offers](#other-offer-groups) | Requested rarity. | Separate triples per rarity. |
| [Lasting Candy / The Future of Potions](#type-specific-offers) | Candy: source sequences or fixed Rare. Future of Potions: fixed rarity. | Shared own-character Power sequences per rarity (Uncommon/Rare); Future of Potions derives Attack/Skill draws from the vanilla event seed. |
| [Colorless offers: Lead Paperweight / Brain Leech's Rip](#other-offer-groups) | Shared sequence at source odds. | Shared Uncommon/Rare identity sequences. |
| [Other-character offers: Kaleidoscope / Colorful Philosophers / Sea Glass](#other-offer-groups) | Kaleidoscope: event RNG. Others: fixed rarity. | Shared sequences per character and rarity. |
| [Prismatic Gem / Dingy Rug](#prismatic-gem-and-dingy-rug) | Source state. | Gem: separate expanded-pool sequences. Rug: colorless replacements by original entry. Candy: separate colorless Power sequences. |

#### Other card generation

| Sources | Rarity | Identity supply |
|---|---|---|
| [Permanent transformations / direct additions](#permanent-transformations-and-direct-card-additions) | Transformations: no rarity roll. Fried Eel: own sequence; Infested Automaton: event RNG. | One shared uniform identity sequence per pool. |
| [Potion-generated cards](#potion-generated-cards) | No rarity roll. | Uniform draws per potion-type effect batch. |
| [Combat generation / Entropy](#combat-card-generation-and-transformations) | No rarity roll. | Uniform combat-local sequences by group and pool. |

## Global rules

### Preservation defaults

Unless a policy specifies a change, preserve existing behavior, including:

- Source access, pools, eligibility, choices, costs and rewards.
- Offer sizes, selection counts, batch boundaries, duplicate rules, generated attributes and upgrade rules.
- Triggers, effect timing/order, modifiers and presentation.

### RNG derivation and addressing

Random state includes RNG state, sequence contents and positions, opportunity counters, stored rolls and selection priorities.

**Invariant — independent derivation:** new or re-addressed randomness derives from run seed + purpose and sharing-scope IDs + the address components specified by its policy. The same full address reproduces the same roll or sequence; independent purposes use separate derivations and state. Share randomness only where a policy specifies sharing or coupling. Explicitly retained baseline RNGs keep their stated addressing.

Run seed is implicit in local and candidate addresses for new or re-addressed randomness. In design address expressions, `+` means unambiguous composition of components, not arithmetic addition. Sharing scope may be implicit or expressed through the policy's address components, such as sharing group or pool. Use stable IDs rather than display labels; distinguish a sequence's address from its current position.

In RNG addresses, a scoped ordinal denotes `(scope ID, count)`: act-local includes act number; event-local includes event ID.

**Card selection keys:** use [card keys](#card-keys) for post-acquisition selection and routing, subject to [combat-card selection state](#combat-card-selection-state); never use current list position.

### Shared result supply

**Invariant:** when the next draw cannot satisfy a request and comparable requests are expected later in the same sharing scope, prefer resolving it from that supply, accepting shifts to later draws. Don't generate a result only for the current opportunity, which may never appear in other runs.

### Entry addresses

An entry's address is its original source sequence + original entry position, distinguishing occurrences of repeated identities.

**Invariant — stable addresses:** entries retain their original addresses through movement, filtered advancement, [borrowing](#borrowing), removal and return.

**Invariant — presentation-only reordering:** change only display positions, keeping each entry's address, attached random state and group membership with it.

### Opportunity consumption timing

**Invariant — consumption timing:** for operations that consume opportunities, generate results and advance random state only when those results become available to reveal or receive — even if left unrevealed, declined or skipped.

Deferred rewards consume opportunities when they become available, not when the effect creating them is acquired.

**Exception:** [potion effect opportunities](#potion-effect-opportunities) also advance on discard, trade and covered reward skips.

### Saved state

Preserve [vanilla's run-save checkpoints](#run-save-checkpoints). At each checkpoint, save all mod state needed to reproduce subsequent outcomes; restore it before room regeneration.

**Exception:** [Retained observations](SL.md#retained-observations) can constrain retries at the same checkpoint.

## Reusable mechanisms

### Filtered draws

**Main idea:** take the next eligible item without pulling skipped items toward the front of later draws.

**Advancement:** return the first eligible entry, then move each later eligible entry to the preceding eligible position. Ineligible positions remain unchanged. For example, if eligible entries `A`, `B`, `C`, ... occupy positions 2, 6, 8, ..., return `A`, move `B` to 2, `C` to 6, and so on.

**Method — deferred advancement:** perform the advancement on demand for infinite sequences and finite relic allocations.

Markers record pending advancements and freeze eligibility conditions at the original draw, including batch exclusions and state-dependent restrictions; the current draw still enforces current eligibility.

- **Filtered draw:** return the first eligible entry and replace it with a marker for its filter.
- **Marker resolution:** move the next eligible entry after it into the marker's position. Leave the same filter's marker at the supplying position. Resolve markers only when encountered by forward draws or recursive marker resolution.
- **Unfiltered draw:** resolve any front marker, then return the entry and remove the drawn position.

**Marker collisions:** when a draw using filter `Y` encounters a marker for filter `X`, resolve that marker first.

- If the resolved entry fails `Y`, retain it at the marker's former position and continue searching for `Y`.
- If it satisfies `Y`, return it and place a marker for `Y` there. The marker for `X` remains at the supplying position, representing an advancement of `X` followed by an advancement of `Y`.

Apply the rule recursively to further collisions, including identical filters: two advancements require two markers.

If an allocation has no eligible entry to resolve a marker after [borrowing](#borrowing), expire that marker, then continue the draw.

### Relic tail draws

Scan stored positions backward, skipping every marker and ineligible entry. Remove the first eligible relic.

### Fixed selection priorities

**Scope:** one choice or batch per run within each sharing scope.

Calculate each candidate's independent uniform priority `U_i ∈ (0, 1)` only at the selection opportunity, from purpose + sharing scope + selection key. Select the lowest eligible priorities.

**Weighted single choice:** among candidates with weight `w_i`, select the lowest `-ln(U_i) / w_i`. Selection probability is `w_i / Σw`. Fixed relative weights preserve survivors' ranking when candidates are removed.

**Coupling limit:** for single selections from nested sets of two and three selection keys, shared independent priorities select the same key with maximal probability `2/3`. Different selection keys can reduce agreement.

### Opportunity-specific selection priorities

Apply [fixed-priority sampling](#fixed-selection-priorities) afresh per opportunity. Derive priorities from purpose + opportunity address + selection key, excluding candidate sets and list positions.

### Pair-priority assignment

Assign candidates to distinct slots.

Derive independent uniform priorities from purpose + sharing scope + candidate ID + slot ID. Repeatedly assign the lowest-priority available pair, then remove its candidate and slot. Break ties by candidate ID, then slot ID.

### Persistent clocks

**Main idea:** for uniform occurrence selection across opportunities, retain exponential clocks and correct eligible survivors after each random selection. The [persistent-selection](#persistent-selection), [combat-selection](#random-combat-card-selection) and [combat-card routing](#combat-card-routing) policies specify sharing and local clock rules.

**Address and state:** each logical occurrence starts with a clock `e_i = -ln(U_i)`, with independent `U_i ∈ (0, 1)` derived from purpose + sharing scope + selection key.

Where renewal uses a per-occurrence count, derive each independent roll from purpose + sharing scope + selection key + renewal count.

**Selection and update:**

1. Select the eligible occurrence with the smallest clock, `m`.
2. On commitment, consume its clock and subtract `m` from every unselected eligible survivor. Ineligible occurrences retain their clocks without subtraction or renewal.

Policies define when and how to renew consumed clocks from the same distribution.

**Batches:** take an unordered uniform sample of `k` distinct occurrences from a fixed eligible set.

1. Select the `k` smallest pre-selection clocks.
2. Subtract the `k`-th smallest pre-selection clock from every unselected eligible survivor once.
3. Consume each selected clock once.

Commit from one eligibility snapshot, independently of UI click/enumeration order. Effects with intentionally sequential eligibility changes retain that distinction.

A player action does not advance a gameplay selector's clocks merely because it changes membership; routing has its own scope. Fixed-target and explicit affect-all effects also consume no selection clocks.

**Rationale and limit:** the exponential memoryless property preserves uniform selection probabilities while retaining the relative order of jointly participating survivors. This does not preserve one global ranking across different eligibility histories. For example, let `A`, `B`, `C` have clocks `0.5`, `0.6`, `0.7`: if only `A` and `C` participate and `A` is selected, the surviving `C` now outranks the inactive `B`.

### Routing

**Scope:** [out-of-combat](#out-of-combat-card-routing) and [combat](#combat-card-routing) operations on player-selected cards. These policies define equivalence and operation sharing.

Use [persistent clocks](#persistent-clocks) to select a logical occurrence, then associate it with the clicked equivalent copy. This makes hidden-state selection independent of which copy is clicked. An already randomly selected logical target bypasses routing.

**Routing boundary:** preserve display order. Apply effects at the clicked copies' pile positions and follow the source's movement and ordering rules. For example, Hologram removes the clicked discard entry, and All for One later reads the remaining entries in discard order.

**Batch association:** capture presentation order with the eligibility snapshot. Only classes containing a clicked copy participate in reassignment and routing-clock updates.

1. In each participating class, pair selected occurrences in ascending pre-selection routing-clock order with clicked copies in presentation order.
2. Assign each participating class's remaining logical occurrences in address order to its unclicked copies in presentation order.
3. Apply effects after selection is complete.

Commit the association permutation and clock update with the action. Renew each selected routing clock once if its logical occurrence survives, using its per-occurrence renewal count. Singleton and whole-class player selections follow this rule.

## Shared policies

### Addressing and state

**Selection state:** an occurrence's address, card key and any local selection keys, [clocks and renewal counts](#persistent-clocks).

#### Card identifiers

These identifiers belong to the logical occurrence. [Routing](#routing) can associate that occurrence with a physical copy.

| Identifier | Role |
|---|---|
| [Occurrence address](#card-occurrence-addresses) | Identifies the logical copy and its source. |
| [Card key](#card-keys) | Persistent ID that can serve as a selection or shuffle key. |
| [Selection key](#rng-derivation-and-addressing) | Identifies the card for selection randomness. |
| [Shuffle key](#priority-assignment) | Identifies the card for shuffle randomness. |

#### Shared addresses

##### Event addresses

Event ID defines event-local scope. Retained [event RNG](#event-and-encounter-identities) follows baseline seeding.

**Exception:** Neow relics using event RNG derive independent streams from `purpose = Neow relic` + relic ID.

##### Combat addresses

Ordinary combats use combat category + act-local combat ordinal + encounter ID, with separate normal-fight, elite and boss counters.

Event-created battles outside ordinary encounter lists use event-local battle ordinal + encounter ID, leaving ordinary combat counters unchanged.

Combat-local random state derives from purpose + combat address and resets each combat. The [steering deviation](#future-steering-loss) applies where this removes cross-combat outcome steering.

##### Enemy occurrence addresses

An enemy's address is source-local spawn ordinal + creation index, stable for its lifetime.

Initial enemies use the [combat address](#combat-addresses) as their source; summons/replacements use the summoning/replaced occurrence.

One spawn opportunity covers the initial lineup or one summon/replacement trigger; number its enemies in vanilla creation order.

Revivals retain their occurrence; summons and replacements start new occurrences.

##### Card occurrence addresses

Out-of-combat operations follow the [lifetime rules](#out-of-combat-card-lifetime); combat cards follow [combat-card selection state](#combat-card-selection-state).

Cards with generation entries use their [entry addresses](#entry-addresses). Other cards use source opportunity address + copy index. Assign indices in the [card processing order](#card-processing-order) after establishing gameplay properties, with a distinct index for each equivalent copy. Treat the starting deck as one initial source opportunity.

Bing Bong and Hoarder copies use granting-source ID + triggering card key + per-source, per-occurrence trigger ordinal + copy index.

#### Card keys

The `m` cards acquired from a card reward offer receive keys `O/1…O/m`, using its [offer address](#reward-offer-addresses) `O`.

Assign keys after picks commit and before deck-add hooks, using [pair-priority assignment](#pair-priority-assignment) with `purpose = card-key assignment` + `O`: card ID + copy number → key number. Number same-identity copies across the full offer in entry order before presentation swaps.

Other new permanent cards use occurrence addresses; returns follow [lifetime rules](#out-of-combat-card-lifetime).

#### Out-of-combat card lifetime

**Scope:** out-of-combat card operations for [persistent selection](#persistent-selection) and [routing](#out-of-combat-card-routing), using [card occurrence addresses](#card-occurrence-addresses).

| Operation | Occurrence and selection state |
|---|---|
| Acquire a generated card | Retain its occurrence address and initialize selection state from its [card key](#card-keys). |
| Move, temporarily store, or recreate the physical object for an existing occurrence | Retain the logical occurrence and its selection state. |
| Change status or eligibility | The change itself preserves the occurrence and its selection state through equivalence-class splits and merges, subject to [upgrade/downgrade refills](#permanent-upgrades-and-downgrades). |
| Copy a card | Create a new occurrence and selection state from the granting source. Consume no routing clocks. |
| Permanently remove or combine cards | Retire the selected logical inputs. |
| [Transform a card](#permanent-transformations-and-direct-card-additions) | Retire the original and initialize replacement selection state. |

#### Combat-card key assignment

**Scope:** combat-start selection keys and shuffle keys.

Assign each logical occurrence either the [card key](#card-keys) or a priority-sequence ID + position, using the first applicable row:

| Cards | Acts 1–2 | Act 3 |
|---|---|---|
| Defend and earlier processing order categories | First sequence, least useful first. | Same. |
| Cards eligible for source-based assignment below | Source-based keys below. | Second sequence, most useful first. |
| Remaining cards | Second sequence: permanent cards in acquisition order, followed by new combat occurrences in creation order. | Both rows combined, most useful first. |

**Rationale:** these directions anchor the least-useful cards in the first sequence and the most-useful cards in Act 3's second sequence.

Number acquisition batches across the run and creation batches within each combat; order cards within each batch by [card processing order](#card-processing-order).

Each committed unordered selection or grant forms one acquisition batch, including triggered copies; returning occurrences keep their original batch, while copies triggered by the return join the return batch.

On removal from the permanent deck, including transformation and Amalgamator's combining, freeze the card's own ordering properties and retain its entry through run end. Include retained entries in combat-start and opening-shuffle key assignment with the same shared combat-start modifiers as live cards, but not in the shuffled pile.

**Rationale:** this prevents removal alone from shifting survivors' assignments. Additions and rank changes can still shift sequence positions.

Retain Thieving Hopper's stolen-card entry until recovery, then replace it with the returning occurrence. Pael's Tooth's stored cards retain no entries.

##### Source-based assignment — Acts 1–2

Use [card keys](#card-keys) for:

- Starting Basics, including Replay-promoted Strikes and Defends.
- New reward cards, including supplementary cards and bundles.
- Cards purchased from initial shop stock or Courier restocks.
- [Transformations and direct additions](#permanent-transformations-and-direct-card-additions) with shared generation entries, allowing only unfiltered, rarity-only or transformation-filter-only generation.
- Bing Bong and Hoarder copies triggered by the initial acquisition of any card above.

Other copies, including return-triggered copies, enter the remaining group.

#### Combat-card selection state

For combat [selection](#random-combat-card-selection) and [routing](#combat-card-routing), except [large decks](#large-decks), use combat-local [persistent clocks](#persistent-clocks) with one fixed selection key per occurrence. Use a separate per-occurrence renewal count within each sharing scope.

**At combat start:** before selection effects, initialize each card's selection key using [combat-card key assignment](#combat-card-key-assignment), treating Innate cards as ordinary.

**During combat:** take the first applicable key for a new occurrence:

| Card source | Selection key |
|---|---|
| Identity drawn from a generation sequence | Original [sequence entry address](#entry-addresses). |
| Fixed token creation | Token ID + its creation ordinal in this combat. Count each new token of that identity admitted to combat once across all granting sources. |
| Other grants | Granting-source ID + committed grant ordinal within that source for this combat + copy index. Copies of the source share its count. Assign batch indices in [processing order](#card-processing-order). |

Pile movement and status or eligibility changes themselves preserve keys, clocks and renewal counts. A copy starts fresh. A transformation retires the input's combat state and initializes the replacement under the rules above.

### Potion effect opportunities

**Scope:** [potion-generated cards](#potion-generated-cards) and [Snecko Oil costs](#random-energy-costs).

Each potion type has its own run-wide effect ordinal:

| Action | Ordinal advancement |
|---|---|
| Committed use, even when no rolls occur | Advance once. |
| Discard or trade | Advance once. |
| Skip a potion reward on the reward screen, or click one blocked by Sozu | Advance once per unacquired reward. |
| Acquire | None. |

**Cauldron exception:** Each potion offered by Cauldron grants one exemption for its type. Each exemption prevents one advance of that type's effect ordinal. Unused exemptions expire at next-room entry.

**Vanilla deviation — SL 4(↑):**  discarding, trading or skipping potions can reroll the next same-type potion's results. Preserving favorable randomness for later combats therefore requires picking up and keeping other same-type potions.

### Rarity and identity sequences

**Main idea:** align successive opportunities for the same kind of item across routes, with independent sharing scopes and sequence state for rarity and identity.

**Scope:** relics, potions, cards, permanent transformations and covered direct additions.

When a source rolls rarity, consume one value from its **rarity-roll sequence**; fixed-rarity requests consume identity only. Source policies specify sharing and RNG exceptions; [generation sharing](#generation-sharing) summarizes them.

Use the per-rarity **identity sequence** when available. Otherwise, use the pool's sequence, filtering by rarity when requested.

Use [filtered draws](#filtered-draws), including for shop-batch duplicate filtering. Exceptions are [relic tail draws](#relic-tail-draws) and [Wongos's identity removal](#wongos). Filtering consumes no additional rarity rolls. Skipped entries remain available to eligible draws and borrowing.

**Generation and lifetime:** potion/card identity and rarity-roll sequences generate on demand indefinitely, using independent RNGs for the specified source and pool partitions. Each newly generated potion/card identity entry is an independent uniform draw with replacement from its sequence's pool unless the source specifies otherwise, such as weighted or grouped generation. Only finite relic allocations [borrow](#borrowing).

Triple sequences retain each slot's rarity while rejecting duplicate identity candidates within that triple during generation. Other card sequences apply source-required duplicate exclusions through filtered draws.

### Card selection and processing

#### Large decks

For decks exceeding 2,000 cards at combat entry, retain vanilla shuffling, random combat-card selection, and player-choice handling for that combat.

#### Card equivalence

Equivalence requires the same identity and gameplay-relevant status. Hidden selection state and pile position do not split a class.

**Invariant — equivalent copies:** selecting different equivalent copies preserves identity/status-level outcomes, apart from position-dependent effects. [Routing](#routing) enforces this for covered player choices.

#### Out-of-combat card routing

**Out-of-combat equivalence:** compare card identity, upgrade level, enchantment identity/amount, and applicable persistent progress: Genetic Algorithm's `IncreasedBlock`, The Scythe's `IncreasedDamage`, Show Off's `IncreasedAim`, Dowsing's `RoomsEntered`, and Guilty's `CombatsSeen`. Omit redundant current-value fields, change history, acquisition metadata, Spoils Map's additional fields and Mad Science's type/rider configuration within the supported scope. Baseline: [persistent card state](#card-state-and-selection).

For the out-of-combat operations below, sources share [routing clocks](#routing) by operation and card identity:

| Routing scope | Operations |
|---|---|
| Upgrade | Upgrades to player-selected cards, including Pael's Tooth's initial selection. |
| Enchant | Enchantments on player-selected cards, across enchantment types and amounts. |
| Permanent removal | Removal, transformation and Amalgamator's combining. |

Sharing the removal scope aligns surviving originals after [input retirement](#out-of-combat-card-lifetime).

#### Combat-card routing

Use [routing](#routing) for each player selection of an existing combat card. Only copies available for that choice participate. Follow [combat-card selection state](#combat-card-selection-state).

Partition routing clocks by card identity. Play, discard, exhaust, retrieval into hand, upgrade, enchantment and transformation each share one routing scope across granting sources. Other choices use the choice purpose and granting source as their scope, including Thinking Ahead's return to the top of the draw pile.

Use the operation performed directly on the selected card. The Hermit uses exhaust for Curses and discard otherwise.

Use [card processing order](#card-processing-order)'s state comparisons for equivalence, excluding origin rank; include consequential pending effects on particular copies.

**Permanent-deck correspondence:** group Genetic Algorithm, The Scythe, Show Off and Goopy copies by their exact linked permanent-deck occurrence, with a separate group for combat-only copies. While Thieving Hopper's steal is pending, apply this grouping to every card identity.

Within each equivalence class, route the logical occurrence as a unit, including its selection state, shuffle assignment, [Oil hand-entry assignment](#random-energy-costs), copy relationships and any deck link outside the protected cases above. Keep live references with their logical targets.

**[Reroll loss](#within-room-reroll-loss):** equivalent-copy clicks select the same hidden state for later combat selection, shuffles and Oil costs.

#### Card processing order

Apply the [identity and gameplay-relevant status ranking](CARD_ORDER.md) to random-operation processing of unordered card batches. Source policies specify applicable comparisons.

Order tied existing occurrences by ascending [occurrence address](#card-occurrence-addresses), keeping their state attached.

Preserve display order and intentionally sequential effects; reward offers use their entry order before presentation-only swaps.

#### Transformation batches

A transformation batch comprises the originals selected together.

Generate replacements for selected originals in [identity-only order](CARD_ORDER.md#identity-only-order). Within each input identity, pair replacements in generation order with originals in pre-transformation presentation order.

### Shared vanilla deviations

#### Future steering loss

**Vanilla deviation — SL 4↓(↓):** fewer planning decisions based on steering later outcomes through earlier random consumption. For example, [combat-local random orbs](#random-orb-types) prevent arranging a favorable orb sequence for the next battle.

Applies implicitly wherever this definition holds.

#### Within-room reroll loss

**Vanilla deviation — SL 3A(↓), unless locally graded SL 4(↓):** some actions no longer change a room's random outcomes:

- Other random effects, forced selections or failed operations.
- Action/enumeration order or equivalent-copy choices.

#### Changed eligible-set alternatives

**Vanilla deviation — SL 3A:** preserving each selection's probabilities can still change the outcomes available when SL explores different eligible sets. Alternatives may improve or disappear.

## Source policies — Rewards

### Relics

#### Allocation

Construct disjoint generic-reward, shop and Courier allocations once, targeting **45% / 35% / 20%** of each Common/Uncommon/Rare pool. Include shop-ineligible relics. Use these fully unlocked counts:

| Rarity | Generic rewards | Shop | Courier |
|---|---|---|---|
| Common | 12 | 9 | 5 |
| Uncommon | 14 | 11 | 7 |
| Rare | 17 | 13 | 8 |

Each source has one rarity-roll sequence, generated on demand indefinitely, and independently advancing, shuffled identity sequences per rarity. The shop also has one shuffled sequence containing all Shop-rarity identities.

Without [borrowing](#borrowing), generic reward opportunities must eventually expose every still-eligible entry, and other sources' multi-choice offers must preserve unchosen generic entries.

#### Source classification

By default, hidden random relic rewards use the generic rewards source, including paid rewards and relic-triggered grants. Classify deferred rewards separately from their granting relic.

**Vanilla deviation — SL 4↑:** generic relic grants in events can reveal exact next relic reward; vanilla only reveals next identity of a rarity.

#### Borrowing

**Alignment boundary:** source-partitioning guarantees exclude borrowing's effects. Final fallback requires no alignment.

When the requested rarity has no eligible local entry, borrow from another source's allocation of that rarity using a [tail draw](#relic-tail-draws). Courier borrows from generic rewards, then shop; generic rewards and shop borrow from Courier, then the remaining source.

Apply borrowing during [marker resolution](#filtered-draws). Append borrowed entries locally before resolving the draw or marker, placing no marker in the donor allocation.

**Final fallback:** from the requested rarity onward in Shop → Common → Uncommon → Rare, try local entries then same-rarity borrowing.

Before advancing rarity or returning Circlet, scan local then donor allocations in borrowing order, backward within each, for [chest markers carrying an entry](#relic-advancement) eligible for the reward request, removing the marker.

Return Circlet if all fail; make no additional rarity roll.

Baseline: [relic bags](#relic-bags).

### Chests

#### Reward generation

On entering a nonempty chest room, advance the chest ordinal once and generate both gold and relic rewards.

- **Gold:** generate base gold from the chest ordinal, independently of combat gold.
- **Relic:** consume one generic rarity-roll entry, derive the [marker-lifetime roll](#finite-lifetime-chest-markers), and exclude the drawn identity from later chests.

Silver Crucible's empty chest room generates neither reward and leaves the chest ordinal unchanged.

#### Relic advancement

**Intent:** spread acquisition's character-specific probability increase across later positions.

Draw the next eligible non-character-specific relic from the generic identity sequence for the rolled rarity. Replace a drawn sequence entry with a [finite-lifetime marker](#finite-lifetime-chest-markers).

- **Acquire:** retire the relic; the marker disappears at expiry, compacting survivors.
- **Skip the relic:** save the drawn entry with the marker as its **carried entry**; at expiry it replaces the marker as a relic entry.

Resolve the choice before expiry, including `x = 0`. Permanent ineligibility or acquisition elsewhere clears the carried entry, preserving the marker's lifetime.

Circlet rewards bypass markers and leave stock unchanged whether acquired or skipped.

##### Finite-lifetime chest markers

Use the [filtered-draw advancement and collision rules](#filtered-draws). A chest marker expires immediately at `x = 0` or when its resolution exhausts eligible supply after borrowing. Each transfer decrements `x` and moves the marker to the supplying position. Collisions preserve each marker's lifetime and carried entry.

**Lifetime:** use `x = floor(u * S)`, with uniform `u` in `[0, 1)` addressed by `purpose = marker lifetime` + rarity + nonempty chest ordinal. Use the delivered rarity, including fallback.

Before recording the offer, `S` counts currently available, chest-eligible non-character-specific identities of that rarity across the generic, shop and Courier sequences, including the drawn entry. Exclude previous chest offers and consumed entries, including unbought shop displays.

Other-source consumption can shorten future marker lifetimes; existing lifetimes remain fixed.

**Alignment:** with identical subsequent draw requests and eligibility, and no borrowing, acquire and skip share the future sequence until expiry.

**Vanilla deviation — NoSL 2:** chest-marker lifetimes can slightly change later character-specific reward probabilities ([analysis](#chest-marker-probabilities)).

Baseline: [chest mechanics](#shops-chests-and-relic-events).

### Potions

Potion copies carry no persistent selection state; use, discard and trade affect the selected copy, preserving slot-dependent outcomes.

#### Generation

Separate **generic rewards**, **shop**, **Courier** and **potion-generating effects**. Generic rewards combine combat, event and other grants regardless of cost; generating effects cover Alchemize, Entropic Brew and Delicate Frond, including outside combat.

Each source has Common/Uncommon/Rare identity sequences over the full eligible pool and a [standard-weight rarity sequence](#potions-1). Generic uniform-identity rewards use a separate rarity sequence weighted by eligible identity counts, sharing the identity sequences.

**Consumption:** direct inventory grants advance rarity and identity state only for acquired potions, including partial batches. Offers follow [consumption timing](#opportunity-consumption-timing), even if unclaimed. Preserve failure feedback.

**Batches:** consume per potion and retain [source duplicate rules](#potions-1); regrouping `A | BCD` yields `ABC | D`, subject to filtering.

**[Reroll loss](#within-room-reroll-loss) — SL 4(↓):** Alchemize with full slots can no longer bypass an unwanted potion.

**Vanilla deviation — SL 4:** Brew/Frond generation can now reroll later Alchemize potions, and vice versa.

#### Drop checks

Derive each drop-check roll from the drop-check ordinal.

**White Beast Statue:** freeze the drop-check ordinal and probability; forced rewards still advance generic potion generation.

### Shops, Wongos and Courier

#### Stock and prices

- **Initial cards:** generate card identities and random rarities by shop ordinal.
- **Card rarity:** initial and restocked character cards use [vanilla shop base chances](#card-reward-offers-1) plus a [calibrated fixed offset](#rarity-calibration) of `0` at A7+ and `+0.018` at A0–6.
- **Courier cards:** character cards use per-type rarity sequences and per-type, per-rarity identity sequences; colorless cards use per-rarity identity sequences.
- **Sale slot:** derive independently from shop ordinal.
- **Base prices:** derive from `purpose = base price` + [entry address](#entry-addresses) for initial stock and Courier restocks. Initial shop cards use shop ordinal + slot as their entry address.

**Alignment boundary:** eligibility changes, including [relic floor cutoffs](#relic-bags), can weaken stock alignment.

**Vanilla deviation — NoSL 3B↓:** fixed shop rarity offsets remove recent combat rarities' influence on shop Rare odds and change Rare clustering.

**[Reroll loss](#within-room-reroll-loss):** restocks through interleaved purchase categories and effects, and prices through unrelated purchase order.

Baseline: [shop mechanics](#shop-and-courier-rng).

#### Wongos

The featured Rare uses shop stock. Suppress generation when unaffordable.

**Identity removal:** for the featured Rare and Common purchase, resolve encountered markers normally, then remove the first shop-eligible entry from its source without placing a new marker. For the Common purchase, this retains [vanilla's promotion of skipped identities](#relic-bags) in generic stock.

**Vanilla deviation — NoSL 2:** the featured Rare no longer increases shop-ineligible Rares' chances in later generic rewards.

Baseline: [Wongos offers and rewards](#shops-chests-and-relic-events).

### Card reward offers

**Scope:** initial generation and reachable rerolls for the offer groups below.

Own-character random-rarity offers simulate Rare positions separately from card identity generation. Sharing card sequences across sources keeps cards together when Rare timing changes which source offers them.

#### Offer groups

Upgrade rules and the number taken leave identity sharing unchanged.

Own-character random-rarity offers share [luck and thresholds](#luck-and-rarity-offset), [non-Rare and rare-bearing triples](#offer-sequences), and [A0–6 extra Rares](#a06-multiple-rares):

| Rare odds | Sources and offer size |
|---|---|
| Normal-fight chance with the shared combat offset. | Normal fights, Dream Catcher, Prayer Wheel and The Hunt in normal fights: three-card offers. |
| Elite chance with the same combat offset. | Elites and The Hunt in elite combats: three-card offers. |
| Base Rare odds without the combat offset. | Orrery: five three-card offers; Lost Coffer: one; Trial's Nondescript Guilty: two. Brain Leech's Share Knowledge: choose one of five, using [supplementary cards](#supplementary-cards). |

##### Other offer groups

| Offers | Rarity and identity supply |
|---|---|
| Own-character fixed Rare | Separate Rare triple sequence; one triple per offer: non-final bosses, White Star, The Hunt's delivered boss rewards, Hefty Tablet, Glass Eye and Crystal Sphere. |
| Own-character fixed Common / Uncommon | Separate triple sequence per rarity. Glass Eye consumes two triples per rarity; Crystal Sphere one. Common exceptions: [Room Full of Cheese](#supplementary-cards), [Scroll Boxes](#scroll-boxes). |
| Colorless: Lead Paperweight / Brain Leech's Rip | Shared rarity-roll sequence using vanilla normal-fight [base Rare odds](#card-reward-offers-1), otherwise Uncommon, with shared Uncommon/Rare identity sequences. |
| Other-character | Kaleidoscope uses event RNG for character and rarity; Colorful Philosophers / Sea Glass request fixed rarities. Share Common/Uncommon/Rare identity sequences per character. |

Colorless and other-character rewards consume individual entries across batch sizes.

##### Type-specific offers

Lasting Candy and The Future of Potions share own-character Uncommon and Rare Power identity sequences, consuming individual entries.

- **Lasting Candy:** separate normal-fight and elite rarity sequences at source base odds, with unavailable-rarity fallback; boss and qualifying Big Game Hunter elite triggers request Rare.
- **The Future of Potions:** request the option's rarity; Attack/Skill identities use sequences derived from the vanilla event seed, partitioned by rarity and type.

#### Offer procedure

For own-character random-rarity offers, simulate Rare positions excluding cards added by modifiers such as Lasting Candy.

1. Simulate three slots (all five for Brain Leech's Share Knowledge) under [Rare timing and delivery](#rare-timing-and-delivery), recording delivered Rare positions.
2. Consume the next [rare-bearing triple](#offer-sequences) if a Rare was delivered, otherwise the next non-Rare triple. This supplies the initial card identities and Common/Uncommon rarities.
3. Append any [supplementary cards](#supplementary-cards), then apply [A0–6 extra-Rare replacements](#a06-multiple-rares) where applicable.

Apply reward enchantments after replacements, then [swap](#presentation) the Rares generated for the simulated slots into their recorded positions.

#### Reward offer addresses

Address each card reward offer before presentation:

| Reward offer | Offer address `O` |
|---|---|
| Backed by one shared triple | Triple sequence address + triple index. |
| Other rewards starting with a generation-sequence entry | First offered entry's original address. |
| Event-only rewards, including Scroll Boxes' triple-Claw branch | Source opportunity address + reward-choice ordinal within it + reroll ordinal. |

Scroll Boxes' ordinary bundles use their Common triple's offer address. Sea Glass's three batches form one offer; Lasting Candy joins its parent offer.

#### Upgrade rolls

At the source's random upgrade check, use a uniform `[0, 1)` roll derived from `purpose = upgrade` + the card's [entry address](#entry-addresses).

Baseline upgrade chances: [card rarity and upgrades](#card-reward-offers-1).

#### Rare timing and delivery

**Scope:** the three own-character random-rarity [offer groups](#offer-groups).

##### Luck and rarity offset

**Luck state:** consists of accumulated luck `L` (starting at zero), the threshold `T = -ln(U)`, and at A7+ a pending-Rare flag. Derive each uniform `U ∈ (0, 1)` from purpose + threshold renewal count. The combat offset `o` starts at `-0.05`.

**Per slot:** process card slots in order. Each adds `-ln(1 - p)` to luck, where `p` is its Rare probability:

- Slots using normal-fight or elite rarity rules use `max(0, base Rare chance + o)` with the shared combat offset.
- Slots using base Rare odds without the combat offset neither read nor modify `o`.

**Rare delivery:** subject to the difficulty-specific cap below, a slot reaching the threshold becomes Rare. Reset luck to zero, discard the overshoot and renew the threshold.

**Combat offset updates:**

- Non-Rare slots using normal-fight or elite rarity rules add `0.005` (`0.01` without Scarcity), capped at `0.40`. Zero-probability slots still grow the offset while adding no luck.
- A delivered Rare in either group resets the offset to `-0.05`.
- Boss rewards (including White Star and The Hunt's boss rewards) reset the offset to `-0.05`, preserving luck and sequence state.

**Rationale:** before deferral, exponential thresholds preserve the supplied waiting probabilities: `P(no Rare through n slots) = exp(-sum(-ln(1 - p_i))) = product(1 - p_i)`.

**Competition effect — luck coupling:** for three-card offers with equal starting luck state and offset, an elite leaves more luck than a normal fight if neither delivers a Rare. The lead survives boss rewards; with equal later increments, the elite branch reaches the shared threshold no later. This guarantee ends when either branch delivers a Rare.

##### A7+: one Rare per offer and deferral

Cap each offer at one Rare. If a later slot reaches the next threshold:

- Set the pending-Rare flag.
- Treat suppressed slots as non-Rare for applicable offset updates.

**Pending delivery:** in later offers, deliver the pending Rare at the first simulated slot with positive Rare probability instead of its ordinary check. Clear the flag and apply the [delivery and offset rules](#luck-and-rarity-offset), then process remaining slots normally. Zero-probability slots keep the flag and apply normal non-Rare offset growth.

Delivery follows offer generation order, including extra offers and rerolls, and can wait across acts.

**Vanilla deviation — NoSL 2:** elite and fixed-odds offers never contain multiple Rares. **Frequency:** about one multi-Rare offer per 500 runs in the [A7+ calibration](#rarity-calibration).

**Vanilla deviation — NoSL 2:** if an offer would contain three or more Rares, only one additional Rare is offered later. **Frequency:** much rarer than the previous deviation (qualitative judgment).

##### A0–6: Rare delivery

Deliver every threshold crossing immediately.

#### Offer construction

##### Offer sequences

Own-character random-rarity offers use two triple sequences independent of the luck thresholds. The **non-Rare sequence** supplies three Common/Uncommon cards per triple; the **rare-bearing sequence** supplies a Rare followed by two Common/Uncommon cards before presentation swaps.

##### Uncommon probabilities

Use these Uncommon probabilities for each Common/Uncommon entry, except for the opening triples:

| Difficulty | Non-Rare offers | Rare-bearing companions |
|---|---|---|
| A7+ | 38% | 39% |
| A0–6 | 40% | 40.5% |

These rounded rates approximate expected displayed Uncommon totals in the [three-act calibration](#rarity-calibration).

**Opening triples:** the first two non-Rare triples in the run use [vanilla's per-slot probabilities](#card-reward-offers-1) for two consecutive normal-fight offers after an offset reset, conditional on no Rare. At A0–6 these are **35%, 36%, 37%**, then **37/99, 37/98, 37/97**.

These triples follow shared consumption across sources.

**Rationale:** these entries approximate an Act 1 opening of two normal fights. Later-act openings are covered by the average calibration.

**Vanilla deviation — NoSL 2:** shared rates change Uncommon frequencies across sources and routes, including removing elites' advantage (about 0.14 Uncommons per three-card non-Rare offer near zero starting offset).

##### Supplementary cards

**Brain Leech — Share Knowledge:** generate two additional Common/Uncommon cards with event RNG, excluding identities already in the offer. Use the [Uncommon-probability table](#uncommon-probabilities) according to whether a Rare was delivered.

**Room Full of Cheese — Gorge:** use one Common triple and generate the remaining five Common cards with event RNG.

##### A0–6: multiple Rares

Own-character random-rarity offers share one extra-Rare identity sequence per character, independent of fixed-Rare triples. For an offer with `k >= 1` Rares, draw `k - 1` entries from this sequence, excluding the original Rare and earlier extra Rares.

Replace the first Common in offer entry order, or the first Uncommon if no Common remains, for each extra Rare. Apply this across the entire offer, including Brain Leech's two event-generated cards: `R,U,U | C,C` becomes `R,U,U | R,C` for two Rares. Replaced companions remain consumed.

**Replacement state:** identity and [upgrade roll](#upgrade-rolls) come from the new Rare entry. Retain the replaced slot's Wing Charm priority or supplementary-card membership and its offer address.

**Tradeoff:** prior Rare counts and companion composition can weaken alignment between offers built from the same triple.

**Vanilla deviation — NoSL 2:** Common-first replacement favors Uncommon companions in multi-Rare offers. **Frequency:** rare — about **2% of vanilla elite offers** in the [A0–6 calibration](#rarity-calibration).

##### Presentation

For own-character random-rarity offers, swap the original Rare, then extra Rares in draw order, into the simulated Rare positions in ascending slot order.

For Brain Leech's non-Rare Share Knowledge offers and Room Full of Cheese's Gorge offers, uniformly shuffle [display order](#entry-addresses) after reward modifiers using event RNG.

##### Scroll Boxes

Resolve Defect's two independent 1% [triple-Claw substitution checks](#card-reward-offers-1) with event RNG before drawing Common sequence entries. Non-Defect offers follow the no-substitution branch.

- **No substitution:** consume one Common triple. It supplies both Common cards in bundle one and the first Common card in bundle two; generate the remaining Common and both Uncommons with event RNG.
- **Triple-Claw exception:** if either bundle is replaced, generate any remaining ordinary bundle entirely with event RNG.

#### Rerolls

Generate reachable rerolls using the source's [offer group](#offer-groups) and, where applicable, [offer procedure](#offer-procedure), drawing unused entries from that group's sequences, including [expanded pools](#prismatic-gem-and-dingy-rug).

Rerolls of Kaleidoscope's Neow offers are unreachable.

#### Prismatic Gem and Dingy Rug

Preserve [vanilla pool-modification restrictions](#card-reward-pool-modification). Changing pools preserves luck state and opening-triple progression.

**Prismatic Gem:** before Rug's additions, use independent sequences when Gem expands the eligible pool and existing sequences otherwise. Retain the source's triple or individual-entry draws, including Power sequences for Lasting Candy.

**Tradeoff:** Gem sacrifices alignment with the unexpanded pool to avoid rebuilding sequences when the pool expands.

**Dingy Rug:** generate the source's base offer without Rug, retaining Gem when owned. Consume all original entries, including those replaced below. Fixed-Common and already-colorless offers are unchanged. Lasting Candy follows its separate rule below.

After [extra-Rare replacements](#a06-multiple-rares) and before reward modifiers, process cards in entry order. The original entry below is the entry present after extra-Rare replacement, not the displaced companion.

1. Count eligible colorless and non-colorless identities of the card's rarity, retaining source filters and excluding earlier retained or replacement identities in the batch.
2. Derive a uniform `[0, 1)` roll from `purpose = Rug replacement` + the original card's entry address. Replace it when the roll is below `colorless count / total count`.
3. Give the replacement entry the address `purpose = Rug colorless identity` + original entry address. Use it to select uniformly among eligible same-rarity colorless identities in card-ID order.

Follow [extra-Rare replacement state](#a06-multiple-rares), also retaining the card's simulated Rare position.

Non-Candy Rug replacements have no shared colorless identity sequence.

**Rationale:** card reward triples are consumed as a whole. Tying Rug replacements to their original entries preserves that grouping. Carrying colorless results forward in a shared sequence would let earlier Rug replacement counts shift replacements in later offers.

**Alignment limit:** an entry's replacement and identity rolls remain fixed, but its replacement decision and colorless identity can still differ when eligible candidates change, including batch exclusions.

**Lasting Candy:** while Rug is owned, apply duplicate exclusions to the post-Rug offer; choose colorlessness at the count-weighted probability above using the next `[0, 1)` roll. Draw from and advance only the chosen Power identity sequence.

Use dedicated color-choice roll and colorless Power identity sequences, partitioned by rarity and shared with and without Gem.

### Permanent transformations and direct card additions

**Covered direct additions:** Infested Automaton's Study and Touch Core, Endless Conveyor's Fried Eel, Neow's Arcane Scroll and Neow's Bones curse, Distinguished Cape, Museum of Torture's curse and Waterfall of Obvious Secrets' Rare card.

For random results, transformations and additions share one uniform identity sequence per pool: the six characters, colorless and curse. Keep these separate from card reward offers and combat transformations.

- **Transformations:** draw directly, filtering out the original identity; follow [lifetime](#out-of-combat-card-lifetime) and [batch](#transformation-batches) rules.
- **Direct additions:** roll rarity at vanilla base odds using Fried Eel's sequence or Infested Automaton's event RNG; otherwise use the fixed rarity. Apply unavailable-rarity fallback within the source's eligible pool, then filter the identity sequence by rarity and source restrictions.

**[Reroll loss](#within-room-reroll-loss) — SL 4(↓):** processing transformation batches in identity order removes order-dependent alternatives.

Baseline: [generation mechanics](#permanent-transformations-and-direct-additions).

### Combat gold

**Generation and addressing:** derive each roll from `purpose = gold reward` + combat category (normal fight or elite) + that category's gold-reward ordinal. Event battles use their encounter's room type. Roll uniformly over vanilla's adjusted inclusive gold range.

Advance ordinals only for generated random combat-gold rewards. Gremlin Merc's half-gold reward uses the reduced range and advances the normal-fight ordinal.

**Rationale and tradeoff:** reordering unreduced rewards preserves each category's individual gold amounts and totals under unchanged gold-gain modifiers, including Bowler Hat's truncation on each gold gain. Replacing one unreduced normal reward with an elite reward adds 11–26 base gold at A3+.

Baseline: [gold ranges and exceptions](#combat-gold-1).

### Event-specific rewards

**Scope:** Trash Heap, Doll Room, Fake Merchant stock, Museum of Torture, Thermae Nonupeipe's Ancient relic, Neow's Bones' Ancient relic pair, and other rewards exclusive to events.

Use [event RNG](#event-addresses) for reward identities and random rarities.

Use event RNG for random event gold amounts and costs. This retains vanilla RNG treatment except for Fake Merchant's price.

Neow's Bones' curse follows [direct additions](#permanent-transformations-and-direct-card-additions).

## Source policies — Encounter — Non-combat

### Spoils Map

**Intent:** correlate Spoils Act 2 maps with normal Act 2 maps without changing the normal map.

**Counts and paths:** start from a fresh normal Act 2 map RNG when rolling room counts and tracing paths. Advance that RNG by one shuffle seed per path on each deterministic approach step (5→6, 6→7, 7→8).

**Room assignment:** build the reference normal map from a fresh normal Act 2 map RNG. For each pass, take the reference map's full shuffled list of unassigned coordinates before pruning or coordinate shifts (empty if the reference map finished earlier). Retain that relative order for unassigned Spoils nodes at matching coordinates, shuffle the remaining unassigned nodes using `purpose = extra node order` + act 2 + pass, and merge both lists with [sorted random priorities](#act-entry-and-carryover) addressed by `purpose = map room interleaving` + act 2 + pass + matching/extra.

Derive the pruning and repair RNG from `purpose = map cleanup` + act 2.

Baseline: [Act 2 map generation](#act-2-maps).

### Unknown-room resolution

**Addressing:** derive a uniform `[0, 1)` roll from `purpose = room type` + act-local room-type ordinal. Advance once per `?` visit, except Event rooms forced by Golden Compass or Lantern Key.

**Interval widths:** after exclusions, allocate widths from stored chances in normal fight → chest → shop order, capping each at the remaining share of 100%.

**Interval placement:** chest starts at 0 and shop ends at 1. Center normal fight at `7/15`, shifting only as needed to avoid overlap. Remaining space resolves to Event.

**Rationale:** `7/15` is the normal-fight midpoint when chest/normal-fight/shop widths fill the range in their base `2:10:3` ratio.

Baseline: [room restrictions and chance updates](#unknown-room-resolution-1).

### Ordinary-event selection

**Scope:** ordinary events, excluding [Ancients](#ancient-offerings) and [Lantern Key's forced event](#lantern-key).


**Conditions:** group event IDs by equivalent eligibility predicates, excluding act availability and [late eligibility checks](#event-eligibility), with one key per condition. Act availability determines participating IDs; evaluate late checks when selecting an ID.

In Overgrowth, Tea Master shares Luminous Choir's gold ≥ 149 condition but still requires gold ≥ 150 at ID selection.

Before grouping, exclude Shrine of the Warlord for Act 3 Tanx and Thermae Nonupeipe for Nonupeipe.

#### Act entry and carryover

**Alignment:** accept rare earlier mismatches for better agreement in the relative order of events both runs encounter.

At run start, independently shuffle each condition's IDs using `purpose = ID order` + condition key.

At act entry, rebuild each condition's sequence using only unvisited IDs available in that act. Preserve survivors' order and insert newly available IDs in their run-start order.

**Sorted random priorities:** for `n` surviving and `m` incoming IDs, take the first `n` and `m` rolls from independent uniform sequences, addressed by `purpose = insertion` + act + condition key + surviving/incoming. Sort each set, assign it along its ID sequence in order, then merge by priority. The interleaving is uniform.

**Remaining counts:** reset each condition's count to its number of act-available, unvisited IDs, even when the condition currently fails.

#### Within-act selection

Each condition tracks both remaining selection attempts and its position in the event-ID sequence. Tracking these separately lets a failed condition check consume an attempt without skipping an event. Both carry between selections in every act.

**Priority persistence:**

| Act | Condition priorities and roll sequences | Alignment aim |
|---|---|---|
| 1 | Initialize at act entry; retain between selections. | Match relative event order. |
| 2–3 | Refresh priorities from remaining counts using new sequences at each selection. | Delay the act's first mismatch when earlier visits leave different pools. |

1. At the times above, initialize priority `-ln(U) / n_c` for each remaining count `n_c > 0`. Draw successive independent uniform `U ∈ (0, 1)` rolls from sequences addressed by `purpose = condition selection` + condition key. In Acts 2–3, also include the act-local ordinary-event ordinal.
2. Decrement the lowest-priority condition's count. If its predicate passes and an unvisited ID remains, try the next unvisited ID and advance the ID position, including on late eligibility failure.
3. After failure, retire that condition at zero; otherwise add a fresh `-ln(U) / n_c` to its priority. Keep other priorities fixed and repeat step 2.
4. On success, commit the visit and state changes. In Act 1, update the winning priority as in step 3.

**Wrapping:** when all counts reach zero, refill them from act-available, unvisited IDs and restart priorities, continuing the roll sequences. ID sequences wrap in their established order, excluding visited IDs.

**Vanilla deviation — NoSL 2:** after wrapping, refreshed condition priorities can change each event's chance of appearing. **Frequency:** rare (qualitative judgment).

**Fallback:** if the act has no eligible unvisited event, return `list[(n - 1) % list.Count]` from vanilla's original shuffled act list, where `n` is the 1-based act-local ordinary-event ordinal. Bypass eligibility and visited exclusions for this draw.

**Vanilla deviation — NoSL 2:** ordinal indexing changes each event's chance of appearing on fallback, conditioned on prior visits and eligibility. **Frequency:** effectively impossible (qualitative judgment).

**Behavior preservation:** before count refill or ID wrapping, preserve vanilla's distribution when eligibility cannot inspect hidden order. With passing late eligibility checks, same starting random state + same selected event leaves the same random state. Cross-run and SL correlations change.

Baseline: [event selection and wrapping](#event-and-encounter-identities); [condition predicates and late eligibility checks](#event-eligibility).

### Lantern Key

Enter War Historian Repy directly, bypassing [ordinary-event selection](#ordinary-event-selection). Record the visit and leave the act-local ordinary-event ordinal unchanged.

**Vanilla deviation — NoSL 2:** bypassing [vanilla's ordinary-list consumption](#event-and-encounter-identities) changes each ordinary event's chance of appearing later.

### Event menus and branches

Retain vanilla event RNG for random menus and branches in Tinker Time, Trial and Colorful Philosophers.

### Ancient offerings

Use [fixed priorities](#fixed-selection-priorities) with vanilla weights, keyed by Ancient ID + option-pool ID + option ID, for Orobas's third pool, Pael's second/third, Tezcatara's first, and Tanx's and Nonupeipe's pools. Display each pool's selections in priority order.

Retain vanilla generation and RNG positions for other menu components.

Baseline: [Ancient offerings](#ancient-offerings-1).

### The Future of Potions: card-type assignment

Assign types to the first three owned potions. Match rarity/type options across runs with equal offered counts per reward rarity, and each potion ID's assigned types for identical offered potion multisets. Retain slot order for display.

- Use one independent type sequence per reward rarity, addressed by `purpose = type assignment` + event ID + rarity. Each entry is an independent uniform draw from that rarity's allowed card types.
- Rank offered potions with [fixed priorities](#fixed-selection-priorities), keyed by `purpose = ordering` + event ID + potion ID + copy number. Number each potion ID's offered copies from 1 in slot order.
- Within each rarity, assign successive type entries to offered potions in ascending priority order. Keep these assignments for the event.

Card identities follow [type-specific offers](#type-specific-offers).

**Limit:** a potion offered in both runs may receive different card types when the other offered potions with the same rarity differ.

Baseline: [reward-rarity mapping and allowed card types](#card-reward-offers-1).

### Ranwid relic sacrifice

Select one tradable owned relic using [fixed priorities](#fixed-selection-priorities), keyed by `purpose = relic sacrifice` + event ID + relic ID.

Baseline: [relic-event mechanics](#shops-chests-and-relic-events).

### Relic Trader

**Intent:** prioritize outgoing-relic overlap over preserving each relic's replacement pairing.

#### Replacement relics

Generate reward slots 1–3 in order. For each, roll [vanilla relic rarity](#relic-bags) using `purpose = replacement rarity` + event ID + reward slot, then use a [tail draw](#relic-tail-draws) from the [Courier allocation](#allocation) of that rarity, with ordinary relic eligibility. Use [borrowing and fallback](#borrowing) on exhaustion.

Consume all three replacements when offered, including borrowed generic entries.

#### Outgoing relic assignment

1. Give each tradable owned relic / reward-slot pair a [pair priority](#pair-priority-assignment) keyed by `purpose = outgoing assignment` + event ID + relic ID + reward slot.
2. Select the three relics with the lowest minima across their three pair priorities.
3. Apply pair-priority assignment to these relics and the three slots, reusing the same priorities.

**Rationale:** replacing one eligible owned relic retains at least two outgoing relics, with maximal expected outgoing overlap among rules treating identities symmetrically.

Baseline: [shops, chests and relic events](#shops-chests-and-relic-events).

### Endless Conveyor

Use one sequence addressed by `purpose = dish selection`, drawing independently over all [random dishes at vanilla weights](#endless-conveyor-dishes).

For each random offer, advance past ineligible entries, offer the first eligible dish, and resume after it next time.

Fixed Seapunk Salad displays consume zero sequence entries.

**[Eligible-set alternatives](#changed-eligible-set-alternatives):** changing only potion-slot availability can switch the next random offer only to or from Suspicious Condiment.

Baseline: [dish selection](#endless-conveyor-dishes).

### Crystal Sphere minigame

**Intent:** align what symmetry-equivalent clicks reveal and the order in which card rarities appear.

Keep item artwork upright. Before each click, consider each reflection of the current board (`none`, `horizontal`, `vertical`, `both`) that preserves cleared cells and every cleared cell's player-visible content (item kind, cell offset, and rarity only where visible).

Apply the candidate whose combined reflection from the initial board maps the leftmost, then uppermost initial-board cell to the clicked position; break ties by `none < horizontal < vertical < both`.

Vertical reflection can therefore change whether a partially revealed card exposes its rarity banner.

**Card rarity:** use one uniform permutation of Common, Uncommon and Rare addressed by `purpose = card rarity discovery` + event ID. Assign the next rarity permanently when any part of a card's banner first appears. A lower-half clue consumes nothing.

Among banners first revealed by the same divination, prioritize cards with all four cells clear by its end. Break ties by each card's top-left cell on the original board before any reflection, leftmost then uppermost.

**Vanilla deviation — NoSL 2:** when opening with a big divination, removing [position-dependent rarity odds](#crystal-sphere-rarity-alternative) changes the chance of recovering a Rare by [less than 0.25 percentage points](../research/crystal-sphere/README.md#effect-of-uniform-discovery-order). The difference can be larger after a clue.

See [Crystal Sphere SL compatibility](SL.md#crystal-sphere) for observations across retries.

Baseline: [Crystal Sphere minigame](#crystal-sphere-minigame-1).

### Wing Charm

**Scope:** batches processed by Wing Charm's reward-options hook.

Apply [A0–6 replacement state](#a06-multiple-rares) and evaluate Swift eligibility after earlier modifiers. An empty eligible set has no effect; select a singleton directly.

**Default selection:** use [fixed-priority derivation](#fixed-selection-priorities), keyed by `purpose = Wing Charm` + [card occurrence address](#card-occurrence-addresses). Select the lowest-priority eligible card in the batch.

**Non-Rare larger offers:** for Brain Leech's Share Knowledge and Room Full of Cheese's Gorge, select from the triple; if it has no eligible cards, select uniformly among eligible supplementary cards using event RNG.

**Rationale:** interchangeable positions preserve marginal targeting probabilities; [presentation shuffling](#presentation) removes visible position bias.

**Weighted group selection:** for rare-bearing Share Knowledge and Lasting Candy, select the extras when the independent uniform `[0,1)` roll below is less than `eligible extras / all eligible cards`; otherwise select from the triple.

| Source / extra group | Group-selection roll | Selection within the extra group |
|---|---|---|
| Share Knowledge: two supplementary positions | Event RNG. | Select uniformly among eligible supplementary positions, using `purpose = Wing Charm supplementary selection` + event ID when both qualify. |
| Lasting Candy: added Power | `purpose = Wing Charm` + Power entry address, evaluated only when the Power is eligible. | Select the Power. |

**Vanilla deviation — NoSL 2:** when Brain Leech consumes an opening non-Rare triple, its different rarity probabilities slightly change the enchanted card's rarity distribution. **Frequency:** rare (qualitative judgment).

Baseline: [Wing Charm and earlier reward modifiers](#card-reward-offers-1).

### Persistent selection

| Selection | Mechanism and sharing | Local rules |
|---|---|---|
| Random permanent upgrades / downgrades of deck cards | [Persistent clocks](#persistent-clocks); separate upgrade and downgrade scopes shared across sources and filters. | Set consumed clocks to zero; apply [refill rules](#permanent-upgrades-and-downgrades). |
| Pael's Tooth return order / Beautiful Bracelet targets | [Fixed priorities](#fixed-selection-priorities); separate purposes. | Use [routing](#out-of-combat-card-routing) for Tooth's initial selection. |
| Slippery Bridge: [vanilla candidates and fallback](#slippery-bridge-selection) | Persistent clocks; Bridge-only scope. | Commit each offer when available; renew a declined card's clock once before the next selection, using its per-occurrence renewal count. |
| Ranwid the Elder / Stone of All Time: owned potions | [Weighted sacrifice clocks](#weighted-potion-sacrifice-clocks); shared run-wide. | With one owned potion, preserve its clock. Otherwise renew the selected clock once when the offer becomes available. |

#### Weighted potion sacrifice clocks

Keep a [persistent clock](#persistent-clocks) and renewal count per potion type, keyed by `purpose = sacrifice` + type. Inventory changes preserve both.

Select the owned type with the smallest `clock / owned count`; call this minimum `m`. For each other owned type, subtract its `owned count × m` from its clock.

Choose uniformly among copies of the selected type in slot order, using `purpose = copy selection` + type + its pre-renewal count.

Baseline: [potion sacrifice selection](#potions-1).

#### Permanent upgrades and downgrades

**Upgrade sources:** Whetstone, War Paint, Fragrant Mushroom, Sand Castle, War Hammer, Fishing Rod, Battleworn Dummy, Endless Conveyor, Tablet of Truth, Reflections, and Mad Science's Improvement.
**Downgrade sources:** Wongos and Reflections.

Forced-singleton and whole-set selections preserve the selecting scope's clocks. Process these batches in ascending occurrence-address order.

- **Upgrade-clock refill:** after a random downgrade, including forced selections, refill a zero upgrade clock with the next entry from the run-wide `purpose = upgrade refill` sequence; retain nonzero clocks. Also refill Dingy Dagger after a non-forced random upgrade.
- **Downgrade-clock refill:** renew consumed clocks using event RNG.

Reflections processes non-forced downgrades and refills in ascending pre-selection downgrade-clock order. Determine upgrade candidates after all downgrades and refills.

**[Reroll loss](#within-room-reroll-loss):** unrelated random effects no longer reroll upgrade targets, including buying Royal Stamp before Whetstone.

Baseline: [card selection](#card-state-and-selection) and [Wongos](#shops-chests-and-relic-events).

## Source policies — Encounter — Combat

### Combat setup

Use `purpose = setup` + [combat address](#combat-addresses) for encounter RNG, covering variable enemy composition and assigned starting states.

Baseline: [combat setup](#combat-setup-and-shuffles).

### Enemy HP

**Intent:** minimize per-roll expected HP differences across eligibility changes and retain within-combat roll-order manipulation.

For each HP roll, derive uniform `u ∈ [0,1)` from `purpose = enemy HP` + [combat address](#combat-addresses) + combat-local HP-roll ordinal. Select zero-based index `floor(u × eligible count)` from ascending eligible HP values.

Initial enemies, summons, replacements and Tough Egg's hatch share this ordinal. Advance once per vanilla sampling call in execution order, including filtered singletons. Fixed HP ranges consume zero.

Preserve vanilla eligibility and full-range fallback. Punch-Off's starting HP reductions use [combat setup](#combat-setup).

Baseline: [enemy HP mechanics](#enemy-hp-1).

### Enemy AI

Use [combat-local sequences](#combat-addresses), partitioned by enemy identity except for Decimillipede. Keep move history and eligibility outside addresses.

**Effective-decision sequences:** use vanilla percentile sampling; advance only when at least two moves have positive effective weight.

#### Intent sequences

| Source | Local rules |
|---|---|
| Inklets | Two effective-decision sequences: one for the middle, one shared by the outers. Retain scopes after deaths. |
| Exoskeletons / Scrolls of Biting | One effective-decision sequence per type. |
| Small Leaf Slimes | One opening sequence, consumed once per enemy in creation order. |
| Decimillipede | One revival-selection sequence shared by all segments. |
| Other enemies with random intents, excluding [rats](#rat-sampling) | Use [weighted opportunity-specific priorities](#opportunity-specific-selection-priorities), addressed by the enemy's random-branch ordinal, with move IDs as selection keys. Count singleton/all-zero branches. |

#### Rat sampling

**Summon:** all rats share one percentile sequence. Advance when Summon has positive effective weight; choose it with probability `effective Summon weight / total effective weight`, preserving vanilla sequential eligibility checks.

**Non-Summon:** otherwise, use [weighted opportunity-specific priorities](#opportunity-specific-selection-priorities) keyed by move ID. Summon, summoned openings and later choices use separate purposes.

| Non-Summon opportunity | Address and consumption |
|---|---|
| Summoned opening | Combat-local summoned-rat ordinal in creation order. Consume at its first random intent selection. |
| After opening, any rat | Combat round + round-local selection ordinal, shared by all rats in vanilla selection order. Advance only when at least two non-Summon moves have positive effective weight. |

Use `CombatState.RoundNumber` at selection: starts at 1 and advances after the enemy turn.

**Limit:** different selection counts can shift choices within a round.

#### Fabricator bot identities

Use `purpose = bot generation` + [Fabricator occurrence](#enemy-occurrence-addresses) + its bot-selection ordinal, shared across offensive and defensive pools. Sample uniformly from the requested pool after immediate-repeat exclusion, in enemy ID order. Advance once per selection, including singletons.

#### Vanilla deviations

**[Reroll loss](#within-room-reroll-loss):** fewer intent alternatives from enemy kill/stun timing ([small-slime example](#enemy-ai-1)).

**[Eligible-set alternatives](#changed-eligible-set-alternatives):** survivor and move-eligibility changes can improve or worsen attainable intents ([Flyconid/Twig M and rat examples](#enemy-ai-1)).

Baseline: [enemy AI mechanics](#enemy-ai-1).

### Card shuffling

**Intent:** align cards by source in Acts 1–2. By Act 3, decks may differ too much for source-based matching to remain useful, so align by usefulness rank instead.

**Scope:** opening and later shuffles, except [large decks](#large-decks), using cards' current [logical associations](#routing). Results are independent of input pile order.

Assign independent uniform priorities on a common scale, sort cards by priority, then apply opening-hand and shuffle modifiers.

Address each shuffle by `purpose = shuffle` + [combat address](#combat-addresses) + combat-local shuffle ordinal. All triggers share this ordinal. Advance once per shuffle, including empty and single-card shuffles.

#### Priority assignment

Use [combat-card key assignment](#combat-card-key-assignment) for shuffle keys, reassigning sequence positions at each shuffle. Derive each card's priority from the shuffle address + its [shuffle key](#card-identifiers).

For the opening shuffle, assign Innate cards their own priority sequence in [processing order](#card-processing-order), least useful first. Apply the shared assignment to the remaining cards.

#### Vanilla deviations

**[Reroll loss](#within-room-reroll-loss) — SL 4(↓):** pile insertions and reordering discarded copies tied by identity and upgrade level no longer reroll shuffles, including which Frantic Escape cost is drawn first ([baseline](#combat-setup-and-shuffles)). Fewer draw-order alternatives can weaken draw effects.

### Random pile insertion

Address sequences by `purpose = insertion` + [combat address](#combat-addresses) + sharing group + target pile.

| Sharing group | Coverage |
|---|---|
| Soul | Capture Spirit, Dirge, Grave Warden, Reave, Severance and Funerary Mask. |
| Metamorphosis | Generated attacks. |
| Dazed | Blessed Antler, Tea of Discourtesy, Mighty Weapon, Mighty Shield, Noisebot and Entomancer's Personal Hive. |
| Biiig Hug | Soot from Biiig Hug. |
| The Sun | Soot from The Sun. |
| Soul Fysh | Beckon. |
| Aeonglass | Wither. |
| The Insatiable | Frantic Escape. |

For each insertion in generation order, take the next uniform `u ∈ [0,1)` and choose zero-based gap `floor(u × (n + 1))`, where `n` is the target pile's current size.

Advance once per inserted card, including into an empty pile.

In Dread mode, Soul Fysh's Dominion uses the Soul Fysh group; Aeonglass boss Wither targets draw pile instead.

**[Reroll loss](#within-room-reroll-loss):** other insertion groups, piles or shuffles.

Baseline: [pile insertion and discard order](#combat-setup-and-shuffles).

### Random combat card selection

**Scope:** existing combat cards, including sampled choice offers. Mad Science's Improvement follows [permanent upgrades](#permanent-upgrades-and-downgrades); Thieving Hopper follows its [theft policy](#thieving-hopper).

Use [combat-card selection state](#combat-card-selection-state). Renew consumed clocks immediately on commitment; process selected cards in ascending pre-selection clock order.

| Shared clock scope | Sources |
|---|---|
| Exhaust | Cinder, unupgraded True Grit |
| Upgrade | Drain Power, Stone Cracker |
| Return | Anointed, Jeweled Mask, Power Cell, The World |
| Auto-play | Beat Down, Uproar, Stampede, Simpleton, The Fool |
| Sadness conversion | Punch of Joy, Ecstasy, Growth |

Thrash, Hidden Gem, Bookmark, Mummified Hand, Aggression, Catastrophe and Seeker Strike each use a separate scope.

**Consumption exceptions:** empty or forced-singleton selections preserve clocks and renewal counts.

Whole-set selections by Anointed, Drain Power, Stone Cracker, Seeker Strike, Aggression, Power Cell, The World, Ecstasy and Punch of Joy also preserve them. Whole-set hand returns qualify only when every selected card fits.

**Whole-set ordering:** for the whole-set cases above except Seeker Strike, order the batch by logical occurrence address, then uniformly shuffle it if it contains at least two cards. Use one shared RNG addressed by `purpose = incidental shuffle` + [combat address](#combat-addresses).

**Power Cell:** apply selection rules per tier, non-Innate first. Fill remaining slots from Innate candidates using whole-set ordering, preserving their clocks and renewal counts.

**Seeker Strike:** clocks select the offer; [routing](#combat-card-routing) resolves the player's choice within it. Keep vanilla offer display order.

**[Reroll loss](#within-room-reroll-loss):** unrelated sources, forced selections or discard order.

Baseline: [card selection](#card-state-and-selection) and [shuffle mechanics](#combat-setup-and-shuffles).

### Thieving Hopper

Apply eligibility to combat copies. Select using [fixed priorities](#fixed-selection-priorities), keyed by `purpose = Thieving Hopper` + the linked permanent-deck [card key](#card-keys).

**[Reroll loss](#within-room-reroll-loss):** pile order and other card-selection rolls.

Baseline: [theft eligibility and recovery](#card-state-and-selection).

### Random enemy targets

Address sequences by `purpose = targeting` + [combat address](#combat-addresses) + sharing group:

| Sharing group | Sources |
|---|---|
| Forgotten Soul / Obsidian Vice | All selections from either relic. |
| Lightning | All Lightning copies, passive activations and evokes. |
| Direct damage | Remaining effects that inherently cause damage, poison, or immediate HP loss, even at zero damage; includes power and relic damage, Knife Trap and auto-played damaging cards (including through Beat Down). |
| Other | Remaining effects, including Countdown and automatically played debuffs. |

Use [opportunity-specific selection priorities](#opportunity-specific-selection-priorities) with equal weights: opportunity = sequence address + group-local selection ordinal; selection key = [enemy occurrence address](#enemy-occurrence-addresses). Advance the ordinal only when at least two targets are eligible.

**[Reroll loss](#within-room-reroll-loss):** other groups or forced targets.

Baseline: [random enemy targeting](#random-enemy-targeting).

### Combat card generation and transformations

**Scope:** random card generation by cards, powers, relics, and Entropy. Potions follow [potion-generated cards](#potion-generated-cards).

Address sequences by `purpose = card generation` + [combat address](#combat-addresses) + group + pool:

| Group | Pools and sources |
|---|---|
| Ordinary costs | One sequence per character pool, plus colorless, curse, status, Tarot (Mythic Form), combined other-character cards (The Lovers), and combined Wah/Cho/Ki cards (Ocarina); shared by ordinary-cost generation (including Jackpot and The Hierophant) and Entropy. |
| Free this turn | One sequence per character pool; shared by generators making cards free this turn. |
| Free this combat | Own-character Attacks; Metamorphosis. |
| Splash | Combined other-character Attacks, uniform across identities. |

Classify cost treatment by the generating source's free effect; natural costs, upgrades and later modifiers leave classification unchanged. Entropy uses the original card's [transformation pool](#permanent-transformations-and-direct-additions).

Use [identity sequences](#rarity-and-identity-sequences) without rarity rolls. Consume one entry per generated identity, including every offered alternative.

For Entropy, follow [transformation batch rules](#transformation-batches); apply replacements in vanilla execution order.

**[Reroll loss](#within-room-reroll-loss):** other pools, cost groups or unrelated sources.

**[Reroll loss](#within-room-reroll-loss):** reordering same-pool ordinary-cost generation and Entropy, or reordering Entropy's batch inputs.

Baseline: [combat generation and transformation mechanics](#combat-card-generation-and-transformations-1).

### Random energy costs

| Partition | Sequence address | Assignment |
|---|---|---|
| Confused — Snecko Eye and Fake Snecko Eye | `purpose = Confused cost` + [combat address](#combat-addresses) + card category | Draw order. |
| Slither | `purpose = Slither cost` + combat address | Draw order across all Slither copies. |
| Snecko Oil | `purpose = Oil cost` + [potion effect ordinal](#potion-effect-opportunities) + card category | Hand-entry order below. |

**Card categories:** starter Strikes; starter Defends; Other Basic 1; Other Basic 2; Others. Other Basic slots follow each character's original starting-deck identity order and remain fixed through removals. Classify by current identity; other Strike-tagged attacks belong to Others.

**Consumption:** roll uniformly over 0–3, consuming one entry per eligible roll. Confused's X cards and Slither draws that have left hand consume zero.

**Confused + Slither:** when both apply to the same draw, Slither reapplies that draw's Confused value at its usual timing, only while the card remains in hand. Consume no Slither entry. Reapplication preserves Slither's overwrite of Kingly Kick's draw discount.

**Oil assignment:** after Oil finishes drawing, order eligible cards within each category by latest successful entry into hand, earliest first:

- Draws, retrievals and generation receive entry positions. Retained cards keep theirs; leaving then returning refreshes them.
- Unordered entry batches share one entry ordinal, with internal ascending [processing order](#card-processing-order) frozen at entry.
- Sequential draws and explicitly ordered returns, including All for One, preserve source order.

Apply [combat-card routing](#combat-card-routing) to Oil's hand-entry assignment.

**[Reroll loss](#within-room-reroll-loss):** source/category partitions, X skipping, Confused/Slither overlap reuse and Oil's processing order within unordered hand-entry batches.

Baseline: [random energy costs](#random-energy-costs-1).

### Random orb types

Chaos, Trash to Treasure and The Magician share one sequence addressed by `purpose = orb type` + [combat address](#combat-addresses).

Consume one entry per successfully channeled random orb.

**[Reroll loss](#within-room-reroll-loss):** failed channeling. **Frequency:** rare — Defect must lose all orb slots, attempt random channeling, then regain slots and channel random orbs in the same combat.

Baseline: [random orb generation](#random-orb-generation).

### Potion-generated cards

**Scope:** Attack, Skill, Power and Colorless Potions, Cosmic Concoction, Orobic Acid and Bottled Song.

Address each batch by `purpose = potion card generation` + potion type + [effect ordinal](#potion-effect-opportunities). Orobic Acid's Attack, Skill and Power share one batch. Bottled Song's Wah → Cho → Ki draws share one batch.

Use one [identity sequence](#rarity-and-identity-sequences) per batch.

**[Reroll loss](#within-room-reroll-loss) — SL 4(↓):** other potion types and [combat card generation](#combat-card-generation-and-transformations) no longer reroll a potion's generated cards.

Baseline: [potion card-generation mechanics](#potion-card-generation).

## Deferred plans

Add a separate mode for players who want vanilla save/load (SL) behavior. Minimize SL deviations, accepting reduced same-seed consistency where needed.

## Reference

### Deviation grading

Assess a seed's first playthrough.

Consistency fixes with no gameplay impact are ungraded.

**Unnoticeable:** imperceptible across runs, considering frequency and effect size; effects on win chance provide supporting evidence. Use 500 runs as a rough benchmark, with the [A7+ one-Rare cap](#a7-one-rare-per-offer-and-deferral) as the reference.

**Neutral:** an informed player would make no meaningful change to strategy.

**Play modes:**

- **NoSL:** no save/loading; assess within-room and upper-level strategy.
- **SL:** explores action sequences from the current save before committing to the next saved state, subject to [retained observations](SL.md#retained-observations). Assess the best attainable room outcomes, upper-level decisions and within-room choices affecting later rooms, such as which potions to carry.

Rare deviations include a **Frequency:** field.

### Custom-run modifiers

Support any combination of Flight, Murderous, Terminal, Night Terrors, Midas, Big Game Hunter, Character Cards, Hoarder and Draft.

| Modifier | Strategy |
|---|---|
| Big Game Hunter | Qualifying elite offers use fixed-Rare triples without resetting the combat rarity offset. Rebuilds the Spoils map using its room-count targets for the reference normal map. |
| Character Cards | Use Prismatic Gem's expanded-pool addressing for card rewards, sharing sequences for matching pools; shop and Courier character slots combine the player's and all enabled Character Cards pools. |
| Hoarder | Copies follow [occurrence addressing](#card-occurrence-addresses) and [acquisition batches](#combat-card-key-assignment). |
| Draft | Ten three-card offers consume shared base-odds reward sequences and [luck state](#luck-and-rarity-offset), leaving the combat rarity offset unchanged. |

### Rarity calibration

The **v0.111.0** calibration approximates vanilla's average [displayed Uncommon counts](#uncommon-probabilities) and [shop Rare counts](#stock-and-prices), while spreading shop Rares across more visits.

| Study | Design − vanilla Uncommons per 100 slots | Initial shops with ≥1 Rare character card, vanilla → design |
|---|---|---|
| [A7+](../research/reward-calibration/act3-results.json) | −0.01 | 20% → 21% |
| [A0–6](../research/reward-calibration/a6-results.json) | +0.1 | 42% → 44% |

These results use projected routes with approximated eligibility and event outcomes, not measured gameplay frequencies. See [methods and sensitivity studies](../research/README.md#rarity-calibration).

### Chest marker probabilities

With uniform unseen order and fixed eligibility, one chest acquisition using [finite-lifetime markers](#finite-lifetime-chest-markers) matches vanilla's character-specific chances in generic rewards of that rarity, before borrowing or supply exhaustion. Uniform lifetimes affect character-specific positions like deleting a random chest-eligible position. Earlier draws can break uniformity.

The examples contain one character-specific relic, with all others non-character-specific and all shop-eligible. The mod assigns one random relic to shop stock and uniformly orders the rest as generic stock. Vanilla uses [independent bags](#relic-bags). Each row gives the character-specific chance in the next generic reward.

| Pool size | Sequence | Vanilla | Mod |
|---|---|---|---|
| 4 | Shop display → take chest relic | 37.5% | 37.5% |
| 6 | Skip chest relic → shop display → take chest relic | 20.8% | 21.1% |

The second example adds **0.3 percentage points** because shop consumption changes new lifetimes while preserving existing ones. Counting already displayed shop relics in `S` instead lowers the first example's mod chance to **33.3%**.

### Rejected alternatives

#### Chest allocation

A separate chest allocation adds unfairness between reward sources. [Chests](#relic-advancement) therefore use the generic relic supply.

#### Prismatic Gem alternatives

Sharing offer ordinals between [expanded and original pools](#prismatic-gem-and-dingy-rug) lets pre-Gem consumption shift post-Gem offers.

Restarting both sequences at Orobas breaks offer continuity without Gem. Gem's broad pool limits whole-offer matches and can change matched cards' usefulness.

#### Combat-gold alternatives

Compared with [category-specific gold rolls](#combat-gold), shared rolls have these tradeoffs.

- **Independent compensation** makes A3+ normal gold nonuniform at unchanged expectation (**Vanilla deviation — NoSL 2**). Normal/elite reordering can change Bowler Hat totals by 1.
- **Range-relative rolls** preserve vanilla distributions, but reordering can change A3+ base gold by 1.

#### Event-selection alternatives

For [within-act selection](#within-act-selection), retaining priorities in every act can cause earlier mismatches with differing survivor pools, despite better relative order with matching pools. Refreshing in every act improves same-ordinal matching but causes more Act 1 order reversals.

For [cross-act insertion](#act-entry-and-carryover), reserving incoming positions with shared output-position priorities, or choosing surviving/incoming IDs with shared rolls weighted by remaining counts, preserved less relative event order in [simulations](../research/README.md#event-selection), despite sometimes delaying the first mismatch.

#### Relic Trader alternatives

For one eligible relic removed/substituted and three distinct replacements matching by slot across runs, [analysis](../research/relic-trader/results.json) compares the [selected assignment](#outgoing-relic-assignment) with two alternatives.

- **Independent candidate priorities** give equal expected outgoing overlap but fewer matching outgoing/replacement pairs on average.
- **Direct pairing over all eligible relics** gives more matching pairs on average, but one inventory substitution can change two outgoing relics.

#### Crystal Sphere rarity alternative

Vanilla's [sequential placement](#crystal-sphere-minigame-1) can give the six rarity assignments on a [Crystal Sphere](#crystal-sphere-minigame) board unequal probabilities. Maximal coupling would use the overlap across banner orders to align full rarity sequences, then use the remaining overlap to align first discoveries. This preserves vanilla odds but adds complexity and cannot guarantee matching sequences.

#### Rat-sampling alternatives

Alternatives to [non-Summon selection](#rat-sampling)

- **Percentile sampling** shifts retained moves' roll intervals when eligibility changes.
- **Sequences per eligible move pair** lose cross-pair alignment without resolving selection-count differences.
- **[Filtered draws](#filtered-draws)** retain filter-history differences after eligibility converges.

## Appendix: vanilla mechanics

See the [event workbook](../docs/StS2_Events.xlsx) for event offers and entry conditions.

### Rooms, events and combat

#### Act 2 maps

**Grid and hooks:** seven columns (0–6), Ancient on row 0, map rows 1–14, Boss on row 15. On fresh generation, `RunManager.GenerateMap` builds `StandardActMap` (`act_2_map` RNG). If `SpoilsMap` is in the deck, `ModifyGeneratedMap` discards it, builds `SpoilsActMap` (`spoils_map` RNG), and `ModifyGeneratedMapLate` marks the final map's first treasure (+600 gold on open, removes card).

`GoldenCompass` runs after card hooks, replacing Spoils with `GoldenPathActMap` (single-player chests on rows 8 and 10; `SpoilsMap` marks row 8). `BigGameHunter` rebuilds whichever map survived using `new MapPointTypeCounts(map)` with `NumOfElites = round(actual elites × 2.5)` and `PointTypesThatIgnoreRules = { Elite }`. Loading a save restores `SavedActMap` and reruns only late marking hooks.

**Base `Hive` targets:** extra rests 6–7 (`NextGaussianInt(6, 1, 6, 7)`), `?` 9–13 (`NextGaussianInt(12, 1, 10, 14) - 1`), 3 shops, and 5 elites (A0) or 8 (A1+); normal fights fill leftovers.

**Paths:** trace seven paths row 1→14 (path 2 rerolls colliding starts; non-crossing diagonals). `StandardActMap` shuffles `{-1, 0, 1}` on every step via `StableShuffle` (one `NextUnsignedLong` per step) and fixes row 1 fights, all row-8 chests and row-14 rests. `SpoilsActMap` enforces an hourglass envelope narrowing to `(3, 8)` (deterministic centering on rows 5→8 without shuffling, ≤3 parents/children on new edges, center-aimed fallback, stray row-8 nodes redirected to `(3, 8)`) and narrowing again on rows 13–14.

**Assignment and cleanup:** both run up to three `StableShuffle` passes over unassigned nodes (rest → shop → elite → `?`, obeying row bounds, parent/child and shared-parent sibling restrictions), fill leftovers with normal fights, then run up to three `MapPathPruning.PruneAndRepair` rounds (shop → elite → rest → `?`). `StandardActMap` finishes with `MapPostProcessing` (`CenterGrid`, `SpreadAdjacentMapPoints`, `StraightenPaths`); `SpoilsActMap` skips all three.

#### Unknown-room resolution

**Selection:** sample cumulative chances in normal fight → chest → shop order; Event takes the remainder. Base chances are 10% / 2% / 3%; elites are disabled. Excluded types contribute no interval.

**Overflow:** only the first 100% in selection order is reachable; stored chances remain uncapped. Thus 70% / 14% / 21% gives 70% / 14% / 16% and 0% Event.

**Chance updates:** reset the selected non-event type to its base chance; add each other allowed non-event type's base amount. Excluded types' stored chances freeze.

**Random state:** each `?` resolution advances `UnknownMapPoint` once, including forced Events, which freeze non-event chances. Chances reset between acts; RNG state continues.

| Source | Mechanics |
|---|---|
| Shop exclusion | Excluded when the previous visited map point contained a shop, or all next nodes are shops (at least one). |
| Juzu Bracelet / Dowsing's 4th `?` | Excludes normal fights. |
| Golden Compass | Forces Event during its affected act. |
| Lantern Key | In Act 3, forces Event and replaces the selected event with War Historian Repy. The ordinary event-list cursor still advances. |

#### Event and encounter identities

**Upfront generation:** `UpFront` builds each act's event and encounter lists and selects its Ancient. Event lists uniformly shuffle act-specific plus shared identities. Later acts receive disjoint subsets of shared Ancients before selection.

**Events:** scan the shuffled list for the next eligible identity absent from the run-wide visited set, advancing past failed entries. Forced-event replacement follows this scan.

**Wrapping:** retain list order and visits. Skipped entries can qualify on later passes; a full unsuccessful scan returns the cursor's event, even if repeated or ineligible.

**Normal encounters:** take the next normal encounter whether the map marker was `?` or a normal fight.

**Capacity:** act event lists contain 28–32 entries before filtering, versus 13–15 ordinary floors per act.

**Event RNG:** in single-player, seeded by run seed + deterministic event ID hash (`EventModel.BeginEvent`).

**Skipping and probability:** with a uniform hidden shuffle, fixed other eligibility and no wrapping, skipping hidden ineligible entries preserves their later odds. With two K events and three others, encountering zero, one or two non-K events while K is ineligible leaves the next K chance at `2/5` once K becomes eligible. Encounters while K is eligible have the usual without-replacement effect.

#### Ancient offerings

Ancient menus use [event RNG](#event-and-encounter-identities). Matching seed, Ancient and ordered eligible pools reproduce the menu; changed eligibility can also change which still-eligible options appear.

| Ancient | Menu generation and relevant conditions |
|---|---|
| Neow | Two positive options and one curse option, with curse-dependent exclusions and random paired alternatives in the positive pool. |
| Darv | Shuffles one choice from each eligible relic group; offers three, or two plus Dusty Tome with 50% probability. Ectoplasm and Sozu are Act 2 only; Pandora's Box is excluded under Draft. |
| Orobas | One choice from each of three pools. Event RNG selects Sea Glass's featured character and adds Prismatic Gem (1/3) or Sea Glass (2/3) to the first pool. The third pool checks for the starter relic (Touch of Orobas) and supported starter card (Archaic Tooth), with a locked option if both are absent. |
| Pael | One choice from each of three pools. Claw needs ≥3 Goopy-eligible cards; Tooth needs ≥5 removable cards; Legion requires no event pet. Second-pool weights: Growth 1; each other eligible option 2. |
| Tezcatara | One choice from each of three pools; Nutritious Soup joins the first while a Basic Strike remains. |
| Tanx | Three choices from a shuffled pool; Tri-Boomerang joins with ≥3 Instinct-eligible cards. |
| Vakuu | One choice from each of three fixed pools. |
| Nonupeipe | Three choices from a shuffled pool; Beautiful Bracelet joins with ≥4 Swift-eligible cards. |

**Shared RNG use:** acquiring Neow's Bones shuffles its relic candidates and generates its curse with `NonCombatGeneration`. Offering Dusty Tome advances `Rewards` once, even if declined; its single eligible card per character makes the result fixed.

**Fur Coat:** marks normal-fight/elite map nodes using its own run seed + player slot + relic ID RNG and saves their coordinates. Matching maps reproduce the marks.

#### Event eligibility

The tables cover **61 ordinary events**, combining act availability with entry checks. Checks guaranteed by scope are omitted; run-wide visited exclusions also apply.

Act 1 is Overgrowth or Underdocks; Act 2 is Hive; Act 3 is Glory.

| Acts | Condition beyond act | Count | Events |
|---|---|---:|---|
| 1 (Overgrowth) | None | 8 | Aroma of Chaos; Byrdonis' Nest; Dense Vegetation; Jungle Maze Adventure; Sapphire Seed; Tablet of Truth; Wellspring; Wood Carvings |
| 1 (Overgrowth) | Gold ≥ 44 | 1 | Whispering Hollow |
| 1 (Overgrowth) | Gold ≥ 100 | 1 | Morphic Grove |
| 1 (Overgrowth) | Gold ≥ 149 | 1 | Luminous Choir |
| 1 (Overgrowth) | HP ≤ 70% of maximum | 1 | Unrest Site |
| 1 (Underdocks) | None | 7 | Abyssal Baths; Doors of Light and Dark; Drowning Beacon; Spiraling Whirlpool; Sunken Treasury; Waterfall of Obvious Secrets; Wuppy in Trouble |
| 1 (Underdocks) | Gold ≥ 55 | 1 | Waterlogged Scriptorium |
| 1 (Underdocks) | Gold ≥ 120 | 1 | Endless Conveyor |
| 1 (Underdocks) | HP > 5 | 1 | Trash Heap |
| 1 (Underdocks) | Total floor ≥ 6 | 1 | Punch-Off |
| 1 | None | 1 | Sunken Statue |
| 1 | HP ≥ 10 | 1 | The Legends Were True |
| 2 | None | 9 | Bugslayer; Colorful Philosophers; Doll Room; Field of Man-Sized Holes; Infested Automaton; Lost Wisp; Museum of Torture; Spirit Grafter; The Lantern Key |
| 2 | Gold ≥ 100 | 1 | Welcome to Wongos |
| 2 | Gold ≥ 125 | 1 | Zen Weaver |
| 2 | HP ≥ 19 | 1 | Colossal Flower |
| 2 | ≥ 2 removable Basic Strikes and ≥ 2 removable Basic Defends | 1 | Amalgamator |
| 2 | ≥ 1 potion | 1 | Stone of All Time |
| 3 | None | 6 | Battleworn Dummy; Hungry for Mushrooms; Reflections; Shrine of the Warlord; Tinker Time; Trial |
| 3 | HP ≥ 12 | 1 | Round Tea Party |
| 3 | A card eligible for Soul's Power | 1 | Grave of the Forgotten |
| 3 | Gold > 175, HP ≤ 75% of maximum | 1 | Thermae Nonupeipe |
| 1–2 | None | 2 | Brain Leech; Room Full of Cheese |
| 1–2 | Gold ≥ 150 | 1 | Tea Master |
| 2–3 | None | 2 | Potion Courier; Symbiote |
| 2–3 | Gold ≥ 100 | 1 | Crystal Sphere |
| 2–3 | Gold ≥ 100 or holding Foul Potion | 1 | Fake Merchant |
| 2–3 | Gold ≥ 100, ≥ 1 potion and ≥ 1 tradable relic | 1 | Ranwid the Elder |
| 2–3 | ≥ 5 tradable relics | 1 | Relic Trader |
| 1–3 | None | 2 | Self Help Book; This Or That |
| 1–3 | Total floor > 6 | 1 | Slippery Bridge |
| 1–3 | ≥ 2 potions | 1 | The Future of Potions |

**Additional entry checks:** vanilla evaluates these in `IsAllowed`; the [design](#ordinary-event-selection) defers them until ID selection.

| Event | Entry check |
|---|---|
| Wood Carvings | a removable Basic card |
| Morphic Grove | ≥ 2 transformable cards |
| Luminous Choir | Available relic stock |
| Spiraling Whirlpool | a card eligible for Spiral |
| The Legends Were True | A nonempty deck |
| Field of Man-Sized Holes | a card eligible for Perfect Fit |
| Slippery Bridge | A removable card |

**Forced events:** Lantern Key's War Historian Repy is the only forced replacement of an ordinary-event draw; `IsAllowed` is always false.

#### Endless Conveyor dishes

Dishes are generated on entry and after each purchase's effects, even when the next purchase is unaffordable. Every fifth display is Seapunk Salad; other displays use one weighted event-RNG roll, excluding the previous dish.

| Dish | Weight | Additional condition |
|---|---:|---|
| Caviar | 6 | None. |
| Spicy Snappy / Jelly Liver / Fried Eel | 3 each | None. |
| Suspicious Condiment | 3 | An open potion slot. |
| Clam Roll | 6 | Below full HP. |
| Golden Fysh | 1 | After the first display. |

Jelly Liver's transformation and Spicy Snappy's and Observe Chef's random upgrades also use event RNG.

#### Crystal Sphere minigame

Entry grants 3 divinations (51–99 gold) or 6 (Debt) on the same event-RNG `11×11` board, with 6 cells pre-cleared at each corner (`L1 ≤ 2`). Big divination clears `3×3`; small clears `1×1`.

Items are placed sequentially at uniform valid positions with upright artwork: Relic (`4×4`), 2 Common Potions (`1×3`), Rare Potion (`2×2`), Common/Uncommon/Rare card rewards (`2×2`, rarity banner in top half only), Curse (`2×2`), 5 small gold (`1×1`) and 2 big gold (`2×1`).

**Why rarity depends on position.** Some placements block more positions than others. Suppose two non-overlapping positions A and B are equally likely for Uncommon. Placing it at A leaves 20 choices for Rare, giving B a 1/20 chance. Placing it at B leaves 25 choices, giving A only a 1/25 chance.

Given only a card reward's top-left cell, its [chance of being Rare](../research/crystal-sphere/README.md#vanilla-maps) ranges from 31.11% to 35.34%.

#### Combat setup and shuffles

**Encounter setup:** RNG seeded from run seed + total floor + encounter ID samples variable composition and starting states.

**Shuffle RNG:** opening shuffles, reshuffles and random pile insertions share `Shuffle` across combats.

**Shuffling:** opening shuffles start from deck-order clones. Reshuffles first sort combined discard/draw cards by identity and upgrade level (`StableShuffle`). Sorting leaves copies tied despite different enchantments, persistent progress or combat state, so input order can affect results.

Each shuffle, including empty/singleton lists, seeds a child RNG from one parent `NextUnsignedLong` call, then uses Fisher–Yates and applies modifiers. Candidate count changes leave parent consumption unchanged.

**Ki Chant:** after shuffling to replenish a short draw pile, restores surviving pre-shuffle cards to the top in their original order.

**Discard order:** affects All for One with limited hand space and the shuffles used by Aggression and Drain Power. Frantic Escape's +1 combat cost per play can leave tied copies with different costs, changing which cost is drawn earlier.

**Random insertion:** for a pile of `n` cards, `CardPileCmd.Add` uses `Shuffle.NextInt(n + 1)` to select a uniform gap. Lifecycle guards run before the roll.

#### Enemy HP

**Generation:** `Niche` samples uniformly from the inclusive initial HP range, excluding `MaxHp` values already in the enemy list. An empty candidate set restores the full range. Every creation advances RNG once, including fixed ranges and singletons (`Creature.SetUniqueMonsterHpValue`).

**Order:** enemies are normally created and added sequentially, including summons. Death-triggered spawns roll before the dying enemy is removed. Gremlin Merc instead creates Fat, creates/adds Sneaky, then adds Fat: neither excludes the other's HP.

**Special cases:** Tough Egg's hatch rerolls its full hatchling range with `Niche`. Decimillipede segments adjust HP to distinct even values. Punch-Off's starting reductions use encounter RNG.

**Fixed-HP summons:** Eye with Teeth (6), Parafright (21), and Gas Bomb (7/8 by ascension).

#### Enemy AI

**Selection:** run-wide `MonsterAi` supplies move choices and Fabricator's bot identities. Random branches sample cumulative effective weights in declaration order, accounting for repetition limits, cooldowns and conditions. Singleton/all-zero branches advance RNG once; deterministic transitions leave it unchanged. Encounter-assigned openings use setup RNG.

**All-zero fallback:** all-zero branches always choose the first listed move. Flyconid can reach `Smash → Vulnerable Spores → Frail Spores → Smash`, making all effective weights zero; it then selects Vulnerable Spores.

**History and interruption:** `MonsterMoveStateMachine` retains its state log for weight checks. Stun returns to the stored move; Thieving Hopper's Flutter depletion uses a deterministic follow-up. Decimillipede cycles `Writhe → Constrict → Bulk`; after `Dead → Reattach`, it chooses equally among these attacks using shared AI RNG.

**Repeated enemy types:** Inklets and rats are covered below. Other cases:

| Enemy | Move pattern |
|---|---|
| Small Leaf Slimes beside Slithering Strangler | Random opening, then forced alternation through random branches. |
| Exoskeletons | After Enrage, choose Skitter/Mandibles equally; Skitter forces `Mandibles → Enrage`. The normal encounter's fourth copy has a random opening. |
| Scrolls of Biting | After the first Chew, choose Chomp/Chew equally; a second Chew forces `Chomp → More Teeth → Chew`. |

**Inklet death timing:** outers start with Jab, alternating it with a 50/50 Piercing Gaze/Whirlwind choice; the middle starts with Whirlwind. Kill the middle before its first random selection. Killing outer A before versus after one random selection leaves B's second and later selections one RNG advance apart, even with matching eligible moves.

**Rat eligibility:** Summon depends on its timer, shared limit, space and teammate intents. With Screech on cooldown and both attacks eligible, enabling Summon changes attack/attack odds `1/2, 1/2` to attack/attack/Summon odds `1/11, 1/11, 9/11`. The same roll can then select a different attack. After `Screech → Scratch`, blocking Summon forces Disease Bite, still advancing RNG.

**Rat selection order:** slots `first` through `fifth`; originals occupy the last three. Earlier Summon choices block later rats. With equal otherwise-eligible probability `p` and no existing Summon intent, successive rats have probabilities `p`, `(1-p)p`, etc. Existing teammate intents can also block earlier selectors.

**Rat history alternatives:** originals open with Scratch, Disease Bite and Screech. With Summon timer-blocked, kill the Screech starter and either attacker before the first random selection. The survivor offers Bite/Screech after Scratch or Scratch/Screech after Bite. Vanilla gives 50% SL availability of Screech; shared move rankings or marker-filtered independent uniform sequences give `2/3`, retaining each survivor's 50/50 odds. Across all three equally weighted opening-history pairs, both percentile sampling and shared priorities average `1/3` agreement.

**Cross-type advancement:** in `Leaf Slime S → Twig Slime M → Twig Slime S`, killing either small slime can shift Twig M's next roll. Leaf S's forced alternation advances AI RNG; Twig S's fixed attack leaves it unchanged.

**Survivor-choice alternatives:** Flyconid opens with `Smash → Frail Spores`; Twig Slime M with `Sticky Shot → attack`. Assume either can be killed before the next intent selection. The sole survivor uses the same next AI roll:

| Roll half | Flyconid survives | Twig M survives |
|---|---|---|
| Lower | Vulnerable Spores | Attack |
| Upper | Smash | Sticky Shot |

Exactly one kill yields a zero-damage next intent: 50% before seeing the intent; guaranteed with SL exploration.

**Same-type survivor alternatives:** leave an original rat at `Scratch → Disease Bite → Summon → Scratch` and its summoned copy opening with Scratch; remove other rats. Their random-selection counts are three and one. Kill either before Scratch executes. Both survivors offer Disease Bite (7 damage at A7+)/Screech (Frail, zero damage) at 50/50; Summon is spent for the original and timer-blocked for the copy. Vanilla's shared next roll gives the same result for either kill.

**Fabricator:** Fabricate selects Guardbot/Noisebot, then Zapbot/Stabbot; Fabricating Strike selects only Zapbot/Stabbot. Each draw excludes the last bot across both pools, so a defensive bot permits the previous offensive bot again. Full capacity forces Disintegrate; bots use fixed moves. Kill/stun timing changes selection timing, preserving bot order and identities.

#### Random enemy targeting

Direct random effects and automatic enemy targeting share run-wide `CombatTargets`, sampling uniformly among eligible enemies. Singletons advance RNG once; empty sets leave it unchanged. Automatic play and Lightning retain supplied targets; intrinsically random-hit effects roll per hit and allow repeats.

**Memento Mori:** selects the lowest-HP hittable enemy, breaking ties by enumeration order.

### Relics, shops and chests

#### Relic bags

**Two overlapping bags:** the player bag contains **122 ordinary relics** — 26 Common, 32 Uncommon, 38 Rare, 26 Shop (115 non-character-specific + 7 character-specific). The chest bag (`SharedRelicGrabBag`) contains only non-character-specific relics. Each bag shuffles its per-rarity lists separately.

**Rarity:** 50% Common / 33% Uncommon / 17% Rare, using player `Rewards` for ordinary rewards, event RNG for event rewards, `Shops` for shops and `TreasureRoomRelics` for chests. Fixed-rarity requests skip the roll.

**Identity draws:** ordinary rewards and Wongos draw from the player bag's front; shops draw two random-rarity relics and one Shop relic from its back. Chests draw from the chest bag's front.

**Consumption:** ordinary reward/shop generation removes the identity from both bags, even if declined or unbought. Chest generation removes it only from the chest bag. Acquiring a non-stackable relic removes it from both bags, preserving survivors' order; skipping the chest relic leaves the player bag unchanged.

One-rarity example, front at left; `K` is character-specific. Acquire and skip are alternative branches after generation:

| Stage | Chest bag | Player bag |
|---|---|---|
| Before chest | `B D A C` | `A K C B D` |
| Generate B | `D A C` | `A K C B D` |
| Acquire B | `D A C` | `A K C D` |
| Skip B | `D A C` | `A K C B D` |

**Eligibility:** `IsAllowed` failures are purged from every rarity in the queried bag; source filters retain skipped entries. Shops and Wongos require `IsAllowedInShops`, excluding Amethyst Aubergine (Common), Bowler Hat and Lucky Fysh (Uncommon), Old Coin and The Courier (Rare). Wongos is the only non-shop ordinary-bag caller with an identity filter. Relic Trader filters outgoing relics for tradability; replacements use ordinary eligibility.

**Filtered pulls:** remove the first eligible entry from the requested end. For one uniformly shuffled rarity with two shop-eligible identities and one shop-ineligible identity:

| First pull | Chance the next unrestricted front pull is shop-ineligible |
|---|---|
| None | `1/3` |
| Filtered front | `2/3` |
| Filtered back | `1/3` |

Front bias can affect several later positions, depending on bag composition.

**Chest probability:** with a uniform unseen player-bag order, acquiring an independently selected non-character-specific identity raises the character-specific chance at every remaining position from `C/N` to `C/(N-1)`; e.g. `5/100` → `5/99`. Here `N` counts remaining identities of one rarity and `C` its character-specific identities. These marginal probabilities assume no further observations or restrictions; preceding filtered draws can invalidate uniformity.

**Floor eligibility:** these 17 relics require `TotalFloor < 41` in standard single-player or `< 38` in multiplayer (`RelicLists` and `RelicModel.IsAllowed`): Amethyst Aubergine, Book of Five Rings, Bowler Hat, Dragon Fruit, Frozen Egg, Girya, Juzu Bracelet, Lasting Candy, Lucky Fysh, Meal Ticket, Molten Egg, Old Coin, Planisphere, Shovel, Toxic Egg, White Beast Statue and White Star. The cutoff uses total floor, not whether a chest was visited.

**Depletion:** single-player bags stay depleted; search from the requested rarity along Shop → Common → Uncommon → Rare, then Circlet. Multiplayer chest bags first refill empty requested rarities and can use a multiplayer fallback pool.

#### Shops, chests and relic events

**Tradable relics:** Ranwid and Relic Trader share `RelicModel.IsTradable`, which excludes Starter/Event/Ancient, upon-pickup, used-up, melted and pet-spawning relics.

| Source | Mechanics |
|---|---|
| Chests | Relics are generated on room entry; base gold rolls 42–52 inclusive with `Rewards` on opening (multiplied by 0.75 and truncated to 31–39 with Poverty). The chest must be opened before leaving, but its relic can be skipped. Pool and consumption rules: [relic bags](#relic-bags). |
| Neow — Silver Crucible | First treasure room is empty, with neither gold nor relics. |
| Wongos | Act 2; all players have ≥100 gold. Featured Rare costs 200 gold and is removed from stock when offered, even when unaffordable or declined, weakening consistency of later relic outcomes. Hidden Common costs 100 gold and is generated on purchase. Both require `IsAllowedInShops`. Leaving downgrades a random upgraded card, if any. |
| Wongos — Mystery Ticket | Costs 300 gold; pays three random relics after five combats. |
| Ranwid — relic sacrifice | Offers one uniformly selected tradable owned relic using event RNG; sacrificing it grants two hidden random relics, generated after removal. |
| Relic Trader | Shuffles tradable owned relics with event RNG to offer three trades. Generates and consumes all three replacements before choice, drawing from the player bag's front with event-RNG rarity rolls independent of outgoing rarity. Choose one; normally no leave. |
| Courier | 20% discount; removal never restocks; sale clears on restock. Restocked character cards retain type, colorless cards retain rarity. Relics roll ordinary rarity even in the Shop slot. Potions use ordinary rarity odds and can repeat displayed or just-purchased potions. Restocking stays within the same shop ordinal. |
| Trash Heap | Dive In costs 8 HP and grants a random relic from its special list; Grab grants 100 gold and directly adds a random card from its special ten-card list. |

#### Shop and Courier RNG

**Shared RNG:** initial stock and Courier restocks use player `Shops` for rarity, card/potion identity and prices; setting the sale card rerolls its price before halving. Any restock can change later stock across categories. Relic identities follow bag order within the selected rarity.

**Cards:** initial colorless slots request Uncommon/Rare; character cards fall back to the next available rarity. Generation excludes displayed cards, including the just-purchased card during restocking. Suppressed random upgrades still consume a check.

### Cards

**Card pools:** Common Power cards do not exist.

#### Card state and selection

**Combat card selection:** random selection, including random auto-play selection, normally uses `CombatCardSelection`. `NextItem` consumes zero for empty input and one for singletons. `TakeRandom` shuffles before taking, even for zero requested cards; see [shuffle mechanics](#combat-setup-and-shuffles) for parent consumption and `StableShuffle` ordering.

**Player-selected batches outside combat:** deck selectors and reward grids collect an unordered selection before applying effects. Enumeration can affect acquisition order (e.g. Sea Glass).

**Deck-selection operations:** upgrade (Smith), enchant (Gnarled Hammer), remove (Empty Cage), transform (Astrolabe, Claws, Wood Carvings), replace multiple cards with one (Amalgamator), store for return (Pael's Tooth), or copy (Dolly's Mirror). Wongos and Reflections downgrade randomly; reward selections acquire new occurrences.

**Persistent card state:** `SerializableCard.Equals` compares identity, upgrade level and enchantment while omitting card-specific saved properties.

Genetic Algorithm maintains `CurrentBlock = 1 + IncreasedBlock`; The Scythe maintains `CurrentDamage = 13 + IncreasedDamage`. Show Off's power retains the played copy until the next Shot resolves. A qualifying kill increases `IncreasedAim` on its linked deck card.

**Tinker Time** grants one configured Mad Science; later copies inherit its type/rider configuration.

**Dolly's Mirror** excludes Quest cards, including Spoils Map.

**Mad Science — Improvement:** after combat, permanently upgrades distinct eligible deck cards, one per power stack, using `CombatCardSelection`.

**Reflections:** uses event RNG to downgrade up to two distinct upgraded cards, then upgrade up to four distinct upgradable cards, including those just downgraded.

**Thieving Hopper:** appears at most once per supported run and steals once. Selects uniformly with `CombatCardSelection` from non-Quest draw/discard copies linked to a deck card (`DeckVersion`), using the first nonempty rarity/enchantment preference tier, or all candidates if every tier is empty (`ThieveryMove`). Theft removes the deck card; Hopper's death offers that same object as a skippable reward (`SwipePower`, `SpecialCardReward`). Escape or skipping leaves it removed.

**Pael's Tooth:** stores five player-selected removable, upgradable cards. After each combat, returns one random stored card upgraded, using `Rewards` RNG.

**Beautiful Bracelet:** enchants up to four random Swift-eligible deck cards with Swift 2, using `NonCombatGeneration` RNG.

**Power Cell:** samples zero-cost non-Innate cards before zero-cost Innate cards, shuffling each tier separately.

**Simpleton / The Fool:** re-evaluate hand candidates before each selection. Simpleton selects the lowest energy-cost tier without Unplayable (X last); The Fool excludes Unplayable cards.

#### Combat card generation and transformations

**Uniform identity draws:** these generators and the [seven card-generating potions](#potion-card-generation) share run-wide `CombatCardGeneration`, with no rarity roll. Factories retain unlock/player-count restrictions and exclude Basic/Ancient/Event rarities and cards disallowed by `CanBeGeneratedInCombat`.

**Mythic Form** samples eligible identities from its 22-card Tarot pool through `CombatCardSelection`, allowing repeats and generating unupgraded cards.

| Pool / filter | Ordinary costs | Free this turn |
|---|---|---|
| Own character | Stoke, Call of the Void, Choices Paradox | Discovery, Mad Science's Chaos effect, Vexing Puzzlebox |
| Own-character Attack | Calamity | Infernal Blade, Crossbow |
| Own-character Skill | — | Distraction |
| Fool Shoot | — | Blot Out the Sky |
| Own-character Power | Creative AI | Abundance, White Noise |
| Own-character Common | Hello World | — |
| Own-character zero-cost non-X | Jackpot | — |
| Own-character Ethereal | Big Hat | — |
| Colorless | Bundle of Joy, Jack of All Trades, Manifest Authority, Quasar, Spectrum Shift, Orange Dough, Toolbox, The Hierophant | — |

Metamorphosis generates own-character Attacks, free this combat. Splash offers three distinct Attacks from the combined other-character pools; the player-selected card is free this turn. The Lovers fills the hand from the same combined character pools, across card types. Jack of All Trades excludes itself.

**Ocarina:** before the first turn's hand draw, adds one ordinary-cost card from unlocked character pools with any Wah, Cho or Ki tag, using `CombatCardGeneration` and the combat factory's eligibility filters. Multi-tag cards appear once in the combined pool.

**Duplicates:** Stoke, Jackpot, Metamorphosis, Calamity and The Lovers allow repeats within a batch. Other factory batches require distinct identities; Creative AI and Call of the Void allow repeats across their separate single-card draws.

**Entropy:** the random combat transformation source. It transforms selected hand cards in returned selection order using `CombatCardGeneration` and the [default transformation pool](#permanent-transformations-and-direct-additions). Different originals can have different eligible lists, so order can change results. Coverage excludes fixed-result transformations and multiplayer Largesse.

#### Random energy costs

Confused, Slither and Snecko Oil share run-wide `CombatEnergyCosts`, rolling uniformly from **0–3**. Combat entry preserves its position. Confused/Slither rolls during Oil's draw shift its subsequent hand rerolls. These are the stream's only gameplay consumers.

| Source | Vanilla mechanics |
|---|---|
| Confused | Snecko Eye (Darv) and Fake Snecko Eye (Fake Merchant) apply it. Drawn owned cards with nonnegative original cost (`EnergyCost.Canonical`) receive a combat-long modifier. X cards store zero there, consuming a roll while remaining X. Snecko Eye also adds two cards to turn-start draws. |
| Slither | Wood Carvings' Snake enchantment. Rerolls its card on draw only while it remains in hand, with a combat-long modifier. Enchanting excludes X and Unplayable cards. |
| Snecko Oil | Draws seven, then iterates the resulting hand in hand order. Rerolls non-X cards with nonnegative unmodified energy cost until turn end or next play, whichever comes first. |

**Draw order:** powers resolve before cards and enchantments. Confused rolls, Kingly Kick applies its −1 discount, then Slither overwrites it with another roll. Hellraiser's earlier hook can play a drawn Strike before Slither checks hand presence.

#### Random orb generation

Chaos, Trash to Treasure and The Magician use run-wide `CombatOrbGeneration` to sample uniformly from Lightning, Frost, Dark, Plasma and Glass. They roll before channeling, so failed attempts consume RNG. With zero current slots, characters with no base slots gain one; Defect cannot channel (`OrbModel.GetRandomOrb`, `OrbCmd.Channel`).

#### Slippery Bridge selection

Offers select uniformly among eligible card copies using event RNG; duplicates count separately. Eternal prevents removal.

- **First offer:** removable non-Basic cards.
- **Rerolls:** record the rejected copy. Exclude rejected copies and the previous offer's entire identity from removable cards. Basics are allowed.
- **Empty candidates, including the first offer:** fall back to all removable copies. Keep the rejected set and reapply filters next reroll. Fallback can repeat a copy or identity before every copy has been offered.

#### Card reward offers

**Shared rarity offset:** starts at `-0.05` and returns to it after Rare combat rolls. Normal/elite non-Rare rolls grow it up to `0.40`. Boss rewards guarantee Rare and reset it; direct additions and Ancient entry leave it unchanged. Shops read it without updating it.

| Rule | A7+ | A0–6 |
|---|---|---|
| Base Rare chance: normal / elite / shop | 1.49% / 5% / 4.5% | 3% / 10% / 9% |
| Offset growth per non-Rare | `0.005` | `0.01` |
| Common/Uncommon upgrade chance: Acts 1 / 2 / 3 | 0% / 12.5% / 25% | 0% / 25% / 50% |

Add the offset to the base Rare chance. Base Uncommon chances are 37%/40%/37% for normal/elite/shop; a negative Rare threshold also reduces Uncommon odds. Initial A7+ normal rewards therefore have 0% Rare and 33.49% Uncommon. Rare cards receive no ordinary act-based upgrade chance.

**Base-odds offers:** Orrery, Lost Coffer, Brain Leech's Share Knowledge and Trial's Nondescript Guilty roll each slot independently, leaving the offset unread and unchanged. Common/Uncommon/Rare odds are 61.51%/37%/1.49% (60%/37%/3% at A0–6). Three-card offers can contain three Rares. Share Knowledge and Trial suppress random upgrades.

**Normal versus elite rewards:** both offer three distinct identities from the same character pool under the same upgrade rules. At A7+, normal offers have at most one Rare; elites can produce Rare → non-Rare → Rare, with a 0.5% final Rare chance after the intervening non-Rare.

| Source | Mechanics |
|---|---|
| Hefty Tablet | Choose one of three own-character Rares; Injury is added even if the Rare is skipped. |
| Glass Eye | Five three-card offers: two Common, two Uncommon and one Rare, from the character pool. No random upgrades. |
| Scroll Boxes | Choose one of two bundles, each with two Commons and one Uncommon; six distinct identities overall. Defect independently replaces each bundle with three Claws at 1% chance. |
| Room Full of Cheese — Gorge | Choose two of eight distinct Common character cards; no random upgrades. |
| Crystal Sphere | The board has one card-reward item for each of Common, Uncommon and Rare. Each recovered item gives a three-card offer of that rarity; vanilla identities and upgrade rolls use event RNG. |
| The Future of Potions | Offers the first three owned potions in slot order; event RNG independently assigns a card type to every owned potion. Trade one to choose from three upgraded character cards of its rarity/type: Common Attack/Skill or Uncommon/Rare Attack/Skill/Power. Rare/Event potions map to Rare cards; Common/Token to Common. |
| Lead Paperweight / Brain Leech — Rip | Choose one of two / three colorless cards respectively. Rip costs 5 HP and suppresses random upgrades. |
| Kaleidoscope | Two three-card offers; each independently selects three distinct other characters and generates one card from each using base rarity odds. |
| Colorful Philosophers | Choose another character's color, then receive one three-card offer per rarity (Common/Uncommon/Rare) from that pool. Ordinary upgrade rolls apply. |
| Sea Glass | Three five-card batches (Common, Uncommon, Rare) from one featured other character, processed separately by Wing Charm. Take any number from the combined display. No random upgrades. |
| Prismatic Gem / Dingy Rug | [Pool modification](#card-reward-pool-modification). |
| Lasting Candy | Adds a Power on alternating qualifying combat rewards (primary combat card rewards only, excluding Prayer Wheel, The Hunt, White Star and Dream Catcher) from the parent reward's modified pool, using the combat source's base rarity odds without its offset. Excludes existing offer identities unless no eligible alternative remains. |
| Wing Charm / earlier enchantments | Its late reward-options hook uses `Rewards` to select one Swift-eligible card per generation batch, including direct generation. Existing enchantments block Swift, including earlier Glitter's Glam, Fresnel Lens's Nimble on Block cards and Silken Tress's one-time Glam on `IsCardReward` offers. Ordinary modifiers precede late modifiers; late modifiers follow relic-list order. |

##### Card reward pool modification

Gem adds unlocked character pools unless the original pools are all colorless. Rug adds colorless Uncommon/Rare cards.

Both require the following.

- **Card-reward flag.** Set on `CardReward` offers. Absent on direct factory offers such as Share Knowledge, Room Full of Cheese, Hefty Tablet, Scroll Boxes, Lead Paperweight, Sea Glass, Kaleidoscope's per-card draws and direct additions.
- **Permitted pool modification.** Blocked on The Future of Potions, Colorful Philosophers, Brain Leech's Rip, Sea Glass, Kaleidoscope and Infested Automaton's Touch Core.

Both preserve filters. After any rarity roll, selection is uniform over eligible identities.

#### Permanent transformations and direct additions

**Random transformation results:** use the original card's pool; Quest cards and Event/Ancient/Token rarities use colorless. Token is the generated-card rarity of Shiv, Soul and similar cards. Ordinary results are Common/Uncommon/Rare; curses share one curse pool. Retain unlock/player restrictions and exclude the original identity. Combat transformations also require `CanBeGeneratedInCombat` and may use the Status pool.

`CardFactory` preserves pool order through filtering and selects a uniform eligible index, consuming one roll per card. Batches allow repeats. Permanent-transformation callers supply event RNG or player `Transformations`.

**Batch order:** Astrolabe, Morphic Grove and Trial use returned selection order; Pandora's Box uses deck order; Leafy Poultice uses Strike then Defend. `CardCmd.Transform` resolves results before sorting by recorded pile position. Different eligible lists can make the result multiset order-dependent, even when only one original can replace another. Identical ordered lists preserve the multiset, as with own-character Basic Strike/Defend batches such as Pandora's Box.

**Fixed transformations and inherited attributes:** Claws copies the original upgrade state and compatible enchantment to Maul (`Claws.CreateMaulFromOriginal`); Byrdine transforms the Byrd Swoop into God Byrd, preserving upgrade; Dowsing transforms into Abundance on its fourth `?` room.

**Direct additions:** use `Rewards`, `NonCombatGeneration` or event RNG. Infested Automaton and Fried Eel roll [base rarity odds](#card-reward-offers-1) before identity, independently of combat offsets. Unavailable rarities advance Common → Uncommon → Rare → Common. Arcane Scroll and random curse grants select uniformly from eligible identities.

| Source | Mechanics |
|---|---|
| Neow — Leafy Poultice | Transforms the first Basic Strike and Defend. |
| Pandora's Box | Transforms all removable Basic Strikes/Defends. |
| Darv — Astrolabe | Transforms three selected cards and upgrades the results. |
| Infested Automaton — Study / Touch Core | Directly adds one random own-character Power / zero-cost non-X card. |
| Endless Conveyor — Fried Eel | Directly adds one random colorless card. |
| Neow — Arcane Scroll | Directly adds one random own-character Rare card. |
| Neow — Neow's Bones | Grants two random eligible Neow relics and directly adds one random curse eligible for modifier generation. |
| Vakuu — Distinguished Cape | Directly adds two distinct random eligible curses. |
| Museum of Torture | Directly adds one random modifier-eligible curse using `NonCombatGeneration`. |
| Waterfall of Obvious Secrets | Directly adds one own-character Rare card using `Rewards`, with no rarity or random-upgrade roll. |

### Potions

**Potion drops:** the shared probability starts at 40%; a drop subtracts 10 percentage points, a miss adds 10. Elites add 12.5 points to the check. Checks use `Rewards`; forced drops skip the roll and probability update. Act and Ancient entry preserve the probability.

**Potion factories:** roll 65% Common / 25% Uncommon / 10% Rare, then draw an identity. Batches have distinct identities; separate calls can repeat them. Generation consumes RNG even if acquisition later fails through full slots or Sozu.

| Source | Mechanics |
|---|---|
| Ranwid / Stone of All Time | Select one owned potion uniformly in occupied-slot order using event RNG. |
| White Beast Statue | Forces combat potion rewards, freezing drop probability until removed. Normally tradable at Relic Trader. The final boss generates no ordinary rewards or drop check. |
| Alchemize | Generates one potion using `CombatPotionGeneration`, excluding Fairy in a Bottle, Fruit Juice and Regen Potion. Attempts generation even with full slots. |
| Entropic Brew / Delicate Frond | Fill empty slots with unrestricted generation using `NonCombatGeneration`, stopping on the first failed acquisition. Brew works outside combat; Frond triggers before combat. |
| Fixed-rarity random potions | Potion Courier's Ransack gives Uncommon; Crystal Sphere specifies the rarity and selects identity with event RNG. |
| Uniform-identity event potions | Battleworn Dummy, Endless Conveyor, The Legends Were True, Wellspring and Wuppy in Trouble select uniformly from eligible potion identities. |
| Multi-potion factory calls | Initial shop stock: 3; Alchemical Coffer on acquisition: 4; Phial Holster on acquisition: 2. |
| Phial Holster | Adds one slot but generates two potions, so its second grant can fail. |
| Cauldron | Shop relic offering five separate potion rewards on acquisition. |

#### Potion card generation

These seven combat-only potions use the [combat-card factories](#combat-card-generation-and-transformations-1), with pools unchanged by Dingy Rug or Prismatic Gem:

| Potion | Result |
|---|---|
| Attack / Skill / Power | Offer three distinct own-character cards of the specified type. Choose one free this turn, or skip. |
| Colorless | Same choice, from three distinct colorless cards. |
| Cosmic Concoction | Add three distinct upgraded colorless cards. |
| Orobic Acid | Add one own-character Attack, Skill and Power, each free this turn. |
| Bottled Song | Add one Wah, then Cho, then Ki card from unlocked character pools, each free this turn. Separate draws permit a multi-tag identity to repeat across tags. |

Snecko Oil is also combat-only; see [random energy costs](#random-energy-costs-1).

### Combat gold

Combat gold uses the player's shared `Rewards` RNG to sample uniformly from inclusive ranges: **10–20 normal, 35–45 elite**. Poverty (A3+) multiplies endpoints by 0.75 and truncates before rolling: **7–15 normal, 26–33 elite**.

**Bowler Hat:** multiplies each gold gain by 1.25; `PlayerCmd.GainGold` then truncates to an integer.

| Exception | Gold |
|---|---|
| Fake Merchant | Fixed 300, unaffected by Poverty. |
| Battleworn Dummy | All three event combats omit normal combat rewards. |
| Gremlin Merc | Normal gold unless Fat Gremlin escapes: halve the range if no gold was stolen, otherwise omit the gold reward. Round reduced endpoints before rolling. |
| Bosses | Fixed 100 (75 with Poverty); the final boss omits ordinary rewards. |

Recovered stolen gold, Royalties and Amethyst Aubergine are separate fixed gold gains.

### Run-save checkpoints

**Loading uses the last checkpoint.** `Save and Quit` returns to the menu without taking a new snapshot.

| Situation | Save timing |
|---|---|
| Map-node entry, all room types | After exiting the previous room, before resolving `?`, selecting the event/encounter or generating contents. Loading regenerates the destination. |
| Ordinary event, shop, rest site, chest | No checkpoint for choices, purchases, rewards or completion. |
| Normal, elite and boss combat | After victory hooks, before ordinary room-end reward generation and selection. Loading regenerates those rewards. |
| Ancient | On completion; loading restores it as finished. |
| Event-created combat | Victory saves the parent-event reconstruction data; starting combat adds no checkpoint. |
