#!/usr/bin/env bash
# Tests for .github/scripts/check-secret-ordering.sh (graph check only, no Terraform needed).
# Run: bash .github/scripts/check-secret-ordering.test.sh
set -uo pipefail

script="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/check-secret-ordering.sh"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
failures=0

edge() { printf '\t\t"[root] %s" -> "[root] %s"\n' "$1" "$2"; }
secret='module.key_vault.azurerm_key_vault_secret.app (expand)'
api='module.api.azurerm_container_app.this (expand)'
kc='module.keycloak.azurerm_container_app.this (expand)'

expect() { # <description> <expected exit 0|1> <graph file>
  bash "$script" --graph "$3" >/dev/null 2>&1
  local code=$?
  if { [ "$2" = 0 ] && [ "$code" -eq 0 ]; } || { [ "$2" = 1 ] && [ "$code" -ne 0 ]; }; then
    echo "ok   - $1"
  else
    echo "FAIL - $1 (exit $code)"
    failures=$((failures + 1))
  fi
}

{
  echo 'digraph {'
  edge "$api" 'module.api.var.wait_for (expand)'
  edge 'module.api.var.wait_for (expand)' 'module.key_vault.output.secret_ids (expand)'
  edge 'module.key_vault.output.secret_ids (expand)' "$secret"
  edge "$kc" 'module.keycloak.var.wait_for (expand)'
  edge 'module.keycloak.var.wait_for (expand)' 'module.key_vault.output.secret_ids (expand)'
  echo '}'
} > "$tmp/both.dot"
expect 'both apps reach the secrets through wait_for' 0 "$tmp/both.dot"

{
  echo 'digraph {'
  edge "$api" 'module.api.var.wait_for (expand)'
  edge 'module.api.var.wait_for (expand)' 'module.key_vault.output.secret_ids (expand)'
  edge 'module.key_vault.output.secret_ids (expand)' "$secret"
  edge "$kc" 'module.keycloak.var.name (expand)'
  echo '}'
} > "$tmp/lost.dot"
expect 'Keycloak without the edge is rejected' 1 "$tmp/lost.dot"

{
  echo 'digraph {'
  edge "$api" 'module.api.var.name (expand)'
  edge "$kc" 'module.keycloak.var.name (expand)'
  edge "$secret" 'module.key_vault.local.key_vault_secret_names (expand)'
  echo '}'
} > "$tmp/none.dot"
expect 'no edge at all is rejected' 1 "$tmp/none.dot"

exit "$failures"
