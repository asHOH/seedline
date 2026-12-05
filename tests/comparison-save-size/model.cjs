// Proposed-format sizing, not a migration or a reconstruction of historical offers.
const fs = require('node:fs');
const path = require('node:path');
const cp = require('node:child_process');
const crypto = require('node:crypto');

const BUILD = 'v0.114.0/a7b9a9c0';
const key = (...parts) => JSON.stringify(parts);
const hash = text => crypto.createHash('sha256').update(text).digest('hex');
const clone = value => structuredClone(value);

function occurrence(card) {
  const value = card?.props?.strings?.find(p => p.name === 'SeedlineOccurrence')?.value;
  if (!value) return null;
  try { return JSON.parse(value).Address; } catch { return null; }
}

function snapshot(value) {
  const copy = clone(value);
  if (copy && typeof copy === 'object') {
    delete copy.floor_added_to_deck;
    delete copy.was_chosen;
    if (copy.props?.strings) {
      copy.props.strings = copy.props.strings.filter(p => p.name !== 'SeedlineOccurrence');
      if (!copy.props.strings.length) delete copy.props.strings;
      if (!Object.keys(copy.props).length) delete copy.props;
    }
  }
  return copy;
}

function payload(entry, field) {
  return field === 'card_choices' ? entry.card : field === 'cards_gained' ? entry
    : field === 'ancient_choice' ? entry : entry.choice;
}

function metadata() {
  return {
    schema_version: 1,
    complete: true,
    run_id: '00000000-0000-0000-0000-000000000001',
    environments: [{ from: 0, game_build: BUILD, seedline_version: '0.1.10',
      mods: [{ id: 'BaseLib', version: '3.6.0' }, { id: 'ExampleContent', version: '1.2.0' }] }],
    reloads: 0,
    map_coords: [],
    offers: [],
  };
}

function item(entry, field, index, address, strategy, fallback) {
  const value = payload(entry, field);
  const out = strategy === 'snapshots' || fallback
    ? { value: snapshot(value) } : { ref: [field, index] };
  // Existing card occurrences already carry entry addresses. Standalone values do not.
  if (!(out.ref && field === 'card_choices' && occurrence(value)))
    out.entry = occurrence(value) || address;
  return out;
}

function modelHistory(run, strategy = 'refs', fallbackEvery = 0) {
  const data = metadata();
  let ordinal = 0, totalItems = 0;
  const counters = { cards: 0, relics: 0, potions: 0, ancient: 0 };
  for (const [act, points] of (run.map_point_history || []).entries()) {
    // Current histories do not contain these coordinates. Model two small integers per map point.
    data.map_coords.push(points.map((_, index) => [index % 7, index]));
    for (const [point, location] of points.entries()) {
      const stats = location.player_stats?.[0];
      if (!stats) continue;
      const shop = location.rooms?.some(r => r.room_type === 'shop');
      const source = location.rooms?.[0]?.model_id || 'ROOM.UNKNOWN';
      for (const [field, kind, width] of [
        ['card_choices', 'cards', shop ? 7 : 3],
        ['relic_choices', 'relics', shop ? 3 : 1],
        ['potion_choices', 'potions', shop ? 3 : 1],
        ['ancient_choice', 'ancient', Number.MAX_SAFE_INTEGER],
      ]) {
        const entries = stats[field] || [];
        for (let start = 0; start < entries.length; start += width) {
          const batch = entries.slice(start, start + width);
          const address = kind === 'cards'
            ? key('card triple', 'IRONCLAD', 'non-Rare', counters[kind]++)
            : key('comparison opportunity', shop ? 'shop' : kind, counters[kind]++);
          const record = { at: [act, point, 0], source, address, kind: shop ? 'shop' : kind,
            state: 'closed', selected: [], items: [] };
          batch.forEach((entry, slot) => {
            const entryAddress = kind === 'cards' ? key('card triple', 'IRONCLAD', 'non-Rare', ordinal, slot)
              : key(kind === 'relics' ? 'relic identity' : kind === 'potions' ? 'potion identity' : 'ancient option',
                shop ? 'shop' : 'generic', 'Common', ordinal, slot);
            const fallback = fallbackEvery > 0 && ++totalItems % fallbackEvery === 0;
            const next = item(entry, field, start + slot, entryAddress, strategy, fallback);
            if (shop) next.price = 150;
            record.items.push(next);
            if (entry.was_picked || entry.was_chosen) record.selected.push(slot);
          });
          data.offers.push(record);
          ordinal++;
        }
      }
      // Account for acquisitions absent from card_choices (notably bought cards and direct gifts).
      // Match by gameplay snapshot as a sizing heuristic, not an identity reconstruction.
      const represented = (stats.card_choices || []).filter(e => e.was_picked)
        .map(e => JSON.stringify(snapshot(e.card)));
      for (const [index, gained] of (stats.cards_gained || []).entries()) {
        const representedIndex = represented.indexOf(JSON.stringify(snapshot(gained)));
        if (representedIndex >= 0) { represented.splice(representedIndex, 1); continue; }
        const address = occurrence(gained) || key('card occurrence', shop ? 'shop' : 'direct grant', ordinal, 0);
        const value = item(gained, 'cards_gained', index, address, strategy,
          fallbackEvery > 0 && ++totalItems % fallbackEvery === 0);
        if (shop) value.price = 150;
        data.offers.push({ at: [act, point, 0], source, address, kind: shop ? 'shop' : 'grant',
          state: 'closed', selected: [0], items: [value] });
        ordinal++;
      }
      for (const transform of (stats.cards_transformed || [])) {
        const address = occurrence(transform.final_card) || key('permanent transformation', source, ordinal);
        const value = { value: snapshot(transform.final_card), entry: address };
        data.offers.push({ at: [act, point, 0], source, address, kind: 'transform',
          state: 'closed', selected: [0], items: [value], original: snapshot(transform.original_card) });
        ordinal++;
      }
    }
  }
  return data;
}

