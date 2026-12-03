#!/usr/bin/env bash
# Tests for .github/scripts/check-infra-layout.sh. Run: bash .github/scripts/check-infra-layout.test.sh
set -uo pipefail

script="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/check-infra-layout.sh"
failures=0
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

git -C "$tmp" init -q
mkdir -p "$tmp/infra/azure/environments/prod/.terraform" "$tmp/Docs/deployment" "$tmp/specs/109-x" "$tmp/Docs/adrs" "$tmp/.github/workflows"

assert_passes() { # <description>
  if bash "$script" "$tmp" >/dev/null 2>&1; then echo "ok   - $1"; else echo "FAIL - $1: expected exit 0"; failures=$((failures + 1)); fi
}
assert_fails() { # <description>
  if bash "$script" "$tmp" >/dev/null 2>&1; then echo "FAIL - $1: expected a non-zero exit"; failures=$((failures + 1)); else echo "ok   - $1"; fi
}

printf 'resource "x" "y" {}\n' > "$tmp/infra/azure/environments/prod/main.tf"
printf 'see Docs/deployment/azure.md\n' > "$tmp/Docs/deployment/azure.md"
printf 'old infra/azure/terraform was moved\n' > "$tmp/specs/109-x/spec.md"
printf 'Note: was %s\n' "infra/ci-""setup.md" > "$tmp/Docs/adrs/0001-x.md"
printf '# provider cache\n' > "$tmp/infra/azure/environments/prod/.terraform/NOTICE.md"
assert_passes 'clean tree, history in specs/ and Docs/adrs/ and a .terraform cache Markdown pass'

printf '# README\n' > "$tmp/infra/azure/README.md"
assert_fails 'a Markdown file under infra/ fails'
rm "$tmp/infra/azure/README.md"

# Retired literals are built by concatenation so this file does not match its own patterns.
old_paths=(
  "infra/azure/terra""form" "infra/aws/te""sts" "infra/azure/tear""down.ps1" "infra/aws/Tear""down.psm1"
  "infra/pe""rf/api-budgets.js" "infra/ci-""setup.md" "deployment""-runbook.md" "github-actions""-setup.md"
  "admin""-runbook.md" "terraform.tfvars"".example" "infra/<cloud>/terra""form/README.md" "infra/*/te""sts"
)
for p in "${old_paths[@]}"; do
  printf 'run: see %s\n' "$p" > "$tmp/.github/workflows/x.yml"
  assert_fails "retired path '$p' outside specs/ fails"
done
rm "$tmp/.github/workflows/x.yml"

printf 'see %s
' "infra/ci-""setup.md" > "$tmp/Docs/adrs/0047-x.md"
assert_fails 'a retired path in an ADR newer than the layout change (ADR-0046) fails'
rm "$tmp/Docs/adrs/0047-x.md"

printf 'infra/azure/environments/prod and infra/azure/scripts/teardown.ps1\n' > "$tmp/Docs/deployment/aws.md"
assert_passes 'the new paths pass'

[ "$failures" -eq 0 ] || { echo "$failures failure(s)"; exit 1; }
echo "all check-infra-layout tests passed"
