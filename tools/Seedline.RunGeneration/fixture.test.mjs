import assert from 'node:assert/strict'
import { createHash } from 'node:crypto'
import { readFileSync } from 'node:fs'
import { test } from 'node:test'
import { compare, validate } from './fixture.mjs'

function load(file) {
  const path = new URL('../../tests/' + file + '.run', import.meta.url)
  const bytes = readFileSync(path)
  return [JSON.parse(bytes), { path, sha256: createHash('sha256').update(bytes).digest('hex') }]
}
const [original, originalRef] = load('inspection-histories/1797361345')
const [repeat, repeatRef] = load('inspection-histories/1797362837')
const [chef, chefRef] = load('comparison-fixtures/conveyor/histories/1797435563')
const [buyer, buyerRef] = load('comparison-fixtures/conveyor/histories/1797435476')
const request = (h, reference, purpose = reference ? 'partner' : 'target') => ({ purpose, reference,
  seed: h.seed, ascension: h.ascension, stopFloor: h.was_abandoned ? h.map_point_history.flat().length : 0,
  picks: [], expect: [] })
const result = { applied: 1, failed: 0, choices: [] }

test('only explicit controls accept identical gameplay with different timing and recorder data', () => {
  const copy = structuredClone(repeat)
  copy.players[0].deck[0].props.strings[0].value = 'another address'
  assert.equal(compare(original, copy).identical, true)
  const plan = { ...request(copy, originalRef), expect: ['2/map/5,1'] }
  assert.throws(() => validate(copy, plan, result), /No gameplay difference/)
  assert.equal(validate(copy, { ...plan, purpose: 'target' }, result).purpose, 'target')
  assert.equal(validate(copy, { ...plan, purpose: 'control' }, result).purpose, 'control')
  assert.throws(() => validate(copy, request(copy, repeatRef, 'control'), result), /Same recording/)
  copy.ascension--
  assert.throws(() => compare(original, copy), /Different ascension/)
})

test('same route with different decisions is a valid comparison', () => {
  const plan = request(chef, buyerRef)
  const { comparison } = validate(chef, plan, result)
  assert.equal(comparison.firstChangedFloor, 4)
  assert.equal(comparison.differentNodes, 0)
  assert.throws(() => validate(chef, request(chef, buyerRef, 'control'), result), /Control diverged/)
  assert.throws(() => validate(chef, { ...plan, reference: undefined }, result), /Missing reference/)
  const changed = { ...plan.reference, sha256: 'wrong' }
  assert.throws(() => validate(chef, { ...plan, reference: changed }, result), /Reference changed/)
})

test('abandoning a matching route early is not a divergent partner', () => {
  const shorter = structuredClone(chef)
  shorter.seedline_comparison.run_id = 'early-stop'
  shorter.seedline_comparison.map_coords[0].length = 5
  shorter.map_point_history[0].length = 5
  shorter.map_point_history[0][4].player_stats[0].current_hp = 0
  assert.equal(compare(chef, shorter).firstChangedFloor, 5)
  assert.throws(() => validate(shorter, request(shorter, chefRef), result), /No gameplay difference/)
  assert.equal(validate(shorter, request(shorter, buyerRef), result).purpose, 'partner')
})

test('the requested room, actual selection and intervention log must agree', () => {
  const selected = '4/event/ENDLESS_CONVEYOR.pages.INITIAL.options.OBSERVE_CHEF.title'
  const plan = { ...request(chef), expect: ['4/room/EVENT.ENDLESS_CONVEYOR', '4/map/3,3'], picks: [selected] }
  const log = { ...result, choices: [{ selected }] }
  assert.equal(validate(chef, plan, log).purpose, 'target')
  assert.throws(() => validate(chef, plan, result), /Unmatched/)
  assert.throws(() => validate(buyer, plan, log), /Not recorded/)
  assert.throws(() => validate(chef, { ...plan, expect: ['3/room/EVENT.ENDLESS_CONVEYOR'] }, log), /Not recorded/)
  assert.throws(() => validate(chef, request(chef), result), /Specify a target/)
})

test('receiving a potion does not prove it was used', () => {
  const check = id => {
    const [h] = load('comparison-fixtures/potion-grants/histories/' + id)
    return validate(h, { ...request(h), expect: ['3/potion/OROBIC_ACID'] }, result)
  }
  assert.equal(check('1797443289').purpose, 'target')
  assert.throws(() => check('1797443201'), /Not recorded/)
})
