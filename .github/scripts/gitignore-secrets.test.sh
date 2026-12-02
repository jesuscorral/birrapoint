#!/usr/bin/env bash
# Guards the Terraform rules of .gitignore (Principle VII): per-environment secret files stay
# ignored while the committed <env>.tfvars (non-secret) stays trackable.
# Run: bash .github/scripts/gitignore-secrets.test.sh
set -uo pipefail

cd "$(git rev-parse --show-toplevel)"
failures=0

expect_ignored() { # <path>
  if git check-ignore -q --no-index "$1"; then echo "ok   - ignored: $1"; else echo "FAIL - should be ignored: $1"; failures=$((failures + 1)); fi
}
expect_tracked() { # <path>
  if git check-ignore -q --no-index "$1"; then echo "FAIL - should not be ignored: $1"; failures=$((failures + 1)); else echo "ok   - not ignored: $1"; fi
}

for cloud in azure aws; do
  expect_ignored "infra/$cloud/environments/prod/terraform.tfvars"
  expect_ignored "infra/$cloud/environments/prod/secrets.auto.tfvars"
  expect_tracked "infra/$cloud/environments/prod/prod.tfvars"
  expect_ignored "infra/$cloud/modules/neon/.terraform.lock.hcl"
done

exit "$failures"
