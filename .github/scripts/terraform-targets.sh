#!/usr/bin/env bash
# Prints the matrix of Terraform directories infra.yml checks (fmt, init, validate, test), as JSON:
#   {"include":[{"name":"azure/environments/prod","dir":"infra/azure/environments/prod"}, ...]}
# Discovered from the tree, so a new environment or module is picked up without editing the workflow
# (FR-119):
#   - every environment root   infra/<cloud>/environments/<env>   holding *.tf files
#   - every module with tests  infra/<cloud|shared>/modules/<m>   holding a tests/ folder with *.tftest.hcl
#   - a cloud's flat root      infra/<cloud>/terraform            while a cloud still has one (removed
#                              with the cloud's move to an environment root)
# Usage (repo root by default): bash .github/scripts/terraform-targets.sh [repo-dir]
set -euo pipefail

cd "${1:-$(git rev-parse --show-toplevel)}"

has_files() { # <dir> <glob>
  compgen -G "$1/$2" >/dev/null
}

dirs=()
for dir in infra/*/environments/*/; do
  dir="${dir%/}"
  if [ -d "$dir" ] && has_files "$dir" '*.tf'; then dirs+=("$dir"); fi
done
for dir in infra/*/terraform/; do
  dir="${dir%/}"
  if [ -d "$dir" ] && has_files "$dir" '*.tf'; then dirs+=("$dir"); fi
done
for dir in infra/*/modules/*/; do
  dir="${dir%/}"
  if [ -d "$dir" ] && has_files "$dir" '*.tf' && has_files "$dir/tests" '*.tftest.hcl'; then dirs+=("$dir"); fi
done

if [ "${#dirs[@]}" -eq 0 ]; then
  echo "::error::No Terraform environment root or module with tests found under infra/." >&2
  exit 1
fi

json=''
while IFS= read -r dir; do
  if ! [[ "$dir" =~ ^[A-Za-z0-9._/-]+$ ]]; then
    echo "::error::Unexpected characters in the Terraform directory name: $dir" >&2
    exit 1
  fi
  name="${dir#infra/}"
  json+="${json:+,}{\"name\":\"$name\",\"dir\":\"$dir\"}"
done < <(printf '%s\n' "${dirs[@]}" | LC_ALL=C sort)

printf '{"include":[%s]}\n' "$json"
