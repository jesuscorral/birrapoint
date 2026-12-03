#!/usr/bin/env bash
# Guards the infra layout (FR-118, FR-119): documentation lives in Docs/, never under infra/, and
# no tracked file outside specs/ and the ADRs up to ADR-0046 (both history) points at a path that no longer exists.
#   1. no Markdown file under infra/ (the .terraform/ provider caches are ignored);
#   2. none of the retired infra paths below appears in a tracked file (specs/ and ADR-0001..0046 keep
#      history: those ADRs get a note with the new path instead of a rewrite, FR-120; later ADRs and the
#      template are checked).
# Usage (repo root by default): bash .github/scripts/check-infra-layout.sh [repo-dir]
set -uo pipefail

cd "${1:-$(git rev-parse --show-toplevel)}" || exit 2

# Retired paths (extended regex), placeholder forms included (infra/<cloud>/..., infra/*/...,
# infra/{azure,aws}/...). Build any literal of these in fixtures by concatenation.
old_paths='infra/(azure|aws|<cloud>|\*|\{azure,aws\})/(terraform|tests|teardown\.ps1|Teardown\.psm1)|infra/perf|infra/ci-setup\.md|deployment-runbook|github-actions-setup|admin-runbook|tfvars\.example'

status=0

md_files="$(git ls-files --cached --others --exclude-standard -- 'infra/*.md' |
  grep -v '/\.terraform/' |
  while IFS= read -r f; do [ -e "$f" ] && echo "$f"; done)"
if [ -n "$md_files" ]; then
  echo "Markdown under infra/ (documentation belongs in Docs/deployment or Docs/design):" >&2
  echo "$md_files" >&2
  status=1
fi

hits="$(git grep --untracked -nIE "$old_paths" -- . \
  ':!specs' \
  ':!Docs/adrs/00[0-3][0-9]-*' \
  ':!Docs/adrs/004[0-6]-*' \
  ':!.github/scripts/check-infra-layout.sh' \
  ':!.github/scripts/check-infra-layout.test.sh')"
if [ -n "$hits" ]; then
  echo "Retired infra paths still referenced (see Docs/deployment/ and infra/<cloud>/{environments,scripts}):" >&2
  echo "$hits" >&2
  status=1
fi

[ "$status" -eq 0 ] && echo "ok - infra layout: no Markdown under infra/, no retired path outside specs/ and ADR-0001..0046"
exit "$status"
