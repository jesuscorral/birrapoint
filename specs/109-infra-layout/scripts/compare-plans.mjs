#!/usr/bin/env node
// Plan-equivalence helper for the infrastructure layout change (R-109-01, SC-035, SC-036).
// No packages. Terraform 1.14.3 with mocked providers only; never touches a cloud account.
//
//   node compare-plans.mjs capture <cloud> <dir>        write specs/109-infra-layout/baseline/<cloud>-plan.txt
//   node compare-plans.mjs compare <cloud> <dir>        diff the normalized plan of <dir> with the baseline
//   node compare-plans.mjs count   <cloud> <dir...>     count `run` and `assert` blocks (equivalence fixture excluded)
//   node compare-plans.mjs runs    <dir...>             list `run` names as <file>::<name>
//   node compare-plans.mjs map-check <cloud> <mapfile> <dir...>
//                                                       every baseline run maps to exactly one existing new run
//
// Normalization: `module.<name>[key].` prefixes are removed, a resource named `this` takes the name
// of the module that declares it (one generic module used several times), blocks are sorted by
// address, scalar attributes inside a block are sorted, nested blocks and list elements keep their order.

import { spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, readdirSync, readFileSync, statSync, writeFileSync } from 'node:fs';
import { dirname, join, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const specDir = resolve(here, '..');
const baselineDir = join(specDir, 'baseline');
const repoRoot = resolve(specDir, '..', '..');
const fixture = 'equivalence.tftest.hcl';

function fail(message) {
  console.error(message);
  process.exit(2);
}

function terraform(args, cwd) {
  const result = spawnSync('terraform', args, { cwd, encoding: 'utf8', maxBuffer: 256 * 1024 * 1024 });
  if (result.error) fail(`terraform not runnable: ${result.error.message}`);
  return result;
}

function rawPlan(dir) {
  const abs = resolve(repoRoot, dir);
  if (!existsSync(join(abs, 'tests', fixture))) fail(`${dir}/tests/${fixture} does not exist`);
  if (!existsSync(join(abs, '.terraform'))) {
    const init = terraform(['init', '-backend=false', '-input=false', '-no-color'], abs);
    if (init.status !== 0) fail(`terraform init failed in ${dir}\n${init.stdout}${init.stderr}`);
  }
  // The filter takes the path as the platform writes it.
  const filter = join('tests', fixture);
  const run = terraform(['test', '-verbose', '-no-color', `-filter=${filter}`], abs);
  const out = run.stdout + run.stderr;
  if (run.status !== 0 || !/Success! 1 passed, 0 failed/.test(out)) fail(`equivalence run failed in ${dir}\n${out}`);
  return out;
}

function normalizeAddress(address) {
  let module = null;
  let rest = address;
  for (;;) {
    const match = /^module\.([A-Za-z0-9_-]+)(?:\[(?:"[^"]*"|\d+)\])?\./.exec(rest);
    if (!match) break;
    module = match[1];
    rest = rest.slice(match[0].length);
  }
  if (module) {
    // type.this or type.this["key"] -> type.<module>
    rest = rest.replace(/^([a-z0-9_]+)\.this(?=$|\[)/, `$1.${module}`);
  }
  return rest;
}

function parseBlock(lines, start) {
  // lines[start] opens a node; returns [node, nextIndex]
  const header = lines[start].trim();
  const node = { header, children: [], ordered: header.endsWith('[') };
  let i = start + 1;
  while (i < lines.length) {
    const text = lines[i].trim();
    if (text === '}' || text === ']' || text === '},' || text === '],' || text === '}' ) {
      node.close = text;
      return [node, i + 1];
    }
    if (/[{[]$/.test(text) && !/^[+~-] *"[^"]*" *= *\{\}$/.test(text)) {
      const [child, next] = parseBlock(lines, i);
      node.children.push(child);
      i = next;
    } else {
      node.children.push({ leaf: text });
      i += 1;
    }
  }
  return [node, i];
}

function render(node, indent = '') {
  if (node.leaf !== undefined) return [indent + node.leaf];
  const leaves = node.children.filter((c) => c.leaf !== undefined);
  const nested = node.children.filter((c) => c.leaf === undefined);
  const ordered = node.ordered ? node.children : [...[...leaves].sort((a, b) => (a.leaf < b.leaf ? -1 : a.leaf > b.leaf ? 1 : 0)), ...nested];
  const lines = [indent + node.header];
  for (const child of ordered) lines.push(...render(child, indent + '  '));
  lines.push(indent + (node.close ?? '}'));
  return lines;
}

function normalize(text) {
  const lines = text.replace(/\r/g, '').split('\n');
  const blocks = [];
  let outputs = [];
  let plan = '';
  for (let i = 0; i < lines.length; i += 1) {
    const heading = /^ {2}# (.+) (will be created|will be updated in-place|will be destroyed|must be replaced)$/.exec(lines[i]);
    if (heading) {
      const address = normalizeAddress(heading[1]);
      // the next non-empty line is the resource header
      let j = i + 1;
      while (j < lines.length && lines[j].trim() === '') j += 1;
      const resourceHeader = lines[j].trim();
      const [node, next] = parseBlock(lines, j);
      // keep the resource header consistent with the renamed address (type.this -> type.<module>)
      const localName = /^[a-z0-9_]+\.([A-Za-z0-9_-]+)/.exec(address);
      if (localName) node.header = node.header.replace(/^(.* ")this(" \{)$/, `$1${localName[1]}$2`);
      blocks.push({ address, text: [`# ${address} ${heading[2]}`, ...render(node)].join('\n') });
      i = next - 1;
      continue;
    }
    if (/^Plan: /.test(lines[i])) plan = lines[i].trim();
    if (/^Changes to Outputs:/.test(lines[i])) {
      for (let j = i + 1; j < lines.length && lines[j].trim() !== ''; j += 1) outputs.push(lines[j].trim());
      i += outputs.length;
    }
  }
  blocks.sort((a, b) => (a.address < b.address ? -1 : a.address > b.address ? 1 : 0));
  const duplicates = blocks.map((b) => b.address).filter((a, idx, all) => all.indexOf(a) !== idx);
  if (duplicates.length) fail(`normalized addresses collide: ${[...new Set(duplicates)].join(', ')}`);
  outputs = outputs.sort();
  return [`${blocks.length} resources`, plan, ...blocks.map((b) => b.text), 'Outputs:', ...outputs, ''].join('\n');
}

function baselinePath(cloud) {
  return join(baselineDir, `${cloud}-plan.txt`);
}

function capture(cloud, dir) {
  mkdirSync(baselineDir, { recursive: true });
  const normalized = normalize(rawPlan(dir));
  writeFileSync(baselinePath(cloud), normalized);
  console.log(`${baselinePath(cloud)}: ${normalized.split('\n')[0]}`);
}

function compare(cloud, dir) {
  if (!existsSync(baselinePath(cloud))) fail(`no baseline for ${cloud}: run capture on the old root first`);
  const normalized = normalize(rawPlan(dir));
  const scratch = join(process.env.TMPDIR || process.env.TEMP || process.env.TMP || '.', `compare-${cloud}-${process.pid}.txt`);
  writeFileSync(scratch, normalized);
  const diff = spawnSync('git', ['diff', '--no-index', '--no-color', '--unified=3', baselinePath(cloud), scratch], { encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 });
  const changed = diff.stdout.split('\n').filter((l) => /^[+-]/.test(l) && !/^(\+\+\+|---)/.test(l)).length;
  if (changed > 0) console.log(diff.stdout);
  console.log(`${normalized.split('\n')[0]}; ${changed} differences`);
  process.exit(changed === 0 ? 0 : 1);
}

function tftestFiles(dir) {
  const abs = resolve(repoRoot, dir);
  const found = [];
  const walk = (current) => {
    for (const entry of readdirSync(current)) {
      if (entry === '.terraform') continue;
      const full = join(current, entry);
      if (statSync(full).isDirectory()) walk(full);
      else if (entry.endsWith('.tftest.hcl') && entry !== fixture) found.push(full);
    }
  };
  if (existsSync(abs)) walk(abs);
  return found.sort();
}

function runsIn(file) {
  const names = [];
  for (const line of readFileSync(file, 'utf8').split('\n')) {
    const match = /^\s*run\s+"([^"]+)"/.exec(line);
    if (match) names.push(match[1]);
  }
  return names;
}

function asserts(file) {
  return readFileSync(file, 'utf8').split('\n').filter((l) => /^\s*assert\s*\{/.test(l)).length;
}

function count(cloud, dirs) {
  let runs = 0;
  let asserted = 0;
  let expectFailures = 0;
  for (const dir of dirs) {
    for (const file of tftestFiles(dir)) {
      const names = runsIn(file);
      const a = asserts(file);
      const f = readFileSync(file, 'utf8').split('\n').filter((l) => /^\s*expect_failures\s*=/.test(l)).length;
      runs += names.length;
      asserted += a;
      expectFailures += f;
      console.log(`${cloud} ${relative(repoRoot, file).replace(/\\/g, '/')}: ${names.length} runs, ${a} asserts, ${f} expect_failures`);
    }
  }
  console.log(`${cloud} total: ${runs} runs, ${asserted} asserts, ${expectFailures} expect_failures`);
}

function listRuns(dirs) {
  for (const dir of dirs) {
    for (const file of tftestFiles(dir)) {
      for (const name of runsIn(file)) console.log(`${relative(repoRoot, file).replace(/\\/g, '/')}::${name}`);
    }
  }
}

function mapCheck(cloud, mapFile, dirs) {
  const baselineRunsFile = join(baselineDir, `${cloud}-runs.txt`);
  if (!existsSync(baselineRunsFile)) fail(`missing ${baselineRunsFile}`);
  const oldRuns = readFileSync(baselineRunsFile, 'utf8').split('\n').map((l) => l.trim().replace(/^.*::/, '')).filter(Boolean);
  const newRuns = new Set();
  for (const dir of dirs) {
    for (const file of tftestFiles(dir)) for (const name of runsIn(file)) newRuns.add(`${relative(repoRoot, file).replace(/\\/g, '/')}::${name}`);
  }
  const mapped = new Map();
  for (const line of readFileSync(mapFile, 'utf8').split('\n')) {
    const text = line.trim();
    if (!text || text.startsWith('#')) continue;
    const match = /^(\S+)\s+->\s+(\S+)$/.exec(text);
    if (!match) fail(`bad mapping line: ${line}`);
    if (mapped.has(match[1])) fail(`old run mapped twice: ${match[1]}`);
    mapped.set(match[1], match[2]);
  }
  const problems = [];
  for (const old of oldRuns) {
    if (!mapped.has(old)) problems.push(`not mapped: ${old}`);
    else if (!newRuns.has(mapped.get(old))) problems.push(`target missing for ${old}: ${mapped.get(old)}`);
  }
  for (const old of mapped.keys()) if (!oldRuns.includes(old)) problems.push(`unknown baseline run: ${old}`);
  const targets = [...mapped.values()];
  const reused = targets.filter((t, i) => targets.indexOf(t) !== i);
  if (reused.length) problems.push(`new run used twice: ${[...new Set(reused)].join(', ')}`);
  if (problems.length) {
    console.log(problems.join('\n'));
    process.exit(1);
  }
  console.log(`${cloud}: ${oldRuns.length} baseline runs, each mapped to exactly one new run`);
}

const [command, ...args] = process.argv.slice(2);
switch (command) {
  case 'capture': capture(args[0], args[1]); break;
  case 'compare': compare(args[0], args[1]); break;
  case 'count': count(args[0], args.slice(1)); break;
  case 'runs': listRuns(args); break;
  case 'map-check': mapCheck(args[0], args[1], args.slice(2)); break;
  default:
    fail('usage: compare-plans.mjs capture|compare <cloud> <dir> | count <cloud> <dir...> | runs <dir...> | map-check <cloud> <mapfile> <dir...>');
}
