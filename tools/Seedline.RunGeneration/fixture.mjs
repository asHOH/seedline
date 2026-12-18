import assert from 'node:assert/strict'
import { createHash } from 'node:crypto'
import { existsSync, mkdirSync, readdirSync, readFileSync, realpathSync, rmSync, writeFileSync } from 'node:fs'
import { basename, dirname, join, resolve } from 'node:path'
import { isDeepStrictEqual } from 'node:util'

// Native resolution also normalizes drive and directory casing on Windows.
const canonical = realpathSync.native
const parse = bytes => JSON.parse(bytes.toString().replace(/^\uFEFF/, ''))
const read = file => parse(readFileSync(file))
const sha = bytes => createHash('sha256').update(bytes).digest('hex')
const floors = h => h.map_point_history.flat()
const route = h => h.seedline_comparison.map_coords.flat()
const environment = h => h.seedline_comparison.environments[0]

function checkHistory(h) {
  const c = h.seedline_comparison
  assert(h.seedline && c?.complete && c.run_id && c.environments.length, 'Incomplete Seedline recording')
  assert(h.game_mode === 'standard' && h.players.length === 1 && h.players[0].character === 'CHARACTER.IRONCLAD'
    && !h.modifiers.length && !h.is_custom_game, 'Expected standard single-player Ironclad')
  assert(floors(h).length > 0 && route(h).length === floors(h).length, 'Incomplete route')
  assert(c.environments.every(e => e.game_build === environment(h).game_build
    && e.game_build.startsWith(h.build_id + '/') && e.mods.some(m => m.id === 'SpireAdvisor')), 'Unexpected recording environment')
}

// Card occurrence addresses can change with recorder versions even for the same play.
function gameplay(value) {
  return JSON.parse(JSON.stringify(value, (key, item) => {
    if (key !== 'props' || !item?.strings) return item
    const { strings, ...rest } = item
    const keep = strings.filter(s => s.name !== 'SeedlineOccurrence')
    if (keep.length) rest.strings = keep
    return Object.keys(rest).length ? rest : undefined
  }))
}

export function compare(a, b) {
  checkHistory(a)
  checkHistory(b)
  for (const key of ['seed', 'ascension', 'acts']) assert.deepEqual(a[key], b[key], 'Different ' + key)
  assert.equal(environment(a).game_build, environment(b).game_build, 'Different game builds')
  const left = gameplay(floors(a)), right = gameplay(floors(b)), r1 = route(a), r2 = route(b)
  const shared = Math.min(left.length, right.length)
  const changes = [], branches = []
  for (let i = 0; i < shared; i++) {
    if (!isDeepStrictEqual(r1[i], r2[i])) branches.push(i + 1)
    if (!isDeepStrictEqual(left[i], right[i])) changes.push(i + 1)
  }
  const final = h => gameplay([h.win, h.was_abandoned, h.players[0].deck, h.players[0].relics, h.players[0].potions])
  return {
    identical: !changes.length && !branches.length && left.length === right.length && isDeepStrictEqual(final(a), final(b)),
    floors: [left.length, right.length], firstChangedFloor: changes[0] ?? null, firstRouteSplit: branches[0] ?? null,
    changedFloors: changes.length, differentNodes: branches.length
  }
}

function observed(h, step) {
  const [floor, kind, id] = step.split('/')
  const point = floors(h)[floor - 1]
  if (!point) return false
  const stats = point.player_stats[0]
  switch (kind) {
    case 'map': return route(h)[floor - 1].join(',') === id
    case 'room': return point.rooms.some(r => r.model_id === id)
    case 'event': return stats.event_choices?.some(c => c.title.key === id)
    case 'potion': return stats.potion_used?.includes('POTION.' + id)
  }
}

