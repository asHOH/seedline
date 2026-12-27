import assert from 'node:assert/strict'
import { createHash } from 'node:crypto'
import { existsSync, mkdirSync, readdirSync, readFileSync, realpathSync, rmSync, writeFileSync } from 'node:fs'
import { basename, dirname, join, resolve } from 'node:path'
import { isDeepStrictEqual } from 'node:util'
import { brotliDecompressSync } from 'node:zlib'

// Native resolution also normalizes drive and directory casing on Windows.
const canonical = realpathSync.native
// Promote plain fixtures without round-tripping native 64-bit numbers through JavaScript.
function plain(bytes) {
  return bytes.toString().replace(/("seedline_comparison"\s*:\s*)"br1:(\d+):([\w-]+)"/, (_, field, size, data) => {
    assert(+size > 0 && +size <= 8 * 1024 * 1024, 'Invalid comparison size')
    const json = brotliDecompressSync(Buffer.from(data, 'base64url'), { maxOutputLength: +size })
    assert.equal(json.length, +size)
    return field + json
  })
}
const parse = text => JSON.parse(text.replace(/^\uFEFF/, ''))
const read = file => parse(plain(readFileSync(file)))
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

// Report recorded outcomes by history floor. Owning a relic or visiting Hopper is not enough.
export function coverage(h) {
  const points = floors(h), offers = h.seedline_comparison.offers ?? []
  const at = ([act, index]) => h.map_point_history.slice(0, act).flat().length + index + 1
  const rerolls = [], sacrifices = []
  for (const [i, offer] of offers.entries()) {
    if (offer.kind !== 'reward') continue
    const floor = at(offer.at)
    const action = offer.actions.at(-1)
    if (offer.state === 'rerolled' && offers.some((child, j) => j > i && child.parent?.offer === i &&
      child.parent.item == null && child.items.some(item => item.type === 'card') && at(child.at) === floor))
      rerolls.push(floor)
    if (offer.state !== 'closed') continue
    if (action?.result === 'success' && action.alternative === 'SACRIFICE') sacrifices.push(floor)
  }
  const where = predicate => points.flatMap((p, i) => predicate(p.player_stats[0]) ? [i + 1] : [])
  const hopper = points.findIndex(p => p.rooms.some(r => r.monster_ids?.includes('MONSTER.THIEVING_HOPPER')))
  let theft
  if (hopper >= 0 && points[hopper + 1]) {
    const stats = points[hopper].player_stats[0]
    // A victory reload can lose the power source. Lantern Key is the other special reward.
    const returned = offers.find(o => at(o.at) === hopper + 1 && (o.source === 'POWER.SWIPE_POWER' ||
      o.source === 'SpecialCardReward.OnSelect' && o.items[0]?.value.id !== 'CARD.LANTERN_KEY'))
    if (!returned && stats.stolen_loot > 0 && stats.cards_removed?.length === 1) theft = 'escaped'
    if (returned?.state === 'closed' && stats.cards_removed?.some(c => c.id === returned.items[0].value.id)) {
      if (!returned.actions.length) theft = 'unclaimed'
      if (returned.actions.some(a => a.result === 'success' && a.items.includes(0))) theft = 'recovered'
    }
  }
  return {
    ending: h.win ? 'win' : h.was_abandoned ? 'abandoned' : 'defeat',
    rerolls, sacrifices, hopper: theft && { floor: hopper + 1, outcome: theft },
    restocks: offers.filter(o => o.kind === 'shop' && o.parent?.item != null).map(o => at(o.at)),
    relicLosses: where(stats => stats.relics_removed?.length),
    spoilsMap: where(stats => stats.cards_gained?.some(card => card.id === 'CARD.SPOILS_MAP'))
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
    case 'rest': return stats.rest_site_choices?.includes(id)
    case 'potion': return stats.potion_used?.includes('POTION.' + id)
    case 'attack-potion': {
      const { sequence_steps, potion_cards } = h.seedline_comparison
      return id === 'SKIP' && sequence_steps?.some(([at, address, , , action], i) =>
        at === +floor && address === '["potion effect","ATTACK_POTION"]' && action === 'use' &&
        potion_cards?.[i]?.length === 3 && !potion_cards[i].some(card => card.chosen))
    }
    case 'card': return stats.card_choices?.some(c => c.card.id === 'CARD.' + id && c.was_picked)
    case 'alternative': return id === 'REROLL' ? coverage(h).rerolls.includes(+floor)
      : id === 'SACRIFICE' && coverage(h).sacrifices.includes(+floor)
    case 'reward': {
      const { hopper } = coverage(h)
      return id === 'LEAVE_HOPPER' && hopper?.floor === +floor && hopper.outcome === 'unclaimed'
    }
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
  const selected = result.choices.map(c => c.selected)
  const pending = new Set(request.picks)
  for (const step of selected) {
    assert(pending.delete(step) || (/^[1-9]\d*\/event\//.test(step) && pending.delete(step.replace(/^\d+/, 'any'))),
      'Unmatched intervention: ' + step)
  }
  assert(!pending.size && selected.length === request.picks.length, 'Unmatched intervention: ' + [...pending].join(', '))
  const targets = [...selected, ...request.expect]
  for (const step of targets) assert(observed(h, step), 'Not recorded: ' + step)
  const { purpose, reference } = request
  let referenceText
  if (reference) {
    const bytes = readFileSync(reference.path)
    assert.equal(sha(bytes), reference.sha256.toLowerCase(), 'Reference changed')
    referenceText = plain(bytes)
  }
  const summary = { purpose, referenceSha256: referenceText && sha(referenceText) }
  if (purpose === 'target') {
    assert(targets.length, 'Specify a target')
    return summary
  }
  assert(reference && (purpose === 'partner' || purpose === 'control'), 'Missing reference or purpose')
  const original = parse(referenceText)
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
  return { ...summary, comparison }
}

function main([command, root, ...args]) {
  if (command === 'expand' && args.length === 1) {
    const text = plain(readFileSync(root))
    const run = parse(text).seedline_comparison.run_id
    writeFileSync(join(args[0], basename(root)), text, { flag: 'wx' })
    return { run }
  }
  if (command === 'compare' && args.length === 1) {
    const left = read(root), right = read(args[0])
    return { ...compare(left, right), left: coverage(left), right: coverage(right) }
  }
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
  const bytes = plain(readFileSync(source))
  const summary = validate(parse(bytes), request, result)
  if (destination) {
    const { purpose, reference, selection, expect, seedlineSha256, advisorSha256, model, modelSha256 } = request
    const evidence = {
      sha256: sha(bytes), purpose,
      reference: reference && { file: basename(reference.path), sha256: summary.referenceSha256 },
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
