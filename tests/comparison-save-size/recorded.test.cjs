const test = require('node:test');
const assert = require('node:assert/strict');
const report = require('./recorded-results.json');

test('recorder fixtures measure history and checkpoint fields independently', () => {
  assert.equal(report.game_build, 'v0.114.0/a7b9a9c0');
  assert.equal(report.source, 'in-engine recorder fixtures, not complete-run estimates');
  assert.equal(report.fixtures.length, 8);
  assert.equal(new Set(report.fixtures.map(row => row.name)).size, report.fixtures.length);
  for (const row of report.fixtures) {
    assert.ok(Number.isInteger(row.offers) && row.offers > 0);
    assert.equal(row.history_compact_bytes - row.history_without_comparison_compact_bytes,
      row.comparison_bytes + Buffer.byteLength(',"seedline_comparison":'));
    const checkpointAdded = row.checkpoint_bytes - row.checkpoint_without_comparison_bytes;
    assert.ok(checkpointAdded > 0 && checkpointAdded < row.comparison_bytes);
  }
});
