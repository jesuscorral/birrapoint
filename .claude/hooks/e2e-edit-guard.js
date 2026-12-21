#!/usr/bin/env node
// PreToolUse (Edit, Write, MultiEdit): changing an existing, git-tracked E2E file asks the user
// first, because the E2E suite is the contract (FR-168). New files pass silently, so test-first
// work is not slowed down. Shell commands are covered by guard.js.
// Tests: node .claude/hooks/e2e-edit-guard.test.js
const { trackedE2eFiles, describe, askDecision } = require('./e2e-files');

let input = '';
process.stdin.on('data', d => (input += d));
process.stdin.on('end', () => {
  let data = {};
  try { data = JSON.parse(input); } catch { return; }
  const file = (data.tool_input || {}).file_path;
  if (!file) return;
  const files = trackedE2eFiles([{ path: file, recursive: false }], [data.cwd || process.cwd()]);
  if (files.length) {
    console.log(askDecision(`${describe(files)} is an existing E2E file, and the E2E suite is the contract: `
      + '"don\'t change the test, make it pass". Confirm only if this test really has to change.'));
  }
});
