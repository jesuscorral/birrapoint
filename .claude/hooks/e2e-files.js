// Shared by e2e-edit-guard.js and guard.js: which existing, git-tracked E2E files do these paths
// touch? The E2E suite is the contract, so changing one of its files needs the user (FR-168).
// A hook that runs out of time does not block, so git is asked once per repository for the list of
// E2E files, and the paths are matched here.
const { execFileSync } = require('child_process');
const fs = require('fs');
const path = require('path');

const E2E = 'src/Birrapoint.Web/e2e';
const MAX_EXPANSIONS = 64;
const TIME_BUDGET_MS = 4000;
const windows = process.platform === 'win32';
const fold = text => (windows ? text.toLowerCase() : text);

// `{a,b}` is expanded by the shell. Past the cap the whole group becomes `*`, which matches more.
function expandBraces(target) {
  let current = [target];
  for (;;) {
    const next = [];
    let changed = false;
    for (const text of current) {
      const close = text.indexOf('}');
      const open = close < 0 ? -1 : text.lastIndexOf('{', close);
      const parts = open < 0 ? [] : text.slice(open + 1, close).split(',');
      if (parts.length < 2) { next.push(text); continue; }
      changed = true;
      if (next.length + parts.length > MAX_EXPANSIONS) {
        return [`${target.slice(0, target.indexOf('{'))}*${target.slice(target.lastIndexOf('}') + 1)}`];
      }
      for (const part of parts) next.push(text.slice(0, open) + part + text.slice(close + 1));
    }
    if (!changed) return next;
    current = next;
  }
}

// Absolute path, or null for a network path: only looking at one can take many seconds.
function absolute(target, cwd) {
  let file = target.replace(/\\/g, '/');
  if (file.startsWith('//')) return null;
  if (windows) file = file.replace(/^\/([a-z])(?=\/|$)/i, '$1:'); // Git Bash: /c/dir
  return path.resolve(cwd, file);
}

// `[...]` is taken as any character: it matches a little more than the shell does.
function simplifyBrackets(glob) {
  let out = '', from = 0;
  for (;;) {
    const open = glob.indexOf('[', from);
    const posix = open >= 0 && glob.startsWith('[[:', open); // [[:digit:]]
    const close = open < 0 ? -1 : glob.indexOf(posix ? ':]]' : ']', open + 2);
    if (close < 0) return out + glob.slice(from);
    out += `${glob.slice(from, open)}?`;
    from = close + (posix ? 3 : 1);
  }
}

// `*`, `?` and `[...]` inside one path segment, without backtracking over earlier stars.
function segmentMatches(glob, text) {
  const pattern = simplifyBrackets(glob);
  let p = 0, t = 0, star = -1, mark = 0;
  while (t < text.length) {
    if (pattern[p] === '*') { star = p++; mark = t; }
    else if (p < pattern.length && (pattern[p] === '?' || pattern[p] === text[t])) { p++; t++; }
    else if (star >= 0) { p = star + 1; t = ++mark; }
    else return false;
  }
  while (pattern[p] === '*') p++;
  return p === pattern.length;
}
// As in a shell, a glob stays inside one folder; `recursive` adds the content of matched folders.
function pathMatches(pattern, file, recursive) {
  if (pattern.length > file.length || (pattern.length < file.length && !recursive)) return false;
  return pattern.every((segment, i) => segmentMatches(segment, file[i]));
}

function findRoot(folder, cache) {
  const visited = [];
  let root = null;
  for (let current = folder; ; current = path.dirname(current)) {
    if (cache.has(current)) { root = cache.get(current); break; }
    visited.push(current);
    if (fs.existsSync(path.join(current, '.git'))) { root = current; break; } // a file in a worktree
    if (path.dirname(current) === current) break;
  }
  for (const v of visited) cache.set(v, root);
  return root;
}

// Tracked E2E files, relative to the repository, matched by `targets` ({ path, recursive }; a file,
// folder or glob) seen from any of the folders in `dirs`. Fails open: without git, a repository or
// time nothing is protected, so editing is never locked out.
function trackedE2eFiles(targets, dirs) {
  const deadline = Date.now() + TIME_BUDGET_MS;
  const found = new Set(), seen = new Set(), roots = new Map(), listings = new Map();
  const list = root => {
    if (!listings.has(root)) {
      let files = [];
      try {
        // git comes from the PATH of the developer who runs Claude Code, like in the other hooks.
        files = execFileSync('git', ['ls-files', '-z', '--', E2E], { // NOSONAR
          cwd: root, stdio: ['ignore', 'pipe', 'ignore'], timeout: Math.max(1, deadline - Date.now()),
        }).toString().split('\0').filter(Boolean);
      } catch { /* fail open */ }
      listings.set(root, files.map(file => ({ file, segments: fold(file).split('/') })));
    }
    return listings.get(root);
  };
  for (const { path: target, recursive } of targets) {
    for (const expanded of target ? expandBraces(target) : []) {
      for (const dir of dirs) {
        if (Date.now() > deadline) return [...found];
        const file = absolute(expanded, dir);
        const key = `${recursive}|${file}`;
        if (!file || seen.has(key)) continue;
        seen.add(key);
        const root = findRoot(path.dirname(file), roots) ?? findRoot(file, roots);
        if (!root) continue;
        const relative = fold(path.relative(root, file)).split(path.sep).filter(Boolean);
        if (relative[0] === '..') continue;
        for (const tracked of list(root)) {
          if (pathMatches(relative, tracked.segments, recursive)) found.add(tracked.file);
        }
      }
    }
  }
  return [...found];
}

function describe(files) {
  return files.length > 3 ? `${files.slice(0, 3).join(', ')} and ${files.length - 3} more` : files.join(', ');
}

function askDecision(reason) {
  return JSON.stringify({
    hookSpecificOutput: { hookEventName: 'PreToolUse', permissionDecision: 'ask', permissionDecisionReason: reason },
  });
}

module.exports = { absolute, trackedE2eFiles, describe, askDecision };
