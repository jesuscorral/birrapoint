# Research: Protect E2E specs from silent edits

Source for the hook behaviour: Claude Code hooks reference (https://code.claude.com/docs/en/hooks), read 2026-12-21.

## R-1 Output of an "ask" decision

- **Decision**: print `{"hookSpecificOutput":{"hookEventName":"PreToolUse","permissionDecision":"ask","permissionDecisionReason":"..."}}` on stdout and exit 0.
- **Why**: the JSON fields apply on exit 0; exit 2 blocks whatever the JSON says. For "ask", the reason can be shown in the permission prompt.
- **Several hooks**: precedence is deny > defer > ask > allow.

## R-2 Modes and subagents

- PreToolUse hooks also fire for tool calls made by subagents.
- In auto mode, an "ask" normally goes to the permission prompt and the classifier does not decide it.
- **Not documented, so checked by hand (SC-062)**: how a hook "ask" combines with an existing allow rule, and what it does in the bypass-permissions and non-interactive modes. No protection is claimed for bypass-permissions.
- **Checked 2026-12-21** with real `claude -p --permission-mode acceptEdits` sessions that also had allow rules for the tools: the hook's ask wins. Editing `support/env.ts` and `rm` of it were refused with the reason (nobody can answer a prompt in `-p`), and creating a new spec went through.

## R-3 Input

- `tool_input.file_path` is always absolute for Edit and Write, with backslashes on Windows.
- `MultiEdit` was not found in the parts of the page that were read. It stays in the matcher, like in the existing `PostToolUse` hook; it is harmless if the tool does not exist.
- Hook changes in settings files are normally picked up by the running session.

## R-4 Is the target an existing tracked E2E file?

- **Decision**: `git ls-files -z -- src/Birrapoint.Web/e2e`, once per repository, and the command's paths, folders and globs are matched against that list in the hook. The repository is the nearest folder with a `.git` entry, so a worktree uses its own.
- **Why not one git call per path**: a PreToolUse hook that runs out of time does not block. The first version started git for each redirection or delete, and 120 redirections took more than the 10 s limit, which switched off every other guard rule.
- **Limits**: everything about files runs after all the other rules, with a 3 s budget to read the command and 4 s to look files up; it caps brace expansion and skips network paths.
- **Case**: ignored on Windows, like the file system does.
- **Globs**: `*` stays inside one folder, as in a shell. Folder content counts only for recursive commands and moves.
- **Fail-open**: git missing, a timeout or no repository means "not protected", as `guard.js` already does.

## R-5 Block or ask in the shell

- **In-place edits block** (FR-169): Edit does the same work, shows a diff and asks.
- **Delete, move and overwrite ask** (FR-175): there is no file-tool equivalent, and removing a retired story's specs is legitimate work. A block would leave the agent with no way to do it.
- **Order**: the whole command is checked for blocks first; the ask is returned only when nothing blocks.

## R-6 Working directory and continued lines

- Agents often run `cd src/Birrapoint.Web && sed -i ... e2e/x.spec.ts`. The guard remembers every folder the command has been in (literal paths only) and a path counts when it matches from any of them. Subshells, `popd` and `cd -` need no bookkeeping; the price is a rare extra prompt.
- A command split over lines (`\` in Bash, a backtick in PowerShell) is checked both as written and joined. Joining alone would hide the line after a comment that ends in a backslash.

## R-7 Known limits

The guard reads command text; it is not a sandbox. These are not detected: a script file or an inline `node -e` / `python -c` that writes the file, paths built from variables, `git apply`, `git checkout <other ref> -- <file>`, `find -delete`, `xargs rm`, and a git pathspec glob that crosses folders (`git rm '*.spec.ts'`). The review inventory (FR-173) is the second line for all of them.
