const test = require('node:test');
const assert = require('node:assert/strict');
const { snapshot, metadata, modelHistory, extensionForCheckpoint } = require('./model.cjs');

const card = id => ({ id: `CARD.${id}`, current_upgrade_level: 1, floor_added_to_deck: 2 });
const history = stats => ({ map_point_history: [[{
  rooms: [{ room_type: 'monster', model_id: 'ENCOUNTER.EXAMPLE' }], player_stats: [stats],
}]] });

test('snapshots preserve gameplay properties without duplicating occurrence bookkeeping', () => {
  const original = { ...card('STRIKE'), enchantment: { id: 'ENCHANTMENT.SWIFT', amount: 2 },
    props: { strings: [{ name: 'SeedlineOccurrence', value: '{"Address":"test"}' },
      { name: 'PermanentEffect', value: 'keep' }], ints: [{ name: 'damage', value: 9 }] } };
  const before = structuredClone(original);
  assert.deepEqual(snapshot(original), { id: 'CARD.STRIKE', current_upgrade_level: 1,
    enchantment: original.enchantment, props: { strings: [{ name: 'PermanentEffect', value: 'keep' }], ints: original.props.ints } });
  assert.deepEqual(original, before);
});

test('modeled groups preserve copies, item ordering and multiple selected positions', () => {
  const run = history({ card_choices: [
    { card: card('STRIKE'), was_picked: true }, { card: card('STRIKE'), was_picked: false },
    { card: card('DEFEND'), was_picked: true }, { card: card('BASH'), was_picked: false },
  ] });
  const before = structuredClone(run);
  const result = modelHistory(run, 'snapshots');
  assert.equal(result.offers.length, 2);
  assert.deepEqual(result.offers[0].selected, [0, 2]);
  assert.equal(result.offers[0].items[0].value.id, result.offers[0].items[1].value.id);
  assert.notEqual(result.offers[0].items[0].entry, result.offers[0].items[1].entry);
  assert.deepEqual(run, before);
});

test('gained cards represented by choices are counted once using multiset matching', () => {
  const run = history({ card_choices: [{ card: card('STRIKE'), was_picked: true }],
    cards_gained: [card('STRIKE'), card('STRIKE'), card('BASH')] });
  const result = modelHistory(run, 'snapshots');
  assert.equal(result.offers.length, 3);
  assert.equal(result.offers.filter(o => o.kind === 'grant').length, 2);
});

test('snapshot candidate is independent of choice-list references', () => {
  const result = modelHistory(history({ card_choices: [{ card: card('STRIKE'), was_picked: false }],
    relic_choices: [{ choice: 'RELIC.ANCHOR', was_picked: true }] }), 'snapshots');
  assert.ok(result.offers.every(o => o.items.every(i => i.value !== undefined && i.ref === undefined)));
});

test('checkpoint projection reuses existing run ID and reload count', () => {
  const original = metadata();
  const projected = extensionForCheckpoint(original);
  assert.equal(projected.run_id, undefined);
  assert.equal(projected.reloads, undefined);
  assert.ok(original.run_id);
  assert.equal(original.reloads, 0);
});

test('transformation candidates preserve both sides without vanilla-list index coupling', () => {
  const original = card('STRIKE'), result = card('BASH');
  const modeled = modelHistory(history({ cards_transformed: [{ original_card: original, final_card: result }] }), 'snapshots');
  assert.deepEqual(modeled.offers[0].original, snapshot(original));
  assert.deepEqual(modeled.offers[0].items[0].value, snapshot(result));
});

test('measured serializer reproduces the original input byte counts', () => {
  const report = require('./results.json');
  const measured = report.measurements.filter(m => m.original_size_matches !== undefined);
  assert.ok(measured.length > 0);
  assert.ok(measured.every(m => m.original_size_matches));
  assert.ok(report.measurements.every(m => m.after_bytes - m.before_bytes === m.added_bytes));
  for (const row of report.measurements.filter(m => m.format === 'history')) {
    assert.equal(row.compact_after_bytes - row.compact_before_bytes, row.compact_added_bytes);
    assert.equal(row.cloud_capacity_before, Math.min(100, Math.floor(5242880 / row.before_bytes)));
    assert.equal(row.cloud_capacity_after, Math.min(100, Math.floor(5242880 / row.after_bytes)));
    assert.equal(row.cloud_capacity_compact_after, Math.min(100, Math.floor(5242880 / row.compact_after_bytes)));
  }
});
