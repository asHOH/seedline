import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { createHash } from 'node:crypto'
import { copyFileSync, mkdirSync, mkdtempSync, readFileSync, rmSync, symlinkSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { dirname, join } from 'node:path'
import { test } from 'node:test'
import { brotliCompressSync } from 'node:zlib'
import { compare, coverage, validate } from './fixture.mjs'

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

test('only the chef route uses the shared Acid before the Conveyor', () => {
  const [left] = load('comparison-fixtures/potion-grants/histories/1798095882')
  const [right] = load('comparison-fixtures/potion-grants/histories/1798095950')
  const { differentNodes, floors } = compare(left, right)
  assert.equal(differentNodes, 0)
  assert.notEqual(floors[0], floors[1])
  for (const h of [left, right]) {
    assert.ok(h.map_point_history[0][1].player_stats[0].potion_choices.some(
      p => p.choice === 'POTION.OROBIC_ACID' && p.was_picked))
  }
  const check = h => validate(h, { ...request(h), expect: ['3/potion/OROBIC_ACID'] }, result)
  assert.equal(check(right).purpose, 'target')
  assert.throws(() => check(left), /Not recorded/)
})

test('an event chosen on any floor must still match the recorded floor and option', () => {
  const choice = 'event/ENDLESS_CONVEYOR.pages.INITIAL.options.OBSERVE_CHEF.title'
  const plan = { ...request(chef), picks: ['any/' + choice] }
  const log = floor => ({ ...result, choices: [{ selected: floor + '/' + choice }] })
  validate(chef, plan, log(4))
  assert.throws(() => validate(chef, plan, log(5)), /Not recorded/)
  assert.throws(() => validate(buyer, plan, log(4)), /Not recorded/)
  assert.throws(() => validate(chef, { ...plan, picks: ['5/' + choice] }, log(4)), /Unmatched/)
})

const [loss] = load('inspection-histories/coverage/1798098014')
const [win] = load('inspection-histories/coverage/1798098197')

test('the same Hopper reward is unopened on defeat and picked before the winner’s rerolls', () => {
  const left = coverage(loss), right = coverage(win)
  assert.equal(left.ending, 'defeat')
  assert.equal(loss.killed_by_encounter, 'ENCOUNTER.QUEEN_BOSS')
  assert.equal(right.ending, 'win')
  assert.deepEqual(compare(loss, win).floors, [49, 49])
  assert.deepEqual(left.spoilsMap, [])
  assert.deepEqual(right.spoilsMap, [3])
  assert.deepEqual(left.hopper, { floor: 19, outcome: 'unclaimed' })
  assert.deepEqual(right.hopper, { floor: 19, outcome: 'recovered' })
  const hopper = h => h.map_point_history[1][1].player_stats[0]
  for (const h of [loss, win]) assert.equal(hopper(h).cards_removed[0].id, 'CARD.FIGHT_ME')
  assert.equal(hopper(loss).gold_gained, 0)
  assert.equal(hopper(win).gold_gained, 10)
  assert.deepEqual(right.rerolls, [21, 24, 28, 30, 36, 43])
  for (const source of ['GoldReward.OnSelect', 'CardReward.OnSelect']) {
    const reward = h => h.seedline_comparison.offers.find(o =>
      o.source === source && o.at[0] === 1 && o.at[1] === 1)
    const left = reward(loss), right = reward(win)
    assert.equal(left.address, right.address)
    assert.equal(left.state, 'closed')
    assert.deepEqual(left.actions, [])
    assert.equal(right.actions.at(-1).result, 'success')
  }
  const picked = (h, card) => validate(h, { ...request(h), expect: ['19/card/' + card] }, result)
  picked(win, 'HAVOC')
  assert.throws(() => picked(win, 'ASHEN_STRIKE'), /Not recorded/)
  assert.throws(() => picked(loss, 'HAVOC'), /Not recorded/)

  const bloodletting = (h, floor) => h.map_point_history.flat()[floor - 1].player_stats[0].card_choices
    .find(c => c.was_picked && c.card.id === 'CARD.BLOODLETTING').card
  assert.equal(bloodletting(loss, 38).enchantment.id, 'ENCHANTMENT.GLAM')
  assert.equal(bloodletting(win, 35).enchantment, undefined)
})

test('Attack Potion offers match across floors, with only the first pick differing', () => {
  const uses = h => {
    const { sequence_steps, potion_cards } = h.seedline_comparison
    return sequence_steps.flatMap(([floor, address, before, , action], i) =>
      address === '["potion effect","ATTACK_POTION"]' && action === 'use'
        ? [[floor, before, potion_cards[i].map(c => c.id), potion_cards[i].filter(c => c.chosen).map(c => c.id)]]
        : [])
  }
  const first = ['CARD.HOWL_FROM_BEYOND', 'CARD.CONFLAGRATION', 'CARD.PERFECTED_STRIKE']
  const second = ['CARD.HOWL_FROM_BEYOND', 'CARD.BODY_SLAM', 'CARD.FIGHT_ME']
  assert.deepEqual(uses(loss), [[30, 0, first, []], [45, 1, second, ['CARD.FIGHT_ME']]])
  assert.deepEqual(uses(win), [[28, 0, first, ['CARD.CONFLAGRATION']], [33, 1, second, ['CARD.FIGHT_ME']]])
})

test('interventions require a completed smith and a recorded Attack Potion offer without a pick', () => {
  const h = structuredClone(loss)
  const check = step => validate(h, { ...request(h), expect: [step] }, result)
  check('40/rest/SMITH')
  assert.throws(() => check('40/rest/HEAL'), /Not recorded/)
  check('30/attack-potion/SKIP')
  assert.throws(() => check('45/attack-potion/SKIP'), /Not recorded/)
  delete h.seedline_comparison.potion_cards
  assert.throws(() => check('30/attack-potion/SKIP'), /Not recorded/)
})

test('inspection pairs expose actual sacrifices and individual shop restocks', () => {
  const audit = id => coverage(load('inspection-histories/coverage/' + id)[0])
  assert.deepEqual(audit(1797861591).sacrifices.slice(0, 2), [19, 21])
  assert.deepEqual(audit(1797861911).restocks, [5, 14, 14])
  assert.deepEqual(audit(1797862015).restocks, [14])
})

test('a reroll needs a linked replacement on the same floor and a sacrifice needs a final choice', () => {
  const [h] = load('comparison-fixtures/natural-drift/histories/1796629169')
  const offers = h.seedline_comparison.offers
  const index = offers.findIndex(o => o.state === 'rerolled')
  const replacement = offers.find(o => o.parent?.offer === index)
  const check = id => validate(h, { ...request(h), expect: ['19/alternative/' + id] }, result)
  check('REROLL')
  replacement.at[1]++
  assert.throws(() => check('REROLL'), /Not recorded/)
  replacement.at[1]--
  replacement.parent.item = 0
  assert.throws(() => check('REROLL'), /Not recorded/)
  replacement.alternatives = ['Skip', 'SACRIFICE']
  assert.throws(() => check('SACRIFICE'), /Not recorded/)
  replacement.actions = [{ alternative: 'SACRIFICE', result: 'success', items: [] }]
  check('SACRIFICE')
  replacement.actions.push({ result: 'success', items: [0] })
  assert.throws(() => check('SACRIFICE'), /Not recorded/)
})

test('Hopper escape, recovery and an unresolved return cannot stand in for an unclaimed reward', () => {
  const [taken] = load('comparison-fixtures/counter-pair/histories/1796623212')
  const [left] = load('comparison-fixtures/counter-pair/histories/1796623228')
  const check = h => validate(h, { ...request(h), expect: ['19/reward/LEAVE_HOPPER'] }, result)
  check(left)
  assert.equal(coverage(taken).hopper.outcome, 'recovered')
  assert.throws(() => check(taken), /Not recorded/)
  const offers = left.seedline_comparison.offers
  const i = offers.findIndex(o => o.source === 'POWER.SWIPE_POWER')
  offers[i].source = 'SpecialCardReward.OnSelect'
  check(left)
  offers[i].state = 'unresolved'
  assert.throws(() => check(left), /Not recorded/)
  offers.splice(i, 1)
  left.map_point_history.flat()[18].player_stats[0].stolen_loot = 1
  assert.equal(coverage(left).hopper.outcome, 'escaped')
  assert.throws(() => check(left), /Not recorded/)
})

const tool = join('tools', 'Seedline.RunGeneration', 'fixture.mjs')
const run = (repo, ...args) => spawnSync(process.execPath, [join(repo, tool), ...args], { encoding: 'utf8' })

function fixtureRepo(t) {
  const root = mkdtempSync(join(tmpdir(), 'seedline-fixture-'))
  t.after(() => rmSync(root, { recursive: true }))
  const repo = join(root, 'repo')
  mkdirSync(dirname(join(repo, tool)), { recursive: true })
  copyFileSync(new URL('./fixture.mjs', import.meta.url), join(repo, tool))
  return { root, repo }
}

function workspace(base) {
  const dir = join(base, 'a'.repeat(32))
  mkdirSync(dir, { recursive: true })
  writeFileSync(join(dir, 'request.json'), '{}')
  return dir
}

test('promotion expands only the comparison field and hashes the promoted bytes', t => {
  const { root, repo } = fixtureRepo(t)
  const dir = join(root, 'SlayTheSpire2/default/1/modded/profile1/saves/history')
  mkdirSync(dir, { recursive: true })
  const pack = h => {
    const json = Buffer.from(JSON.stringify(h.seedline_comparison))
    const packed = 'br1:' + json.length + ':' + brotliCompressSync(json).toString('base64url')
    return JSON.stringify({ ...h, seedline_comparison: packed })
  }
  const reference = join(root, '0.run')
  const hash = file => createHash('sha256').update(readFileSync(file)).digest('hex')
  writeFileSync(reference, pack(original))
  writeFileSync(join(dir, '1.run'), pack(repeat).replace('{', '{"large":9007199254740993,'))
  const plan = request(repeat, { path: reference, sha256: hash(reference) }, 'control')
  writeFileSync(join(root, 'request.json'), JSON.stringify(plan))
  writeFileSync(join(root, 'result.json'), JSON.stringify(result))
  const promoted = run(repo, 'promote', root, join(root, 'fixtures'))
  assert.equal(promoted.status, 0, promoted.stderr)
  const file = join(root, 'fixtures/1.run')
  assert.equal(readFileSync(file, 'utf8'), JSON.stringify(repeat).replace('{', '{"large":9007199254740993,'))
  const expanded = run(repo, 'expand', reference, join(root, 'fixtures'))
  assert.equal(expanded.status, 0, expanded.stderr)
  assert.equal(JSON.parse(expanded.stdout).run, original.seedline_comparison.run_id)
  const evidence = JSON.parse(readFileSync(file + '.json'))
  assert.equal(evidence.sha256, hash(file))
  assert.equal(evidence.reference.sha256, hash(join(root, 'fixtures/0.run')))
})

test('validate reports invalid recordings when invoked through a repository junction', t => {
  const { root, repo } = fixtureRepo(t)
  const alias = join(root, 'alias')
  symlinkSync(repo, alias, 'junction')
  mkdirSync(join(root, 'SlayTheSpire2/default/1/modded/profile1/saves/history'), { recursive: true })
  const result = run(alias, 'validate', root)
  assert.equal(result.status, 1)
  assert.match(result.stderr, /Expected one generated history/)
})

test('clean accepts mixed Windows drive and directory casing', { skip: process.platform !== 'win32' }, t => {
  const { repo } = fixtureRepo(t)
  const dir = workspace(join(repo, '.cache', 'run-generation'))
  const mixed = dir.replace('.cache', '.CACHE').replace(/^[a-z]:/i, drive =>
    drive === drive.toUpperCase() ? drive.toLowerCase() : drive.toUpperCase())
  const result = run(repo, 'clean', mixed)
  assert.equal(result.status, 0, result.stderr)
  assert.match(JSON.parse(result.stdout), /^Would remove /)
})

test('clean follows a redirected cache but rejects a workspace junction outside it', t => {
  const { root, repo } = fixtureRepo(t)
  const cache = join(root, 'storage')
  const base = join(cache, 'run-generation')
  const dir = workspace(base)
  symlinkSync(cache, join(repo, '.cache'), 'junction')
  const allowed = run(repo, 'clean', dir)
  assert.equal(allowed.status, 0, allowed.stderr)
  assert.match(JSON.parse(allowed.stdout), /^Would remove /)

  const escape = join(base, 'b'.repeat(32))
  symlinkSync(workspace(root), escape, 'junction')
  const rejected = run(repo, 'clean', escape)
  assert.equal(rejected.status, 1)
  assert.match(rejected.stderr, /Not a generation workspace/)
})
