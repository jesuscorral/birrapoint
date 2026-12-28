// One-command E2E run (FR-146 to FR-148): starts the Aspire AppHost when no
// stack is running, waits for the four services the suite needs, runs Playwright and stops only what
// this run started. Node built-ins only; works on Windows and Linux.
//
//   npm run e2e:stack -- [playwright args]     full or filtered run
//   npm run e2e:smoke -- [playwright args]     only tests tagged @smoke, quarantined
//                                                (@quarantine) tests excluded (FR-165)
//
// Environment: BASE_URL, API_BASE_URL, KEYCLOAK_ORIGIN, MAILPIT_ORIGIN (same as e2e/support/env.ts),
// E2E_STACK_LOG (AppHost log, default e2e-logs/apphost.log, outside Playwright's output folder, which it empties on start), E2E_STACK_TIMEOUT_MS (default 10 min).

import { spawn, spawnSync } from 'node:child_process';
import { createWriteStream, mkdirSync, readFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

export const DEFAULT_LOG_PATH = 'e2e-logs/apphost.log';

export const DEFAULTS = {
  BASE_URL: 'http://localhost:4200',
  API_BASE_URL: 'http://localhost:5121',
  KEYCLOAK_ORIGIN: 'http://localhost:8081',
  MAILPIT_ORIGIN: 'http://localhost:8025',
};

const webDir = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const GRACE_MS = 30_000;

export function parseArgs(argv) {
  const runnerArgs = [];
  let smoke = false;
  for (const arg of argv) {
    if (arg === '--smoke') smoke = true;
    else runnerArgs.push(arg);
  }
  return {
    runnerArgs: smoke
      ? ['--grep', '@smoke', '--grep-invert', '@quarantine', ...runnerArgs]
      : runnerArgs,
  };
}

/** How to stop the AppHost process tree started by this script. */
export function stopCommand(platform, pid) {
  if (platform === 'win32') {
    return { command: 'taskkill', args: ['/PID', String(pid), '/T', '/F'] };
  }
  return {
    signals: [
      { pid: -pid, signal: 'SIGINT' },
      { pid: -pid, signal: 'SIGKILL' },
    ],
  };
}

/** The suite runs with the simulated payment provider: no keys, no network. */
export function appHostEnv(env) {
  return { ...env, ASPIRE_ALLOW_UNSECURED_TRANSPORT: 'true', Payments__Provider: 'Simulated' };
}

export function summarizeReadiness(results, logPath) {
  const missing = results.filter((r) => !r.ready).map((r) => r.name);
  return `Stack not ready, no answer from: ${missing.join(', ')}. AppHost log: ${logPath}`;
}

/** The Playwright CLI run by Node itself: no shell, so arguments reach it unchanged on Windows too. */
export function runnerCommand(runnerArgs) {
  return {
    command: process.execPath,
    args: [
      resolve(webDir, 'node_modules/@playwright/test/cli.js'),
      'test',
      '-c',
      'e2e',
      ...runnerArgs,
    ],
  };
}

/**
 * Whether somebody else's stack is running, even if it is still starting: any service the AppHost
 * starts per session answers. Keycloak does not count, its persistent container outlives the AppHost.
 */
export function isExternalStack(results) {
  return results.some((r) => r.ready && r.name !== 'Keycloak realm');
}

/** Session containers (not persistent ones) that exist in `after` but not in `before`. */
export function newSessionContainers(before, after) {
  return after.filter((id) => !before.includes(id));
}

// Aspire labels every container it creates; session ones carry persistent=false. A forced tree kill
// (Windows) stops the AppHost before it removes them, so the ones created by this run are removed here.
function listSessionContainers() {
  const result = spawnSync(
    'docker',
    [
      'ps',
      '-q',
      '--no-trunc',
      '--filter',
      'label=com.microsoft.developer.usvc-dev.persistent=false',
    ],
    { encoding: 'utf8' },
  );
  return result.status === 0 ? result.stdout.split(/\r?\n/).filter(Boolean) : [];
}

function removeContainers(ids) {
  if (ids.length > 0) spawnSync('docker', ['rm', '-f', ...ids], { stdio: 'ignore' });
}

function settings() {
  const env = (key) => process.env[key] ?? DEFAULTS[key];
  const baseUrl = env('BASE_URL');
  return {
    baseUrl,
    services: [
      { name: 'PWA', url: `${baseUrl}/` },
      { name: 'API', url: `${env('API_BASE_URL')}/health` },
      {
        name: 'Keycloak realm',
        url: `${env('KEYCLOAK_ORIGIN')}/realms/birrapoint/.well-known/openid-configuration`,
      },
      { name: 'Mailpit', url: `${env('MAILPIT_ORIGIN')}/api/v1/info` },
    ],
    logPath: resolve(webDir, process.env.E2E_STACK_LOG ?? DEFAULT_LOG_PATH),
    timeoutMs: Number(process.env.E2E_STACK_TIMEOUT_MS ?? 10 * 60 * 1000),
  };
}

async function answers(url) {
  try {
    const response = await fetch(url, { signal: AbortSignal.timeout(5_000) });
    return response.ok;
  } catch {
    return false;
  }
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

async function waitForServices(services, timeoutMs, apphost) {
  const deadline = Date.now() + timeoutMs;
  const results = services.map((s) => ({ ...s, ready: false }));
  while (Date.now() < deadline) {
    await Promise.all(
      results.filter((r) => !r.ready).map(async (r) => (r.ready = await answers(r.url))),
    );
    if (results.every((r) => r.ready)) return { ok: true, results };
    if (apphost?.exited) break;
    await sleep(1_000);
  }
  return { ok: false, results };
}

async function stopAppHost(apphost) {
  if (!apphost || apphost.exited) return;
  const plan = stopCommand(process.platform, apphost.child.pid);
  if (plan.command) {
    spawnSync(plan.command, plan.args, { stdio: 'ignore' });
    return;
  }
  const exited = new Promise((r) => apphost.child.once('exit', r));
  try {
    process.kill(plan.signals[0].pid, plan.signals[0].signal);
  } catch {
    return;
  }
  const done = await Promise.race([exited.then(() => true), sleep(GRACE_MS).then(() => false)]);
  if (!done) {
    try {
      process.kill(plan.signals[1].pid, plan.signals[1].signal);
    } catch {
      // already gone
    }
  }
}

function startAppHost(logPath) {
  mkdirSync(dirname(logPath), { recursive: true });
  const log = createWriteStream(logPath);
  const child = spawn(
    'dotnet',
    ['run', '--project', 'src/Aspire/BirraPoint.AppHost', '--launch-profile', 'http'],
    {
      cwd: resolve(webDir, '..', '..'),
      env: appHostEnv(process.env),
      detached: process.platform !== 'win32',
      stdio: ['ignore', 'pipe', 'pipe'],
    },
  );
  child.stdout.pipe(log, { end: false });
  child.stderr.pipe(log, { end: false });
  const apphost = { child, exited: false };
  child.once('exit', () => (apphost.exited = true));
  child.once('close', () => log.end());
  return apphost;
}

function lockfile() {
  try {
    return readFileSync(resolve(webDir, 'package-lock.json'), 'utf8');
  } catch {
    return null;
  }
}

async function main() {
  const { runnerArgs } = parseArgs(process.argv.slice(2));
  const { baseUrl, services, logPath, timeoutMs } = settings();
  const lockBefore = lockfile();
  let apphost = null;
  let runner = null;
  let containersBefore = [];
  let interrupted = false;

  const cleanup = async () => {
    if (runner && !runner.killed && runner.exitCode === null) {
      const plan = stopCommand(process.platform, runner.pid);
      if (plan.command) spawnSync(plan.command, plan.args, { stdio: 'ignore' });
      else runner.kill('SIGTERM');
    }
    await stopAppHost(apphost);
    if (apphost) removeContainers(newSessionContainers(containersBefore, listSessionContainers()));
  };
  for (const signal of ['SIGINT', 'SIGTERM']) {
    process.on(signal, async () => {
      if (interrupted) return;
      interrupted = true;
      console.log(`\n[e2e-stack] ${signal}, stopping what this run started`);
      await cleanup();
      process.exit(130);
    });
  }

  let exitCode = 1;
  try {
    const started = Date.now();
    const running = await Promise.all(
      services.map(async (s) => ({ name: s.name, ready: await answers(s.url) })),
    );
    if (isExternalStack(running)) {
      console.log(
        `[e2e-stack] external stack on ${baseUrl}: nothing started, nothing will be stopped`,
      );
    } else {
      console.log(`[e2e-stack] starting the AppHost (log: ${logPath})`);
      containersBefore = listSessionContainers();
      apphost = startAppHost(logPath);
    }
    const { ok, results } = await waitForServices(services, timeoutMs, apphost);
    if (!ok) {
      if (apphost?.exited) {
        console.error(`[e2e-stack] the AppHost exited early (code ${apphost.child.exitCode})`);
      }
      console.error(`[e2e-stack] ${summarizeReadiness(results, logPath)}`);
      process.exitCode = 1;
      return;
    }
    console.log(
      `[e2e-stack] stack ready in ${((Date.now() - started) / 1000).toFixed(1)} s: ${services
        .map((s) => s.name)
        .join(', ')}`,
    );

    const { command, args } = runnerCommand(runnerArgs);
    runner = spawn(command, args, { cwd: webDir, stdio: 'inherit' });
    exitCode = await new Promise((r) => {
      runner.once('exit', (code) => r(code ?? 1));
      runner.once('error', () => r(1));
    });
  } finally {
    if (!interrupted) {
      await cleanup();
      if (apphost) console.log('[e2e-stack] AppHost stopped');
    }
    if (lockfile() !== lockBefore) {
      console.warn(
        '[e2e-stack] warning: package-lock.json changed during the run (AppHost npm install)',
      );
    }
  }
  process.exitCode = exitCode;
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  await main();
}
