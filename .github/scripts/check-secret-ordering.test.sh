#!/usr/bin/env bash
# Tests for .github/scripts/check-secret-ordering.sh (graph check only, no Terraform needed).
# Run: bash .github/scripts/check-secret-ordering.test.sh
set -uo pipefail

script="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/check-secret-ordering.sh"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
failures=0

edge() { printf '\t\t"[root] %s" -> "[root] %s"\n' "$1" "$2"; }

expect() { # <description> <expected exit 0|1> <graph file> <cloud>
  bash "$script" --graph "$3" "$4" >/dev/null 2>&1
  local code=$?
  if { [ "$2" = 0 ] && [ "$code" -eq 0 ]; } || { [ "$2" = 1 ] && [ "$code" -ne 0 ]; }; then
    echo "ok   - $1"
  else
    echo "FAIL - $1 (exit $code)"
    failures=$((failures + 1))
  fi
}

# --- Azure -----------------------------------------------------------------------------------

secret='module.key_vault.azurerm_key_vault_secret.app (expand)'
api='module.api.azurerm_container_app.this (expand)'
kc='module.keycloak.azurerm_container_app.this (expand)'

{
  echo 'digraph {'
  edge "$api" 'module.api.var.wait_for (expand)'
  edge 'module.api.var.wait_for (expand)' 'module.key_vault.output.secret_ids (expand)'
  edge 'module.key_vault.output.secret_ids (expand)' "$secret"
  edge "$kc" 'module.keycloak.var.wait_for (expand)'
  edge 'module.keycloak.var.wait_for (expand)' 'module.key_vault.output.secret_ids (expand)'
  echo '}'
} > "$tmp/both.dot"
expect 'azure: both apps reach the secrets through wait_for' 0 "$tmp/both.dot" azure
expect 'azure is the default cloud of a graph check' 0 "$tmp/both.dot" ''

{
  echo 'digraph {'
  edge "$api" 'module.api.var.wait_for (expand)'
  edge 'module.api.var.wait_for (expand)' 'module.key_vault.output.secret_ids (expand)'
  edge 'module.key_vault.output.secret_ids (expand)' "$secret"
  edge "$kc" 'module.keycloak.var.name (expand)'
  echo '}'
} > "$tmp/lost.dot"
expect 'azure: Keycloak without the edge is rejected' 1 "$tmp/lost.dot" azure

{
  echo 'digraph {'
  edge "$api" 'module.api.var.name (expand)'
  edge "$kc" 'module.keycloak.var.name (expand)'
  edge "$secret" 'module.key_vault.local.key_vault_secret_names (expand)'
  echo '}'
} > "$tmp/none.dot"
expect 'azure: no edge at all is rejected' 1 "$tmp/none.dot" azure

# --- AWS -------------------------------------------------------------------------------------

version='module.secrets.aws_secretsmanager_secret_version.app (expand)'
task_policy='module.secrets.aws_iam_role_policy.task_secrets (expand)'
exec_policy='module.secrets.aws_iam_role_policy.execution (expand)'
rule_kc='module.alb.aws_lb_listener_rule.keycloak (expand)'
rule_web='module.alb.aws_lb_listener_rule.web (expand)'
svc() { echo "module.$1.aws_ecs_service.this (expand)"; }

# Full aws graph: a service reaches each resource through its wait_for variable and the module output.
aws_graph() { # <omitted service|edge to leave out>
  local skip="$1"
  echo 'digraph {'
  for app in api keycloak web; do
    edge "$(svc "$app")" "module.$app.var.wait_for (expand)"
  done
  # api and Keycloak: secret versions, task policies, execution policy
  for app in api keycloak; do
    [ "$skip" = "$app-versions" ] || edge "module.$app.var.wait_for (expand)" 'module.secrets.output.secret_version_ids (expand)'
    [ "$skip" = "$app-task-policies" ] || edge "module.$app.var.wait_for (expand)" 'module.secrets.output.task_policy_ids (expand)'
    [ "$skip" = "$app-exec-policy" ] || edge "module.$app.var.wait_for (expand)" 'module.secrets.output.execution_policy_id (expand)'
  done
  [ "$skip" = 'web-exec-policy' ] || edge 'module.web.var.wait_for (expand)' 'module.secrets.output.execution_policy_id (expand)'
  [ "$skip" = 'keycloak-rule' ] || edge 'module.keycloak.var.wait_for (expand)' 'module.alb.output.keycloak_listener_rule_arn (expand)'
  [ "$skip" = 'web-rule' ] || edge 'module.web.var.wait_for (expand)' 'module.alb.output.web_listener_rule_arn (expand)'
  edge 'module.secrets.output.secret_version_ids (expand)' "$version"
  edge 'module.secrets.output.task_policy_ids (expand)' "$task_policy"
  edge 'module.secrets.output.execution_policy_id (expand)' "$exec_policy"
  edge 'module.alb.output.keycloak_listener_rule_arn (expand)' "$rule_kc"
  edge 'module.alb.output.web_listener_rule_arn (expand)' "$rule_web"
  echo '}'
}

aws_graph none > "$tmp/aws-full.dot"
expect 'aws: every service reaches its secrets, policies and listener rule' 0 "$tmp/aws-full.dot" aws

for lost in api-versions api-task-policies api-exec-policy keycloak-versions keycloak-task-policies keycloak-exec-policy web-exec-policy keycloak-rule web-rule; do
  aws_graph "$lost" > "$tmp/aws-$lost.dot"
  expect "aws: losing the edge '$lost' is rejected" 1 "$tmp/aws-$lost.dot" aws
done

{
  echo 'digraph {'
  for app in api keycloak web; do edge "$(svc "$app")" "module.$app.var.name (expand)"; done
  edge "$version" 'module.secrets.local.secret_names (expand)'
  echo '}'
} > "$tmp/aws-none.dot"
expect 'aws: no edge at all is rejected' 1 "$tmp/aws-none.dot" aws

bash "$script" --graph "$tmp/aws-full.dot" nowhere >/dev/null 2>&1
if [ $? -ne 0 ]; then echo 'ok   - an unknown cloud is rejected'; else echo 'FAIL - an unknown cloud was accepted'; failures=$((failures + 1)); fi

exit "$failures"
