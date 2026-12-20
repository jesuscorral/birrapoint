#!/usr/bin/env bash
# Runs one .NET test project and prints only what matters: failed tests with their first error
# lines, build errors and the totals. The full log stays on disk for digging.
# Usage: bash .claude/scripts/test-summary.sh <test project> [filter]
#   bash .claude/scripts/test-summary.sh tests/BirraPoint.Api.IntegrationTests "FullyQualifiedName~Dispatch"
set -u
project=${1:?usage: test-summary.sh <test project> [filter]}
filter=${2:-}
log=$(mktemp "${TMPDIR:-/tmp}/test-summary.XXXXXX.log")

args=(test "$project")
[ -n "$filter" ] && args+=(--filter "$filter")
dotnet "${args[@]}" >"$log" 2>&1
code=$?

# Failed tests (MTP prints "failed <name> (<time>)" then the indented error) and build errors.
grep -E '^\s*failed ' -A4 "$log" | grep -vE 'Failed executing DbCommand|Failed to invoke hub method' | head -80
grep -E 'error (CS|MSB|NU)[0-9]+' "$log" | sort -u | head -20
grep -E '^\s*(total|failed|succeeded|skipped|duration):' "$log"
echo "exit=$code log=$log"
exit $code
