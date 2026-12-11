#!/usr/bin/env node
// Audits local Markdown paths and heading anchors across the repo, and optionally external HTTP(S) links.
// Usage: node scripts/check-markdown-links.mjs [--external] [--json <output-path>] [path...]
import fs from 'node:fs';
import path from 'node:path';
import cp from 'node:child_process';

const MARKDOWN_EXT = /\.(?:md|markdown|mdown|mkd)$/i;
const root = process.cwd();

function parseArgs(argv) {
  let checkExternal = false;
  let jsonOut = null;
  const targets = [];
  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    if (arg === '--external') {
      checkExternal = true;
    } else if (arg === '--json') {
      jsonOut = argv[++i];
      if (!jsonOut) throw new Error('--json requires an output path.');
    } else if (arg === '-h' || arg === '--help') {
      console.log('Usage: node scripts/check-markdown-links.mjs [--external] [--json <path>] [path...]');
      process.exit(0);
    } else if (arg.startsWith('-')) {
      throw new Error(`Unknown option: ${arg}`);
    } else {
      targets.push(arg);
    }
  }
  return { checkExternal, jsonOut, targets };
}

function collectFiles(targets) {
  if (targets.length > 0) {
    const out = [];
    for (const target of targets) {
      const full = path.resolve(root, target);
      const stat = fs.statSync(full);
      if (stat.isFile()) {
        out.push(full);
      } else {
        const stack = [full];
        while (stack.length) {
          const cur = stack.pop();
          for (const entry of fs.readdirSync(cur, { withFileTypes: true })) {
            if (entry.name === '.git' || entry.name === 'node_modules') continue;
            const child = path.join(cur, entry.name);
            if (entry.isDirectory()) stack.push(child);
            else if (entry.isFile() && MARKDOWN_EXT.test(entry.name)) out.push(child);
          }
        }
      }
    }
    return [...new Set(out)].sort();
  }

  const raw = cp.execFileSync(
    'git',
    ['ls-files', '--cached', '--others', '--exclude-standard', '-z'],
    { cwd: root, encoding: 'utf8' },
  );
  return raw
    .split('\0')
    .filter((f) => f && MARKDOWN_EXT.test(f))
    .map((f) => path.resolve(root, f))
    .filter((f) => fs.existsSync(f))
    .sort();
}

const decodeEntities = (s) =>
  s
    .replace(/&amp;/g, '&')
    .replace(/&lt;/g, '<')
    .replace(/&gt;/g, '>')
    .replace(/&quot;/g, '"')
    .replace(/&#39;/g, "'");

function stripNonVisible(raw) {
  let fence = null;
  return raw
    .replace(/\r\n/g, '\n')
    .split('\n')
    .map((line) => {
      const m = line.match(/^\s{0,3}(`{3,}|~{3,})/);
      if (m && !fence) {
        fence = m[1];
        return '';
      }
      if (fence) {
        if (m && m[1][0] === fence[0] && m[1].length >= fence.length) fence = null;
        return '';
      }
      return line;
    })
    .join('\n')
    .replace(/<!--[\s\S]*?-->/g, (s) => s.replace(/[^\n]/g, ' '));
}

function collectAnchors(visibleText) {
  const result = new Set();
  for (const line of visibleText.split('\n')) {
    const m = line.match(/^ {0,3}#{1,6}\s+(.+?)(?:\s+#+)?\s*$/);
    if (!m) continue;
    const base = decodeEntities(m[1])
      .replace(/!?\[([^\]]*)\]\([^)]*\)/g, '$1')
      .replace(/<[^>]*>/g, '')
      .toLowerCase()
      .replace(/[^\p{L}\p{N}\p{M}\s_-]/gu, '')
      .replace(/ /g, '-');
    let slug = base;
    let n = 0;
    while (result.has(slug)) slug = `${base}-${++n}`;
    result.add(slug);
  }
  for (const m of visibleText.matchAll(/\b(?:id|name)=["']([^"']+)["']/g)) {
    result.add(m[1]);
  }
  return result;
}

function extractLinks(absolute, visibleText) {
  const file = path.relative(root, absolute).replace(/\\/g, '/');
  const refs = new Map();
  const norm = (s) => s.trim().replace(/\s+/g, ' ').toLowerCase();
  const lines = visibleText.split('\n');
  for (const line of lines) {
    const m = line.match(/^ {0,3}\[([^\]]+)\]:\s*(?:<([^>]+)>|(\S+))/);
    if (m) refs.set(norm(m[1]), m[2] || m[3]);
  }

  const links = [];
  lines.forEach((rawLine, index) => {
    const line = rawLine.replace(/(`+).*?\1/g, (s) => ' '.repeat(s.length));
    const add = (url, kind) =>
      links.push({ file, line: index + 1, url: decodeEntities(url.replace(/\\([()])/g, '$1')), kind });
    const occupied = [];

    // Balanced parentheses in destinations, and nested image links.
    for (const m of line.matchAll(/\]\(\s*/g)) {
      const start = m.index + m[0].length;
      let end = start;
      let depth = 0;
      if (line[start] === '<') {
        end = line.indexOf('>', start + 1);
        if (end >= 0) add(line.slice(start + 1, end), 'inline');
      } else {
        for (; end < line.length; end++) {
          if (line[end] === '\\') {
            end++;
            continue;
          }
          if (line[end] === '(') depth++;
          if (line[end] === ')') {
            if (depth === 0) break;
            depth--;
          }
          if (/\s/.test(line[end]) && depth === 0) break;
        }
        if (end > start) add(line.slice(start, end), 'inline');
      }
      occupied.push([start, end]);
    }

    for (const m of line.matchAll(/!?\[([^\]]+)\](?:\[([^\]]*)\])?/g)) {
      const next = line[m.index + m[0].length];
      if (next === '(' || next === ':') continue;
      const key = norm(m[2] || m[1]);
      if (refs.has(key)) add(refs.get(key), 'reference');
    }

    for (const m of line.matchAll(/\b(?:href|src)=["']([^"']+)["']/g)) {
      add(m[1], 'html');
    }

    for (const m of line.matchAll(/https?:\/\/[^\s<>"']+/g)) {
      if (occupied.some(([a, b]) => m.index >= a && m.index < b)) continue;
      add(m[0].replace(/[).,;]+$/, ''), 'autolink');
    }
  });
  return links;
}

