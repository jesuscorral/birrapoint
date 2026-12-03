# Quickstart: validating the infrastructure layout (#109)

No cloud credentials needed: every check uses mocked providers. Run from the repository root.

## US28 — A new environment is a new folder

```bash
for cloud in azure aws; do
  cp -r infra/$cloud/environments/prod infra/$cloud/environments/dev-check
  # change only the environment value in the copy (prod.tfvars -> environment = "DEV")
  terraform -chdir=infra/$cloud/environments/dev-check init -backend=false -input=false
  terraform -chdir=infra/$cloud/environments/dev-check validate
  terraform -chdir=infra/$cloud/environments/dev-check test
done
git status --short infra/ | grep -v dev-check   # expect: nothing (no edit under modules/ or shared/)
rm -rf infra/*/environments/dev-check
```

## US29 — Nothing deployed changes

```bash
for root in infra/azure/environments/prod infra/aws/environments/prod; do
  terraform -chdir=$root fmt -check -recursive
  terraform -chdir=$root init -backend=false -input=false && terraform -chdir=$root validate && terraform -chdir=$root test
done
for m in infra/*/modules/*/ infra/shared/modules/*/; do
  [ -d "$m/tests" ] && terraform -chdir=$m init -backend=false -input=false && terraform -chdir=$m test
done
# Plan equivalence against the baseline captured before the move (expect: "0 differences")
node specs/109-infra-layout/scripts/compare-plans.mjs azure
node specs/109-infra-layout/scripts/compare-plans.mjs aws
# Teardown tests
pwsh -c "Invoke-Pester infra/azure/scripts/tests, infra/aws/scripts/tests -CI"
```

## US30 — All documentation lives under Docs/

```bash
find infra -name '*.md' -not -path '*/.terraform/*'          # expect: nothing
git grep -nE 'infra/(azure|aws)/terraform|infra/(azure|aws)/tests|infra/perf|infra/ci-setup|deployment-runbook|github-actions-setup|admin-runbook|tfvars\.example' -- . ':!specs/' ':!Docs/adrs/'   # expect: nothing
ls Docs/deployment   # azure.md aws.md ci-setup.md keycloak-admin.md
```
