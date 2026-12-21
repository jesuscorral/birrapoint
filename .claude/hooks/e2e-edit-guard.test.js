#!/usr/bin/env node
// Tests for e2e-edit-guard.js. Run: node .claude/hooks/e2e-edit-guard.test.js
// Each target is fed to the hook as the PreToolUse JSON; an "ask" decision on stdout means the
// user is prompted, no output means the normal permission flow applies.
const { spawnSync } = require('node:child_process');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');

const hook = path.join(__dirname, 'e2e-edit-guard.js');
const root = path.resolve(__dirname, '..', '..');
const e2e = path.join(root, 'src', 'Birrapoint.Web', 'e2e');
const spec = path.join(e2e, 'us1-auth.spec.ts');
let failures = 0;

function runHook(input, cwd = root) {
  const { status, stdout } = spawnSync(process.execPath, [hook], { input, cwd, encoding: 'utf8' });
  let decision = null;
  if (stdout.trim()) decision = JSON.parse(stdout).hookSpecificOutput;
  return { status, stdout, decision };
}
const payload = (file, tool = 'Edit', cwd = root) =>
  JSON.stringify({ cwd, tool_name: tool, tool_input: { file_path: file } });

function report(name, ok, detail) {
  if (ok) console.log(`ok   - ${name}`);
  else { console.log(`FAIL - ${name}: ${detail}`); failures++; }
}
function asks(name, input, mention) {
  const r = runHook(input);
  const d = r.decision;
  report(name, r.status === 0 && d?.hookEventName === 'PreToolUse' && d.permissionDecision === 'ask'
    && d.permissionDecisionReason.includes(mention) && /contract/i.test(d.permissionDecisionReason), JSON.stringify(r));
}
function silent(name, input) {
  const r = runHook(input);
  report(name, r.status === 0 && r.stdout === '', JSON.stringify(r));
}

asks('Edit of a tracked spec', payload(spec), 'src/Birrapoint.Web/e2e/us1-auth.spec.ts');
asks('Write over a tracked spec', payload(spec, 'Write'), 'us1-auth.spec.ts');
asks('support helper', payload(path.join(e2e, 'support', 'auth.ts')), 'support/auth.ts');
asks('accessibility sweep', payload(path.join(e2e, 'a11y', 'routes.a11y.spec.ts')), 'a11y/routes.a11y.spec.ts');
asks('Playwright config', payload(path.join(e2e, 'playwright.config.ts')), 'playwright.config.ts');
asks('forward slashes', payload(spec.split(path.sep).join('/')), 'us1-auth.spec.ts');
asks('relative path', payload('src/Birrapoint.Web/e2e/us1-auth.spec.ts'), 'us1-auth.spec.ts');
if (process.platform === 'win32') {
  asks('different case on Windows', payload(spec.toUpperCase()), 'us1-auth.spec.ts');
}

silent('new spec', payload(path.join(e2e, 'does-not-exist.spec.ts'), 'Write'));
silent('new spec in a new folder', payload(path.join(e2e, 'no-such-folder', 'x.spec.ts'), 'Write'));
silent('app code', payload(path.join(root, 'src', 'Birrapoint.Web', 'package.json')));
silent('file outside the repository', payload(path.join(os.tmpdir(), 'us1-auth.spec.ts')));
silent('unparsable input', 'not json');
silent('no file path', JSON.stringify({ tool_input: {} }));

const untracked = path.join(e2e, `untracked-${process.pid}.spec.ts`);
fs.writeFileSync(untracked, '');
try { silent('existing but untracked spec', payload(untracked, 'Write')); } finally { fs.unlinkSync(untracked); }

const noRepo = fs.mkdtempSync(path.join(os.tmpdir(), 'e2e-guard-'));
try {
  const file = path.join(noRepo, 'src', 'Birrapoint.Web', 'e2e', 'x.spec.ts');
  fs.mkdirSync(path.dirname(file), { recursive: true });
  fs.writeFileSync(file, '');
  silent('not in a git repository', payload(file, 'Edit', noRepo));
} finally { fs.rmSync(noRepo, { recursive: true, force: true }); }

console.log(failures === 0 ? '\nAll e2e-edit-guard tests passed.' : `\n${failures} e2e-edit-guard test(s) failed.`);
process.exit(failures === 0 ? 0 : 1);
