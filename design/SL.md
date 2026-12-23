# Save/load compatibility

Match vanilla save/load (SL) behavior unless doing so is too difficult to implement, is unfair or illogical, or substantially harms same-seed consistency.

On reload, [Seedline's design](DESIGN.md) applies except where overridden below.

## Retained observations

An **observation** is information the game reveals to the player.

Save the observations below with the current checkpoint; they expire at the next checkpoint or in a separate run. Reloading restores the checkpoint's [original gameplay state](DESIGN.md#saved-state) and observations from all attempts.

[Grade SL](DESIGN.md#deviation-grading) by the outcomes still attainable after each retained observation.

## [Crystal Sphere](DESIGN.md#crystal-sphere-minigame)

Both payment options share observations. Count each accepted divination in full, even if interrupted.

Random Foreseer's clairvoyance reveals the entire board through the fog. The layout and card rarities stay fixed from then on, including after reload.

**Reflections:** preserve earlier attempts' player-visible content at each exposed board coordinate, including empty cells. Test cleared-cell symmetry only within the current attempt.

**Card rarity:** banner discovery order spans all attempts.

**Tradeoff:** different probing orders across retries can leave different reward combinations available, weakening same-seed consistency.
