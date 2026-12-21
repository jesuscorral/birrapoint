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

- **Decision**: `git ls-files -z -- <target>`, run in the directory where the command would run, filtered to `src/Birrapoint.Web/e2e/`. Non-empty means protected.
- **Why**: a git pathspec already resolves folders and globs, so `rm -rf e2e` and `rm e2e/us3*.spec.ts` need no code of their own. `ls-files` also lists a file that was deleted on disk but is still in the index; that is harmless for an ask.
- **Case**: on Windows, `:(icase)` pathspecs, because the file system ignores case.
- **Cost**: git runs only when the command text mentions a writing or deleting verb, or a redirection; a normal command pays nothing.
- **Fail-open**: git missing, a timeout or no repository means "not protected", as `guard.js` already does.

## R-5 Block or ask in the shell

- **In-place edits block** (FR-169): Edit does the same work, shows a diff and asks.
- **Delete, move and overwrite ask** (FR-175): there is no file-tool equivalent, and removing a retired story's specs is legitimate work. A block would leave the agent with no way to do it.
- **Order**: the whole command is checked for blocks first; the ask is returned only when nothing blocks.

## R-6 Working directory inside a command

Agents often run `cd src/Birrapoint.Web && sed -i ... e2e/x.spec.ts`. The guard checks each segment on its own, so the new rules carry a directory across segments: `cd`, `pushd` and `Set-Location` with a literal path update it. A path with a variable is not resolved.

## R-7 Known limits

The guard reads command text; it is not a sandbox. These are not detected: a script file or an inline `node -e` / `python -c` that writes the file, paths built from variables, `git apply`, `git checkout <other ref> -- <file>`, `find -delete` and `xargs rm`. The review inventory (FR-173) is the second line for all of them.
