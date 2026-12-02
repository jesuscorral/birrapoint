#!/usr/bin/env bash
# Tests for .github/scripts/terraform-targets.sh. Run: bash .github/scripts/terraform-targets.test.sh
set -uo pipefail

script="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/terraform-targets.sh"
failures=0
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

touch_file() { # <path>
  mkdir -p "$tmp/$(dirname "$1")"
  : > "$tmp/$1"
}

reset() {
  rm -rf "$tmp/infra"
  mkdir -p "$tmp/infra"
}

assert_output() { # <description> <expected>
  local actual
  actual="$(bash "$script" "$tmp" 2>/dev/null)"
  if [ "$actual" = "$2" ]; then
    echo "ok   - $1"
  else
    echo "FAIL - $1"
    echo "  expected: $2"
    echo "  actual:   $actual"
    failures=$((failures + 1))
  fi
}

assert_fails() { # <description>
  if bash "$script" "$tmp" >/dev/null 2>&1; then
    echo "FAIL - $1: expected a non-zero exit"
    failures=$((failures + 1))
  else
    echo "ok   - $1"
  fi
}

reset
touch_file infra/azure/environments/prod/main.tf
touch_file infra/azure/modules/platform/main.tf
touch_file infra/azure/modules/platform/tests/platform.tftest.hcl
touch_file infra/shared/modules/neon/main.tf
touch_file infra/shared/modules/neon/tests/neon.tftest.hcl
assert_output 'environment roots and modules with tests are listed, sorted' \
  '{"include":[{"name":"azure/environments/prod","dir":"infra/azure/environments/prod"},{"name":"azure/modules/platform","dir":"infra/azure/modules/platform"},{"name":"shared/modules/neon","dir":"infra/shared/modules/neon"}]}'

touch_file infra/azure/modules/container-app/main.tf
assert_output 'a module without tests is not listed' \
  '{"include":[{"name":"azure/environments/prod","dir":"infra/azure/environments/prod"},{"name":"azure/modules/platform","dir":"infra/azure/modules/platform"},{"name":"shared/modules/neon","dir":"infra/shared/modules/neon"}]}'

touch_file infra/azure/environments/dev/main.tf
touch_file infra/azure/modules/container-app/tests/container_app.tftest.hcl
assert_output 'a new environment and a new tested module are picked up without editing anything' \
  '{"include":[{"name":"azure/environments/dev","dir":"infra/azure/environments/dev"},{"name":"azure/environments/prod","dir":"infra/azure/environments/prod"},{"name":"azure/modules/container-app","dir":"infra/azure/modules/container-app"},{"name":"azure/modules/platform","dir":"infra/azure/modules/platform"},{"name":"shared/modules/neon","dir":"infra/shared/modules/neon"}]}'

reset
touch_file infra/aws/terraform/main.tf
touch_file infra/aws/terraform/environments/prod.tfvars
touch_file infra/azure/environments/prod/main.tf
assert_output 'a flat cloud root is listed while it exists and its tfvars folder is not' \
  '{"include":[{"name":"aws/terraform","dir":"infra/aws/terraform"},{"name":"azure/environments/prod","dir":"infra/azure/environments/prod"}]}'

reset
touch_file infra/azure/environments/prod/README.md
touch_file infra/keycloak/Dockerfile
assert_fails 'a tree without any Terraform target fails instead of an empty matrix'

reset
touch_file 'infra/azure/environments/pr od/main.tf'
assert_fails 'a directory name with unexpected characters fails'

if [ "$failures" -ne 0 ]; then
  echo "$failures failure(s)"
  exit 1
fi
echo "all passed"
