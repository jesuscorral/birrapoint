// Which files does one shell command segment write in place, delete, move or overwrite? Used by
// guard.js for the E2E files (FR-169, FR-175). It reads text only: nothing here starts a process.
const fs = require('fs');
const { absolute } = require('./e2e-files');

const MAX_FOLDERS = 16;

// Words of a segment without quotes; `>`, `>>` and `<` come out as { op }.
function tokenize(text, powershell) {
  const tokens = [];
  let word = null, quote = null, quoted = false;
  const end = () => { if (word !== null) tokens.push(word); word = null; quoted = false; };
  for (let i = 0; i < text.length; i++) {
    const c = text[i], next = text[i + 1];
    // Elsewhere a backslash is kept: it may be a Windows path separator.
    const escapes = !powershell && c === '\\' && next !== undefined && (quote === '"' ? next === '"' : !quote && /["'\s<>()#]/.test(next));
    if (escapes) { word = (word ?? '') + next; i++; }
    else if (quote) { if (c === quote) quote = null; else word += c; }
    else if (c === '"' || c === "'") { quote = c; quoted = true; word ??= ''; }
    else if (/[\s()]/.test(c)) end();
    else if (c === '#' && word === null) break; // comment
    else if (c === '>' || c === '<') {
      if (!quoted && /^(\d+|\*)$/.test(word ?? '')) word = null; // file descriptor
      end();
      let op = c;
      while (text[i + 1] === c) { op += c; i++; }
      tokens.push({ op });
    } else word = (word ?? '') + c;
  }
  end();
  return tokens;
}

function isFolder(target, dir) {
  const folder = absolute(target, dir);
  try { return folder !== null && fs.statSync(folder).isDirectory(); } catch { return false; }
}
function trimSlashes(file) {
  let end = file.length;
  while (end > 0 && (file[end - 1] === '/' || file[end - 1] === '\\')) end--;
  return file.slice(0, end);
}
const baseName = file => trimSlashes(file).split(/[\\/]/).pop();

// Copying into an existing folder writes the entry of the same name there.
function written(destination, sources, dirs) {
  if (!destination) return [];
  const intoFolder = /[\\/]$/.test(destination) || dirs.some(dir => isFolder(destination, dir));
  return intoFolder ? sources.map(s => `${trimSlashes(destination)}/${baseName(s)}`) : [destination];
}

// --- PowerShell: parameters by name, or by any unambiguous prefix.
const PATHS = ['-path', '-literalpath', '-filepath', '-pspath', '-lp'];
const DESTINATIONS = ['-destination', '-newname'];
const SWITCHES = ['-force', '-recurse', '-whatif', '-confirm', '-passthru', '-nonewline', '-append', '-noclobber', '-verbose', '-debug', '-container', '-asbytestream'];
const PARAMETERS = [...PATHS, ...DESTINATIONS, ...SWITCHES];
const CMDLETS = {
  'set-content': 'edit', 'add-content': 'edit', ac: 'edit', 'out-file': 'edit', 'tee-object': 'edit',
  'remove-item': 'remove', ri: 'remove', del: 'remove', erase: 'remove', rd: 'remove',
  'move-item': 'move', mi: 'move', move: 'move', 'rename-item': 'rename', rni: 'rename', ren: 'rename',
  'copy-item': 'copy', cpi: 'copy', copy: 'copy',
};
// Aliases that are other programs in a POSIX shell.
const POWERSHELL_ALIASES = { rm: 'remove', rmdir: 'remove', mv: 'move', cp: 'copy', tee: 'edit' };

function cmdletEffects(kind, words, dirs) {
  const merged = []; // `a, b` is one list argument
  for (const word of words) {
    if (merged.length && (merged.at(-1).endsWith(',') || word.startsWith(','))) merged[merged.length - 1] += word;
    else merged.push(word);
  }
  const positional = [], paths = [], destinations = [], switches = new Set();
  for (let i = 0; i < merged.length; i++) {
    const word = merged[i];
    if (/^\/[a-z]$/i.test(word)) { if (/s/i.test(word)) switches.add('-recurse'); continue; } // cmd: del /s
    const named = word.match(/^(-[a-z]+)(?::(.*))?$/i);
    if (!named) { positional.push(word); continue; }
    const name = named[1].toLowerCase();
    const parameter = PARAMETERS.find(p => p === name) ?? PARAMETERS.find(p => p.startsWith(name));
    if (SWITCHES.includes(parameter)) { if (!/^\$?false$/i.test(named[2] ?? '')) switches.add(parameter); continue; }
    const value = named[2] || merged[++i];
    if (value === undefined) continue;
    if (PATHS.includes(parameter)) paths.push(value);
    else if (DESTINATIONS.includes(parameter)) destinations.push(value);
  }
  if (switches.has('-whatif')) return {};
  const list = values => values.flatMap(v => v.split(',')).filter(Boolean);
  const sources = list(paths.length ? paths : kind === 'remove' ? positional : positional.slice(0, 1));
  const destination = destinations[0] ?? positional[paths.length ? 0 : 1];
  const recursive = switches.has('-recurse');
  switch (kind) {
    case 'edit': return { edited: sources };
    case 'remove': return { removed: sources, recursive };
    case 'rename': return { removed: sources, recursive: true };
    case 'move': return { removed: [...sources, ...written(destination, sources, dirs)], recursive: true };
    default: return { removed: written(destination, sources, dirs), recursive };
  }
}

// --- POSIX tools and git.
const hasFlag = (words, letters, ...long) => words.some(w => new RegExp(`^-[a-zA-Z]*[${letters}]`).test(w) || long.includes(w));

function posixEffects(verb, words, dirs) {
  const stop = words.indexOf('--');
  const flags = stop < 0 ? words : words.slice(0, stop);
  const args = [...flags.filter(w => !w.startsWith('-')), ...(stop < 0 ? [] : words.slice(stop + 1))];
  switch (verb) {
    case 'sed': return flags.some(w => /^-[nErsuz]*i|^--in-place/.test(w)) ? { edited: args } : {};
    case 'perl': return flags.some(w => /^-(?![MIm])[a-df-zA-DF-Z0-9]*i/.test(w)) ? { edited: args } : {};
    case 'tee': return { edited: args };
    case 'unlink': return { removed: args };
    case 'rm': return { removed: args, recursive: hasFlag(flags, 'rR', '--recursive') };
    case 'git rm': return hasFlag(flags, 'n', '--dry-run') ? {} : { removed: args, recursive: hasFlag(flags, 'r') };
    case 'git mv':
      return hasFlag(flags, 'n', '--dry-run') ? {}
        : { removed: [...args.slice(0, -1), ...written(args.at(-1), args.slice(0, -1), dirs)], recursive: true };
    case 'cp':
    case 'mv': {
      const inline = flags.find(w => w.startsWith('--target-directory='));
      const at = flags.findIndex(w => /^-[a-zA-Z]*t$/.test(w) || w === '--target-directory');
      const folder = inline ? inline.slice(inline.indexOf('=') + 1) : at >= 0 ? flags[at + 1] : undefined;
      const sources = folder === undefined ? args.slice(0, -1) : args.filter(a => a !== folder);
      const targets = hasFlag(flags, 'n', '--no-clobber') ? []
        : written(folder === undefined ? args.at(-1) : `${folder}/`, sources, dirs);
      return verb === 'mv' ? { removed: [...sources, ...targets], recursive: true }
        : { removed: targets, recursive: hasFlag(flags, 'rRa', '--recursive', '--archive') };
    }
    default: return {};
  }
}

// `folders` holds every folder the command has been in. A path counts when it matches from any of
// them, so subshells, `popd` and `cd -` need no bookkeeping; `cd` adds to it.
function fileEffects(text, folders, powershell) {
  const tokens = tokenize(text, powershell);
  const words = [], redirected = [];
  for (let i = 0; i < tokens.length; i++) {
    if (typeof tokens[i] === 'string') { words.push(tokens[i]); continue; }
    const target = tokens[i + 1];
    if (typeof target !== 'string') continue;
    if (tokens[i].op.startsWith('>')) redirected.push(target);
    i++;
  }
  if (words[1] === '{') words.splice(0, 2); // f() { ...
  while (/^(if|while|until|do|then|else|!|\{|sudo|time|env|[A-Za-z_]\w*=.*)$/.test(words[0] ?? '')) words.shift();
  let verb = baseName(words.shift() ?? '').replace(/\.exe$/i, '').toLowerCase();
  let dirs = [...folders];

  if (/^(cd|pushd|set-location|sl)$/.test(verb)) {
    const target = words.find(w => !w.startsWith('-') && !/[$~]/.test(w));
    for (const dir of target ? dirs : []) {
      if (folders.size < MAX_FOLDERS && isFolder(target, dir)) folders.add(absolute(target, dir));
    }
  }
  if (verb === 'git') {
    while (words[0]?.startsWith('-')) {
      const flag = words.shift();
      const value = /^(-C|-c|--git-dir|--work-tree|--namespace)$/.test(flag) ? words.shift() : undefined;
      if (flag === '-C' && value) dirs = dirs.map(dir => absolute(value, dir)).filter(Boolean);
    }
    verb = `git ${words.shift()}`;
  }

  const kind = Object.hasOwn(CMDLETS, verb) ? CMDLETS[verb]
    : powershell && Object.hasOwn(POWERSHELL_ALIASES, verb) ? POWERSHELL_ALIASES[verb] : null;
  const { edited = [], removed = [], recursive = false } = kind ? cmdletEffects(kind, words, dirs) : posixEffects(verb, words, dirs);
  return {
    dirs,
    edited: [...redirected, ...edited].map(file => ({ path: file, recursive: false })),
    removed: removed.map(file => ({ path: file, recursive })),
  };
}

module.exports = { fileEffects };