export function validate(h, request, result) {
  checkHistory(h)
  assert.equal(h.seed, request.seed)
  assert.equal(h.ascension, request.ascension)
  if (request.acts?.length) assert.deepEqual(h.acts, request.acts, 'Wrong recorded acts')
  assert(result.applied > 0 && result.failed === 0, 'Check failed Advisor actions')
  assert.equal(h.was_abandoned, request.stopFloor > 0, 'Unexpected run ending')
  if (request.stopFloor) assert.equal(floors(h).length, request.stopFloor, 'Wrong stop floor')
  assert.deepEqual(result.choices.map(c => c.selected).sort(), [...request.picks].sort(), 'Unmatched intervention')
  const targets = [...request.picks, ...request.expect]
  for (const step of targets) assert(observed(h, step), 'Not recorded: ' + step)
  const { purpose, reference } = request
  if (purpose === 'target') {
    assert(targets.length, 'Specify a target')
    return { purpose }
  }
  assert(reference && (purpose === 'partner' || purpose === 'control'), 'Missing reference or purpose')
  const bytes = readFileSync(reference.path)
  assert.equal(sha(bytes), reference.sha256.toLowerCase(), 'Reference changed')
  const original = parse(bytes)
  assert.notEqual(h.seedline_comparison.run_id, original.seedline_comparison.run_id, 'Same recording')
  const comparison = compare(original, h)
  if (purpose === 'control') assert(comparison.identical, 'Control diverged')
  else {
    // Abandoning on entry records zero HP and an unfinished room even on an identical route.
    const completed = run => floors(run).length - Number(run.was_abandoned)
    const changed = comparison.firstChangedFloor ?? Infinity
    assert(comparison.differentNodes || changed <= Math.min(completed(h), completed(original)),
      'No gameplay difference on shared completed floors or route')
  }
  return { purpose, comparison }
}

function main([command, root, ...args]) {
  if (command === 'compare' && args.length === 1) return compare(read(root), read(args[0]))
  assert(root && ['validate', 'promote', 'clean'].includes(command), 'See tests/comparison-fixtures/generation.md')
  if (command === 'clean') {
    const base = canonical(resolve(import.meta.dirname, '../../.cache/run-generation'))
    const dir = canonical(root)
    assert.equal(dirname(dir), base, 'Not a generation workspace')
    assert(/^[a-f0-9]{32}$/.test(basename(dir)) && existsSync(join(dir, 'request.json'))
      && !existsSync(join(dir, 'host')), 'Unknown or active workspace')
    if (!args.length) return 'Would remove ' + dir
    assert.deepEqual(args, ['--delete'])
    rmSync(dir, { recursive: true })
    return 'Removed ' + dir
  }
  const destination = command === 'promote' ? args.shift() : null
  assert(!args.length && (command !== 'promote' || destination), 'Unexpected arguments')
  const dir = join(root, 'SlayTheSpire2/default/1/modded/profile1/saves/history')
  const files = readdirSync(dir).filter(f => f.endsWith('.run'))
  assert.equal(files.length, 1, 'Expected one generated history')
  const source = join(dir, files[0])
  const request = read(join(root, 'request.json')), result = read(join(root, 'result.json'))
  const bytes = readFileSync(source)
  const summary = validate(parse(bytes), request, result)
  if (destination) {
    const { purpose, reference, selection, expect, seedlineSha256, advisorSha256, model, modelSha256 } = request
    const evidence = {
      sha256: sha(bytes), purpose,
      reference: reference && { file: basename(reference.path), sha256: reference.sha256 },
      seedlineSha256, advisorSha256, model, modelSha256,
      selection: selection || undefined, expect: expect.length ? expect : undefined,
      applied: result.applied, choices: result.choices
    }
    mkdirSync(destination, { recursive: true })
    const file = join(destination, files[0])
    assert(!existsSync(file) && !existsSync(file + '.json'), 'Refusing to replace a fixture')
    writeFileSync(file, bytes, { flag: 'wx' })
    writeFileSync(file + '.json', JSON.stringify(evidence, null, 2) + '\n', { flag: 'wx' })
  }
  return { ...summary, choices: result.choices }
}

const entry = process.argv[1]
if (entry && existsSync(entry) && canonical(entry) === canonical(import.meta.filename))
  console.log(JSON.stringify(main(process.argv.slice(2)), null, 2))
