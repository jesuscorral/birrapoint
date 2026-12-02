#!/usr/bin/env node
// Tests for guard.js. Run: node .claude/hooks/guard.test.js
// Each sample is fed to the hook as the PreToolUse JSON; exit code 2 means blocked, 0 allowed.
const { spawnSync } = require('node:child_process');
const path = require('node:path');

const guard = path.join(__dirname, 'guard.js');

const blocked = [
  // AWS deletions, with and without prefixes / global flags / .exe
  'aws ec2 delete-vpc --vpc-id vpc-1',
  'AWS_PROFILE=prod aws ec2 delete-vpc --vpc-id vpc-1',
  'AWS_PROFILE=prod AWS_REGION=eu-west-1 aws ec2 delete-vpc --vpc-id vpc-1',
  'env AWS_PROFILE=prod aws ec2 delete-vpc --vpc-id vpc-1',
  'aws.exe ec2 delete-vpc --vpc-id vpc-1',
  'aws --region eu-west-1 --profile prod ecs delete-service --service x',
  'aws ecr batch-delete-image --repository-name x --image-ids imageTag=1',
  'aws ec2 terminate-instances --instance-ids i-1',
  'aws iam detach-role-policy --role-name r --policy-arn arn:p',
  'aws ec2 revoke-security-group-ingress --group-id sg-1',
  'aws iam remove-role-from-instance-profile --role-name r',
  'aws servicediscovery deregister-instance --service-id s --instance-id i',
  'aws secretsmanager delete-secret --secret-id x --force-delete-without-recovery',
  'aws cloudfront delete-distribution --id E1',
  'aws s3 rm s3://bucket --recursive',
  'aws s3 rb s3://bucket --force',
  'aws s3 sync ./dist s3://bucket --delete',
  'echo ok && aws ec2 delete-vpc --vpc-id vpc-1',
  // teardown without -WhatIf, or with it switched off
  './infra/aws/scripts/teardown.ps1',
  'pwsh ./infra/azure/scripts/teardown.ps1 -Force',
  'pwsh -NoProfile -File ./infra/aws/scripts/teardown.ps1',
  'FOO=1 ./infra/aws/scripts/teardown.ps1',
  './infra/aws/scripts/teardown.ps1 -WhatIf:$false',
  './infra/aws/scripts/teardown.ps1 -WhatIf:false',
  './infra/aws/scripts/teardown.ps1 -WhatIf:$false -WhatIf',
  // existing rules still hold
  'terraform apply',
  'AWS_PROFILE=x terraform destroy',
  'terraform -chdir=infra/aws/environments/prod destroy',
  'terraform -chdir=infra/azure/environments/dev state rm module.api',
  'terraform -chdir=infra/aws/environments/staging import aws_vpc.main vpc-1',
  'terraform -chdir=infra/azure/environments/prod force-unlock 123',
  'terraform state list',
  'terraform taint module.api.azurerm_container_app.this',
  'az group delete --name rg',
  'git push --force origin feature/x',
  'git reset --hard',
  // PRs are merged and approved by a human only
  'gh pr merge 12 --squash',
  'gh pr merge',
  'gh pr review 12 --approve',
  'gh pr review 12 --request-changes -b x',
  'gh api -X PUT repos/o/r/pulls/12/merge',
  // short-flag hook bypass
  'git commit -n -m x',
  'git commit -nm x',
  // commands hidden inside a shell -c string
  'bash -c "terraform apply"',
  "sh -c 'git push --force origin x'",
  'pwsh -NoProfile -Command "terraform destroy"',
  'powershell -c "./infra/aws/scripts/teardown.ps1"',
  // secrets read through the shell (Read() deny rules don't cover Bash)
  'cat .env',
  'cat .env.local',
  'type .env',
  'Get-Content infra/azure/environments/prod/terraform.tfvars',
  'head -5 infra/aws/environments/prod/terraform.tfstate',
  'grep -i password src/BirraPoint.Host/appsettings.Production.json',
  'cat ~/.aws/credentials',
  // PR #75 review: pushes naming main, quoted/indirect secret reads, shell escapes
  'git push -u origin main',
  'git push --set-upstream origin main',
  'git push origin +HEAD:refs/heads/main',
  'git -C . push --force',
  'git -c core.hooksPath=/dev/null commit -n -m x',
  'cat ".env"',
  "cat '.env'",
  'export $(cat .env | xargs)',
  'echo `cat .env`',
  'git show HEAD:.env',
  'gh api -X PUT repos/o/r/pulls/12/merge',
  'gh api repos/o/r/pulls/12/reviews -f event=APPROVE',
  'gh api repos/o/r/pulls/12/reviews -f event=COMMENT -f body=x',
  'pwsh -Command terraform destroy',
  'pwsh -EncodedCommand ZQBjAGgAbwA=',
  'powershell -enc ZQBjAGgAbwA=',
  'cmd /c "terraform apply"',
  '& ./infra/aws/scripts/teardown.ps1',
  'sleep 1 & terraform apply',
  'bash <<EOF\nterraform apply\nEOF',
];

