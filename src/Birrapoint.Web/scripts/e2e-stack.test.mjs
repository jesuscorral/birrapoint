// Script tests for the one-command E2E run (FR-146 to FR-148). Pure parts only; start, reuse and
// stop behaviour is verified by running the script (specs/166-e2e-one-command-run/quickstart.md).
import assert from 'node:assert/strict';
import { existsSync, readFileSync } from 'node:fs';
import { test } from 'node:test';
import {
  appHostEnv,
  DEFAULT_LOG_PATH,
  DEFAULTS,
  newSessionContainers,
  isExternalStack,
  parseArgs,
  runnerCommand,
  stopCommand,
  summarizeReadiness,
} from './e2e-stack.mjs';

test('parseArgs passes runner arguments through unchanged', () => {
  assert.deepEqual(parseArgs(['e2e/us2-wizard.spec.ts', '--workers=2']), {
    runnerArgs: ['e2e/us2-wizard.spec.ts', '--workers=2'],
  });
});

test('parseArgs --smoke adds the smoke grep, excludes quarantined tests and keeps the rest', () => {
  assert.deepEqual(parseArgs(['--smoke', '--list']), {
    runnerArgs: ['--grep', '@smoke', '--grep-invert', '@quarantine', '--list'],
  });
});

test('stopCommand uses taskkill on the whole tree on Windows', () => {
  assert.deepEqual(stopCommand('win32', 1234), {
    command: 'taskkill',
    args: ['/PID', '1234', '/T', '/F'],
  });
});

test('stopCommand signals the process group on Linux, SIGINT then SIGKILL', () => {
  assert.deepEqual(stopCommand('linux', 1234), {
    signals: [
      { pid: -1234, signal: 'SIGINT' },
      { pid: -1234, signal: 'SIGKILL' },
    ],
  });
});

test('summarizeReadiness names every service that never answered and the log path', () => {
  const text = summarizeReadiness(
    [
      { name: 'PWA', ready: true },
      { name: 'Keycloak realm', ready: false },
      { name: 'Mailpit', ready: false },
    ],
    'e2e-logs/apphost.log',
  );
  assert.match(text, /Keycloak realm/);
  assert.match(text, /Mailpit/);
  assert.doesNotMatch(text, /PWA/);
  assert.match(text, /e2e-logs\/apphost\.log/);
});

test('DEFAULTS equal the defaults of e2e/support/env.ts', () => {
  const env = readFileSync(new URL('../e2e/support/env.ts', import.meta.url), 'utf8');
  for (const [key, value] of Object.entries(DEFAULTS)) {
    assert.ok(env.includes(`'${value}'`), `${key} default ${value} missing in env.ts`);
    assert.ok(env.includes(key), `${key} missing in env.ts`);
  }
});

test('newSessionContainers returns only containers that appeared during the run', () => {
  assert.deepEqual(newSessionContainers(['a', 'b'], ['a', 'b', 'c']), ['c']);
  assert.deepEqual(newSessionContainers([], []), []);
});

test('default AppHost log path is outside the Playwright output folder', () => {
  assert.ok(!DEFAULT_LOG_PATH.startsWith('test-results'));
});

test('runnerCommand runs the Playwright CLI with Node, so arguments with spaces stay whole', () => {
  const { command, args } = runnerCommand(['-g', 'judge routes']);
  assert.equal(command, process.execPath);
  assert.ok(existsSync(args[0]), `${args[0]} does not exist`);
  assert.deepEqual(args.slice(1), ['test', '-c', 'e2e', '-g', 'judge routes']);
});

test('isExternalStack is true when any service the AppHost starts per session answers', () => {
  const results = (up) =>
    ['PWA', 'API', 'Keycloak realm', 'Mailpit'].map((name) => ({ name, ready: up.includes(name) }));
  for (const name of ['PWA', 'API', 'Mailpit'])
    assert.equal(isExternalStack(results([name])), true);
  // Keycloak runs in a persistent container that outlives the AppHost: it says nothing.
  assert.equal(isExternalStack(results(['Keycloak realm'])), false);
  assert.equal(isExternalStack(results([])), false);
});

test('appHostEnv keeps the environment and selects the simulated payment provider', () => {
  const env = appHostEnv({ PATH: 'x', Payments__Provider: 'Stripe' });
  assert.equal(env.PATH, 'x');
  assert.equal(env.Payments__Provider, 'Simulated');
});
