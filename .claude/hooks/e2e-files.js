// Shared by e2e-edit-guard.js and guard.js: which existing, git-tracked E2E files do these paths
// touch? The E2E suite is the contract, so changing one of its files needs the user (FR-168).
const { execFileSync } = require('child_process');
const fs = require('fs');
const path = require('path');

const E2E = 'src/Birrapoint.Web/e2e/';
const windows = process.platform === 'win32';
const git = (args, cwd) => execFileSync('git', args, { cwd, stdio: ['ignore', 'pipe', 'ignore'], timeout: 3000 }).toString();

// `{a,b}` is expanded by the shell, not by git.
function expandBraces(target) {
  const m = target.match(/^(.*?)\{([^{}]*,[^{}]*)\}(.*)$/);
  return m ? m[2].split(',').flatMap(part => expandBraces(m[1] + part + m[3])) : [target];
}

function absolute(target, cwd) {
  let file = target.replace(/\\/g, '/');
  if (windows) file = file.replace(/^\/([a-z])(?=\/|$)/i, '$1:'); // Git Bash: /c/dir
  return path.resolve(cwd, file);
}

// Tracked E2E files matched by the targets (files, folders or globs), relative to the repository.
// Fails open: without git or a repository nothing is protected, so editing is never locked out.
function trackedE2eFiles(targets, cwd) {
  const byFolder = new Map();
  for (const target of targets.flatMap(expandBraces)) {
    if (!target) continue;
    const file = absolute(target, cwd);
    // The nearest existing folder decides the repository (a worktree has its own).
    let folder = path.dirname(file);
    while (!fs.existsSync(folder) && path.dirname(folder) !== folder) folder = path.dirname(folder);
    byFolder.set(folder, [...(byFolder.get(folder) ?? []), file]);
  }
  const found = new Set();
  for (const [folder, files] of byFolder) {
    try {
      // --show-prefix rather than comparing with the top level: it is immune to 8.3 names and links.
      const prefix = git(['rev-parse', '--show-prefix'], folder).trim();
      const magic = windows ? ':(top,glob,icase)' : ':(top,glob)';
      const specs = files.flatMap(file => {
        const relative = path.posix.join(prefix, path.relative(folder, file).split(path.sep).join('/'));
        // With `glob`, `*` stays inside one folder as in a shell; `/**` adds a folder's content.
        return relative === '.' ? [':(top)'] : [`${magic}${relative}`, `${magic}${relative}/**`];
      });
      for (const file of git(['ls-files', '-z', '--full-name', '--', ...specs], folder).split('\0')) {
        if (file.startsWith(E2E)) found.add(file);
      }
    } catch { /* fail open */ }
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