async function checkExternalUrls(entries) {
  let cursor = 0;
  const results = [];
  const workers = Math.min(10, entries.length);
  await Promise.all(
    Array.from({ length: workers }, async () => {
      while (cursor < entries.length) {
        const entry = entries[cursor++];
        try {
          const response = await fetch(entry.url, {
            method: 'GET',
            signal: AbortSignal.timeout(25000),
          });
          let anchor = null;
          const hash = new URL(entry.url).hash;
          if (hash && (response.headers.get('content-type') || '').includes('text/html')) {
            const html = await response.text();
            const id = decodeURIComponent(hash.slice(1));
            anchor =
              html.includes(`id="${id}"`) ||
              html.includes(`id="user-content-${id}"`) ||
              html.includes(`name="${id}"`);
          } else {
            await response.body?.cancel();
          }
          results.push({ url: entry.url, status: response.status, final: response.url, anchor });
        } catch (err) {
          results.push({ url: entry.url, error: err.cause?.code || err.message });
        }
      }
    }),
  );
  return results;
}

async function main() {
  const { checkExternal, jsonOut, targets } = parseArgs(process.argv.slice(2));
  const files = collectFiles(targets);
  const docs = new Map(files.map((f) => [f, stripNonVisible(fs.readFileSync(f, 'utf8'))]));
  const anchorCache = new Map([...docs].map(([f, text]) => [f, collectAnchors(text)]));

  const getAnchors = (target) => {
    if (!anchorCache.has(target) && MARKDOWN_EXT.test(target) && fs.existsSync(target)) {
      anchorCache.set(target, collectAnchors(stripNonVisible(fs.readFileSync(target, 'utf8'))));
    }
    return anchorCache.get(target);
  };

  const failures = [];
  const external = new Map();
  const counts = { files: files.length, links: 0, local: 0, external: 0 };

  for (const [absolute, visibleText] of docs) {
    for (const link of extractLinks(absolute, visibleText)) {
      counts.links++;
      if (/^https?:\/\//i.test(link.url)) {
        counts.external++;
        if (!external.has(link.url)) external.set(link.url, []);
        external.get(link.url).push(link);
        continue;
      }
      if (/^[a-z][a-z0-9+.-]*:/i.test(link.url) && !/^[a-z]:[\\/]/i.test(link.url)) continue;

      counts.local++;
      const [rawPath, fragment] = link.url.split('#');
      const decodedPath = rawPath ? decodeURIComponent(rawPath.split('?')[0]) : '';
      const target = decodedPath ? path.resolve(path.dirname(absolute), decodedPath) : absolute;

      if (!fs.existsSync(target)) {
        failures.push({ ...link, reason: 'Missing path', target: path.relative(root, target) });
      } else if (fragment) {
        const anchors = getAnchors(target);
        if (anchors && !anchors.has(decodeURIComponent(fragment))) {
          failures.push({ ...link, reason: 'Missing anchor', target: path.relative(root, target) });
        }
      }
    }
  }

  const externalEntries = [...external].map(([url, locations]) => ({ url, locations }));
  const report = { counts, failures, external: externalEntries };

  let httpFailures = [];
  if (checkExternal) {
    report.http = await checkExternalUrls(externalEntries);
    httpFailures = report.http.filter(
      (r) => r.error || r.status >= 400 || r.anchor === false,
    );
  }

  if (jsonOut) {
    const outPath = path.resolve(root, jsonOut);
    fs.mkdirSync(path.dirname(outPath), { recursive: true });
    fs.writeFileSync(outPath, JSON.stringify(report, null, 2) + '\n');
  }

  console.log(
    `Checked ${counts.files} markdown file(s): ${counts.local} local link(s), ${counts.external} external link(s), ${failures.length} local failure(s)` +
      (checkExternal ? `, ${httpFailures.length} external failure(s)` : '') +
      '.',
  );
  for (const f of failures) {
    console.error(`  ${f.file}:${f.line} [${f.reason}] ${f.url}`);
  }
  for (const h of httpFailures) {
    console.error(`  [HTTP] ${h.url} -> ${h.error || `status=${h.status} anchor=${h.anchor}`}`);
  }

  if (failures.length > 0 || httpFailures.length > 0) {
    process.exitCode = 1;
  }
}

await main();
