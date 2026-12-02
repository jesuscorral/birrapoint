#!/usr/bin/env bash
# Guards the ordering edges of the environment roots (ADR-0046): a service must still start after the
# resources it needs. Each edge is carried by the wait_for precondition of the generic app module
# (container-app, ecs-service); it has no effect on any attribute, so only the dependency graph shows
# if it is ever lost.
#
#   Azure: the API and Keycloak container apps depend on the Key Vault secrets, so their first
#          revision finds its secrets.
#   AWS:   the API and Keycloak ECS services depend on the secret versions and the IAM policies, so
#          their first task finds its secrets and may read them; Keycloak and the web service depend
#          on their listener rule, so the rule exists before the service attaches to its target
#          group; the web service depends on the execution role policy (Docker Hub credentials).
#
# `terraform graph` needs an initialised backend, and the root's HCP Terraform `cloud {}` block would
# need credentials, so the graph is built from a copy of infra/ without backend.tf (init
# -backend=false, no credentials, no provider configuration).
#
# Usage: bash .github/scripts/check-secret-ordering.sh [environment-root]   (default infra/azure/environments/prod;
#                                                                            infra/aws/environments/prod is checked as AWS)
#        bash .github/scripts/check-secret-ordering.sh --graph <file.dot> [azure|aws]   (check an existing DOT graph)
set -euo pipefail

# Prints "<dependent>\t<dependency>" per required edge for a cloud (graph node names).
requirements() { # <azure|aws>
  local tab=$'\t' app dep
  case "$1" in
    azure)
      for app in api keycloak; do
        printf 'module.%s.azurerm_container_app.this (expand)\tmodule.key_vault.azurerm_key_vault_secret.app (expand)\n' "$app"
      done
      ;;
    aws)
      local secrets_deps=(
        'module.secrets.aws_secretsmanager_secret_version.app (expand)'
        'module.secrets.aws_iam_role_policy.task_secrets (expand)'
        'module.secrets.aws_iam_role_policy.execution (expand)'
      )
      for app in api keycloak; do
        for dep in "${secrets_deps[@]}"; do
          printf 'module.%s.aws_ecs_service.this (expand)%s%s\n' "$app" "$tab" "$dep"
        done
      done
      printf 'module.keycloak.aws_ecs_service.this (expand)%smodule.alb.aws_lb_listener_rule.keycloak (expand)\n' "$tab"
      printf 'module.web.aws_ecs_service.this (expand)%smodule.secrets.aws_iam_role_policy.execution (expand)\n' "$tab"
      printf 'module.web.aws_ecs_service.this (expand)%smodule.alb.aws_lb_listener_rule.web (expand)\n' "$tab"
      ;;
    *)
      echo "unknown cloud: $1" >&2
      return 2
      ;;
  esac
}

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

check_graph() { # <dot file> <azure|aws>
  local failures=0 dependent dependency required
  required="$(requirements "$2")" || return 2
  while IFS=$'\t' read -r dependent dependency; do
    if reachable "$dependent" < "$1" | grep -Fxq "$dependency"; then
      echo "ok   - ${dependent% (expand)} depends on ${dependency% (expand)}"
    else
      echo "FAIL - ${dependent% (expand)} no longer depends on ${dependency% (expand)} (wait_for ordering edge lost)"
      failures=$((failures + 1))
    fi
  done <<< "$required"
  return "$failures"
}

if [ "${1:-}" = "--graph" ]; then
  check_graph "$2" "${3:-azure}"
  exit $?
fi

root="${1:-infra/azure/environments/prod}"
case "$root" in
  infra/aws/*) cloud=aws ;;
  infra/azure/*) cloud=azure ;;
  *) echo "Cannot tell the cloud of $root (expected infra/azure/... or infra/aws/...)." >&2; exit 2 ;;
esac
repo="$(git rev-parse --show-toplevel)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

mkdir -p "$work/infra"
cp -r "$repo/infra/." "$work/infra/"
find "$work/infra" -name .terraform -type d -prune -exec rm -rf {} +
rm -f "$work/$root/backend.tf"

terraform -chdir="$work/$root" init -backend=false -input=false >/dev/null
terraform -chdir="$work/$root" graph -type=plan > "$work/graph.dot"
check_graph "$work/graph.dot" "$cloud"