function extensionForCheckpoint(data) {
  const copy = clone(data);
  delete copy.run_id; // Existing checkpoint run_id owns this value.
  delete copy.reloads; // Existing num_reloads owns this value.
  return copy;
}

function files(root, pattern) {
  const result = cp.spawnSync('rg', ['--files', root, '-g', pattern], { encoding: 'utf8', maxBuffer: 16 * 1024 * 1024 });
  if (result.status > 1) throw new Error(result.stderr);
  return result.stdout.trim().split(/\r?\n/).filter(Boolean).sort();
}

function collect(root) {
  const found = new Map();
  for (const filename of files(root, '*.run')) {
    const raw = fs.readFileSync(filename, 'utf8');
    const run = JSON.parse(raw);
    if (run.build_id !== 'v0.114.0' || run.players?.length !== 1) continue;
    const digest = hash(raw);
    if (!found.has(digest)) found.set(digest, { raw, run, digest });
  }
  return [...found.values()];
}

function buildInput(root, cache) {
  const histories = collect(root);
  const cases = [];
  for (const [index, { run, raw, digest }] of histories.entries()) {
    const data = modelHistory(run);
    const base = { ...run, seedline: true };
    // Holding the old marker constant isolates extension growth from participation marking.
    for (const [variant, extension] of [
      ['metadata', metadata()],
      ['references', data],
      ['fallback_20pct', modelHistory(run, 'refs', 5)],
      ['snapshots', modelHistory(run, 'snapshots')],
    ]) {
      cases.push({ name: `history-${index}-${variant}`, format: 'history', variant,
        sample: index, sha256: digest, original_bytes: Buffer.byteLength(raw),
        original: run, base, proposed: { ...base, seedline_comparison: extension },
        facts: { won: run.win, points: run.map_point_history.flat().length,
          marked: run.seedline === true, offers: extension.offers.length,
          items: extension.offers.reduce((n, o) => n + o.items.length, 0),
          modded_shape: run.players[0].character === 'CHARACTER.FOOL' || !!run.modifiers.length } });
    }
  }
  const checkpointFiles = files(cache, 'current_run.save');
  let checkpoint;
  for (const filename of checkpointFiles) {
    try {
      const raw = fs.readFileSync(filename, 'utf8'), parsed = JSON.parse(raw);
      if (parsed.seedline?.game_build === BUILD && parsed.seedline.schema_version === 1 &&
          parsed.players?.length === 1 && parsed.map_point_history?.flat().length === 1) {
        checkpoint = { parsed, raw };
        break;
      }
    } catch { /* Unrelated or incomplete fixtures are not candidates. */ }
  }
  if (!checkpoint) throw new Error('No current-build one-point Seedline checkpoint fixture found.');
  const base = checkpoint.parsed;
  const largest = histories.filter(h => h.run.win).sort((a, b) =>
    modelHistory(b.run).offers.length - modelHistory(a.run).offers.length)[0];
  if (!largest) throw new Error('No completed current-build single-player workload found.');
  for (const [name, history, data] of [
    ['opening', base.map_point_history, modelHistory(base)],
    ['full_run_projection', largest.run.map_point_history, modelHistory(largest.run, 'snapshots')],
  ]) {
    const projected = { ...base, map_point_history: history };
    cases.push({ name: `checkpoint-${name}`, format: 'checkpoint', variant: name,
      original: base, original_bytes: Buffer.byteLength(checkpoint.raw), base: projected,
      proposed: { ...projected, seedline: { ...base.seedline,
        comparison: extensionForCheckpoint(data) } },
      facts: { offers: data.offers.length, projected: name !== 'opening' } });
  }
  const normal = modelHistory(largest.run, 'snapshots');
  const stress = clone(normal);
  const card = clone(normal.offers.find(o => o.kind === 'cards'));
  const shop = clone(normal.offers.find(o => o.kind === 'shop'));
  for (let i = 0; i < 100; i++) {
    stress.offers.push({ ...clone(card), address: key('card triple', 'IRONCLAD', 'non-Rare', 100 + i),
      state: 'rerolled', parent: 0 });
  }
  for (let i = 0; i < 100; i++) {
    stress.offers.push({ ...clone(shop), address: key('comparison opportunity', 'Courier', i),
      items: [clone(shop.items[0])], selected: [0], parent: 1 });
  }
  // High-volume synthetic records, not an estimate of normal play frequency.
  const stressBase = { ...largest.run, seedline: true };
  cases.push({ name: 'history-stress', format: 'history', variant: 'stress', base: stressBase,
    proposed: { ...stressBase, seedline_comparison: stress }, facts: { extra_rerolls: 100, extra_restocks: 100 } });
  const changed = metadata();
  changed.environments.push({ from: 42, game_build: BUILD, seedline_version: '0.1.11', mods: [] });
  cases.push({ name: 'metadata-version-transition', format: 'history', variant: 'transition',
    base: { seedline_comparison: metadata() }, proposed: { seedline_comparison: changed } });
  return { method: { build: BUILD, unique_current_build_histories: histories.length,
    duplicate_policy: 'SHA-256 of raw file bytes',
    assumptions: ['Non-shop card lists are partitioned in threes for sizing only, not reconstructed offers.',
      'Shop lists use batches of 7 cards / 3 relics / 3 potions, with modeled price 150.',
      'Addresses, source grouping, selected order, two example mod versions and fallback frequency are modeled.',
      'Map coordinates are modeled as two small integers per history point; historical coordinates are unavailable.',
      'Unmatched cards_gained and transformation results add records; matching is a sizing heuristic only.',
      'Current-build full runs include modded content and are size workloads, not eligibility evidence.',
      'Checkpoint full-run projection retains opening gameplay state, replacing only map history.',
      'Stress adds 100 three-card rerolls and 100 single-item restocks; it is not a gameplay frequency estimate.'] }, cases };
}

module.exports = { metadata, snapshot, occurrence, modelHistory, extensionForCheckpoint, buildInput };
if (require.main === module) {
  const [output, root = path.join(process.env.APPDATA, 'SlayTheSpire2'), cache = '.cache'] = process.argv.slice(2);
  if (!output) throw new Error('Usage: node model.cjs OUTPUT [GAME_USER_DATA] [FIXTURE_CACHE]');
  fs.mkdirSync(path.dirname(output), { recursive: true });
  fs.writeFileSync(output, JSON.stringify(buildInput(root, cache)));
}