// Blocked only while the current branch is main.
const blockedOnMain = [
  'git push',
  'git push -u origin HEAD',
  'git commit -m x',
];

const allowed = [
  'aws ec2 describe-vpcs',
  'AWS_PROFILE=prod aws ec2 describe-vpcs',
  'aws sso login',
  'aws sts get-caller-identity',
  'aws iam list-roles',
  'aws iam get-role --role-name r',
  'aws ecs describe-services --cluster c --services s',
  'aws s3 ls',
  'aws s3 sync ./dist s3://bucket',
  'aws s3 cp a s3://bucket/a',
  'aws configure list',
  './infra/aws/scripts/teardown.ps1 -WhatIf',
  'pwsh ./infra/azure/scripts/teardown.ps1 -WhatIf',
  './infra/aws/scripts/teardown.ps1 -WhatIf:$true',
  'AWS_PROFILE=prod ./infra/aws/scripts/teardown.ps1 -WhatIf',
  'git commit -m "aws ec2 delete-vpc and teardown.ps1"',
  'echo aws ec2 delete-vpc',
  'terraform plan',
  'terraform fmt -check -recursive',
  'git push origin feature/T146',
  'Invoke-Pester infra/aws/scripts/tests',
  'gh pr view 12',
  'gh pr create --base main --title "x" --body-file b.md',
  'gh pr comment 12 --body-file f.md',
  // Line-anchored PR comments (/review-pr inline findings) are comments, not reviews.
  'gh api repos/o/r/pulls/12/comments -f commit_id=abc -f path=src/x.cs -F line=3 -f side=RIGHT -f body=fix',
  'gh pr checks 12',
  'git commit -m "never gh pr merge or cat .env"',
  'git commit --amend -m x',
  'cat .env.example',
  'cat src/Birrapoint.Web/src/environments/environment.ts',
  'cat infra/aws/environments/prod/prod.tfvars',
  'bash -c "dotnet build BirraPoint.sln"',
  'bash .github/scripts/version.test.sh',
  // on a feature branch these are fine
  'git push',
  'git push -u origin HEAD',
  'git commit -m x',
  // PR #75 review: false positives
  'cp .env.example .env',
  'cat .env.development.example',
  'cat infra/aws/terraform/terraform.tfvars.example',
  'grep -rn TODO . --exclude=.env',
  'gh api repos/o/r/pulls/12/reviews',
  'gh api repos/o/r/pulls/12/merge',
  "gh pr create --body 'Blocks commands like bash -c \"terraform apply\"'",
  'cat > body.md <<EOF\nterraform apply\nbash -c "terraform destroy"\nEOF',
  'git push origin feature/x:feature/x',
  'dotnet test 2>&1 | tail -5',
];

let failures = 0;
// GUARD_CURRENT_BRANCH overrides the git lookup so branch rules are testable.
function exitCodeFor(command, branch = 'feature/test') {
  const result = spawnSync(process.execPath, [guard], {
    input: JSON.stringify({ tool_input: { command } }),
    encoding: 'utf8',
    env: { ...process.env, GUARD_CURRENT_BRANCH: branch },
  });
  return result.status;
}
for (const command of blocked) {
  const code = exitCodeFor(command);
  if (code === 2) console.log(`ok   - blocked: ${command}`);
  else { console.log(`FAIL - should be blocked (exit ${code}): ${command}`); failures++; }
}
for (const command of blockedOnMain) {
  const code = exitCodeFor(command, 'main');
  if (code === 2) console.log(`ok   - blocked on main: ${command}`);
  else { console.log(`FAIL - should be blocked on main (exit ${code}): ${command}`); failures++; }
}
for (const command of allowed) {
  const code = exitCodeFor(command);
  if (code === 0) console.log(`ok   - allowed: ${command}`);
  else { console.log(`FAIL - should be allowed (exit ${code}): ${command}`); failures++; }
}
console.log(failures === 0 ? '\nAll guard tests passed.' : `\n${failures} guard test(s) failed.`);
process.exit(failures === 0 ? 0 : 1);
