#!/usr/bin/env bash
# Guards the ordering edge of the Azure environment root (ADR-0046): the API and Keycloak container
# apps must depend on the Key Vault secrets, so their first revision finds its secrets. The edge is
# carried by the container-app module's wait_for precondition; it has no effect on any attribute,
# so only the dependency graph shows if it is ever lost.
#
# `terraform graph` needs an initialised backend, and the root's HCP Terraform `cloud {}` block would
# need credentials, so the graph is built from a copy of infra/ without backend.tf (init
# -backend=false, no credentials, no provider configuration).
#
# Usage: bash .github/scripts/check-secret-ordering.sh [environment-root]   (default infra/azure/environments/prod)
#        bash .github/scripts/check-secret-ordering.sh --graph <file.dot> (check an existing DOT graph)
set -euo pipefail

secrets='module.key_vault.azurerm_key_vault_secret.app (expand)'
apps=('module.api.azurerm_container_app.this (expand)' 'module.keycloak.azurerm_container_app.this (expand)')

# Prints the nodes that <start> reaches in a DOT graph on stdin (an edge "A" -> "B" means A depends on B).
reachable() { # <start>
  awk -v start="$1" '
    match($0, /"\[root\] [^"]*" -> "\[root\] [^"]*"/) {
      line = substr($0, RSTART, RLENGTH)
      split(line, parts, "\" -> \"")
      from = parts[1]; sub(/^"\[root\] /, "", from)
      to = parts[2]; sub(/"$/, "", to); sub(/^\[root\] /, "", to)
      edges[from] = edges[from] "\n" to
    }
    END {
      queue[1] = start; head = 1; tail = 1; seen[start] = 1
      while (head <= tail) {
        node = queue[head++]
        n = split(edges[node], next_nodes, "\n")
        for (i = 1; i <= n; i++) {
          if (next_nodes[i] != "" && !(next_nodes[i] in seen)) { seen[next_nodes[i]] = 1; queue[++tail] = next_nodes[i] }
        }
      }
      for (node in seen) print node
    }'
}

check_graph() { # <dot file>
  local failures=0 app
  for app in "${apps[@]}"; do
    if reachable "$app" < "$1" | grep -Fxq "$secrets"; then
      echo "ok   - ${app%% (expand)} depends on the Key Vault secrets"
    else
      echo "FAIL - ${app%% (expand)} no longer depends on the Key Vault secrets (wait_for ordering edge lost)"
      failures=$((failures + 1))
    fi
  done
  return "$failures"
}

if [ "${1:-}" = "--graph" ]; then
  check_graph "$2"
  exit $?
fi

root="${1:-infra/azure/environments/prod}"
repo="$(git rev-parse --show-toplevel)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

mkdir -p "$work/infra"
cp -r "$repo/infra/." "$work/infra/"
find "$work/infra" -name .terraform -type d -prune -exec rm -rf {} +
rm -f "$work/$root/backend.tf"

terraform -chdir="$work/$root" init -backend=false -input=false >/dev/null
terraform -chdir="$work/$root" graph -type=plan > "$work/graph.dot"
check_graph "$work/graph.dot"
