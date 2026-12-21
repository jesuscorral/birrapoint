#!/usr/bin/env node
// Stop hook: quality gate. Blocks Claude from finishing while changed code doesn't build, lint or
// type-check (backend: dotnet build; frontend: ESLint on changed files + tsc; infra: terraform fmt;
// harness: guard.js and e2e-edit-guard.js tests; code: no tasks.md ids like T125 in comments or test names).
// Only checks stacks with uncommitted changes, and skips a check whose inputs already passed, so
// docs-only or repeated turns cost nothing.
const { execSync } = require('child_process');
const crypto = require('crypto');
const fs = require('fs');
const os = require('os');
const path = require('path');

const root = process.env.CLAUDE_PROJECT_DIR || path.resolve(__dirname, '..', '..');
const cacheFile = path.join(os.tmpdir(), `birrapoint-stop-check-${crypto.createHash('md5').update(root).digest('hex')}.json`);

let input = '';
process.stdin.on('data', d => (input += d));
process.stdin.on('end', () => {
  let data = {};
  try { data = JSON.parse(input); } catch {}
  if (data.stop_hook_active) process.exit(0); // prevent infinite loop

  const sh = (cmd, cwd = root, timeout = 150000) => execSync(cmd, { cwd, stdio: 'pipe', timeout }).toString();
  const run = (cmd, cwd) => { try { sh(cmd, cwd); return null; }
    catch (e) { return ((e.stdout || '') + '\n' + (e.stderr || '')).toString().slice(-2000); } };

  let changed = [];
  try {
    changed = sh('git status --porcelain --untracked-files=all', root, 15000)
      // Renames print "old -> new"; only the new path exists.
      .split('\n').filter(Boolean).map(l => l.slice(3).trim().split(' -> ').pop().replace(/^"|"$/g, ''));
  } catch { process.exit(0); }

  // Fingerprint = changed paths + their current content, per stack.
  const fingerprint = files => {
    const h = crypto.createHash('sha1');
    for (const f of files.sort()) {
      h.update(f);
      try { h.update(fs.readFileSync(path.join(root, f))); } catch {}
    }
    return h.digest('hex');
  };
  let cache = {};
  try { cache = JSON.parse(fs.readFileSync(cacheFile, 'utf8')); } catch {}

  // terraform is optional on dev machines; skip its check instead of failing when it's missing.
  const hasTerraform = () => { try { sh('terraform version', root, 15000); return true; } catch { return false; } };
  // The task-id guard is a bash script; skip it where bash isn't installed.
  const hasBash = () => { try { sh('bash --version', root, 15000); return true; } catch { return false; } };

  const frontendSources =changed.filter(f => /^src\/Birrapoint\.Web\/src\/.*\.(ts|html)$/.test(f) && fs.existsSync(path.join(root, f)));
  const checks = [
    {
      name: 'backend',
      files: changed.filter(f => /^((?!src\/Birrapoint\.Web\/)(src|tests)\/.*\.(cs|csproj|props|json)|BirraPoint\.sln|Directory\.(Build|Packages)\.props|\.editorconfig)$/.test(f)),
      cmd: 'dotnet build BirraPoint.sln -v q --nologo',
      cwd: root,
      label: 'dotnet build FAILED'
    },
    {
      name: 'frontend-lint',
      files: frontendSources,
      // Only the changed files, with a persistent cache; node + JS entry avoids the slow .cmd shim.
      // Past ~100 files (a folder move) the argument list would exceed the Windows command-line
      // limit, so lint the whole src/ instead; the cache keeps that cheap.
      cmd: `node node_modules/eslint/bin/eslint.js --cache --cache-location node_modules/.cache/eslint-hook/ ${
        frontendSources.length > 100 ? 'src' : frontendSources.map(f => `"${f.slice('src/Birrapoint.Web/'.length)}"`).join(' ')}`,
      cwd: path.join(root, 'src', 'Birrapoint.Web'),
      label: 'ESLint FAILED'
    },
    {
      name: 'frontend-tsc',
      files: frontendSources.filter(f => f.endsWith('.ts') && !f.endsWith('.spec.ts')),
      cmd: 'node node_modules/typescript/bin/tsc --noEmit -p tsconfig.app.json',
      cwd: path.join(root, 'src', 'Birrapoint.Web'),
      label: 'Frontend type-check (tsc) FAILED'
    },
    {
      name: 'terraform-fmt',
      files: (tf => (tf.length && hasTerraform() ? tf : []))(changed.filter(f => /^infra\/.*\.(tf|tftest\.hcl)$/.test(f))),
      cmd: 'terraform fmt -check -recursive infra',
      cwd: root,
      label: 'terraform fmt -check FAILED (run terraform fmt -recursive infra)'
    },
    {
      name: 'task-ids',
      files: (src => (src.length && hasBash() ? src : []))(changed.filter(f => /^(src|tests|infra|\.github)\//.test(f) && fs.existsSync(path.join(root, f)))),
      cmd: 'bash .github/scripts/check-no-task-ids.sh',
      cwd: root,
      label: 'Task ids (T###) in code - cite FR-/SC-/US/ADR or the reason instead'
    },
    {
      name: 'guard-tests',
      files: changed.filter(f => /^\.claude\/hooks\/(guard(\.test)?|shell-effects|e2e-files)\.js$/.test(f)),
      cmd: 'node .claude/hooks/guard.test.js',
      cwd: root,
      label: 'guard.js tests FAILED'
    },
    {
      name: 'e2e-edit-guard-tests',
      files: changed.filter(f => /^\.claude\/hooks\/(e2e-edit-guard(\.test)?|e2e-files)\.js$/.test(f)),
      cmd: 'node .claude/hooks/e2e-edit-guard.test.js',
      cwd: root,
      label: 'e2e-edit-guard.js tests FAILED'
    }
  ];

  const failures = [];
  for (const c of checks) {
    if (!c.files.length) continue;
    const fp = fingerprint(c.files);
    if (cache[c.name] === fp) continue; // same inputs already passed
    const out = run(c.cmd, c.cwd);
    if (out) failures.push(`${c.label}:\n${out}`);
    else cache[c.name] = fp;
  }
  try { fs.writeFileSync(cacheFile, JSON.stringify(cache)); } catch {}

  if (failures.length) {
    console.error('Quality gate failed — fix before finishing:\n\n' + failures.join('\n\n'));
    process.exit(2);
  }
  process.exit(0);
});
