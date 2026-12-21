#!/usr/bin/env bash
# Tests for .github/scripts/check-vulnerable-packages.sh.
# Run: bash .github/scripts/check-vulnerable-packages.test.sh
set -u
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
fail=0

# check <name> <expected exit> <must-match regex> <report>
check() {
  local out status=0
  out="$(printf '%s' "$4" | bash "$here/check-vulnerable-packages.sh" 2>&1)" || status=$?
  if [ "$status" -ne "$2" ]; then echo "FAIL $1: exit $status, expected $2: $out"; fail=1; return; fi
  if ! grep -Eq "$3" <<<"$out"; then echo "FAIL $1: output lacks /$3/: $out"; fail=1; return; fi
  echo "ok   $1"
}

# report <topLevelPackages|transitivePackages> <severity>
report() {
  printf '{"version":1,"projects":[{"path":"/w/A.csproj"},{"path":"/w/B.csproj","frameworks":[{"framework":"net10.0","%s":[{"id":"Some.Package","resolvedVersion":"1.2.3","vulnerabilities":[{"severity":"%s","advisoryurl":"https://example.test/GHSA-x"}]}]}]}]}' "$1" "$2"
}

check "no findings pass" 0 '^ok' '{"version":1,"projects":[{"path":"/w/A.csproj"}]}'
check "high transitive finding fails" 1 '::error::High.*Some.Package 1.2.3.*GHSA-x.*B.csproj' "$(report transitivePackages High)"
check "high direct finding fails" 1 '::error::High.*Some.Package' "$(report topLevelPackages High)"
check "critical finding fails" 1 '::error::Critical' "$(report transitivePackages Critical)"
check "moderate finding only warns" 0 '::warning::Moderate' "$(report transitivePackages Moderate)"
check "low finding only warns" 0 '::warning::Low' "$(report topLevelPackages Low)"
check "a reported problem fails" 1 '::error::.*No assets file' \
  '{"version":1,"problems":[{"level":"error","text":"No assets file was found"}],"projects":[{"path":"/w/A.csproj"}]}'
check "a report without projects fails" 1 '::error::' '{"version":1,"projects":[]}'
check "invalid JSON fails" 1 '::error::' 'error: could not reach the source'
check "empty input fails" 1 '::error::' ''

exit "$fail"
