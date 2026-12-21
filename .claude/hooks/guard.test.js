#!/usr/bin/env node
// Tests for guard.js. Run: node .claude/hooks/guard.test.js
// Each sample is fed to the hook as the PreToolUse JSON; exit code 2 means blocked, 0 allowed.
const { spawnSync } = require('node:child_process');
const path = require('node:path');

const guard = path.join(__dirname, 'guard.js');

const blocked = [
  // continued lines
  'git push \\\n  origin main',
  '# a comment \\\ngit push origin main',
  'bash <<EOF\ngit push \\\n  --force origin x\nEOF',
  // an escaped `>` before a pipe is text, so the next command runs
  'echo a \\>| git reset --hard',
  'aws --region=eu-west-1 ec2 delete-vpc --vpc-id vpc-1',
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
  'cat infra/azure/environments/prod/prod.tfvars',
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
// Existing E2E files are the contract: in-place shell edits are blocked, so the change goes through
// Edit and the user is asked (FR-169).
const e2e = 'src/Birrapoint.Web/e2e';
const blockedE2eEdits = [
  `sed -i 's/toBe(1)/toBe(2)/' ${e2e}/us1-auth.spec.ts`,
  `sed -i.bak -e 's/a/b/' ${e2e}/us1-auth.spec.ts`,
  `sed -Ei 's/a/b/' "${e2e}/us1-auth.spec.ts"`,
  `sed --in-place 's/a/b/' ${e2e}/support/*.ts`,
  `perl -pi -e 's/a/b/' ${e2e}/us1-auth.spec.ts`,
  `perl -i -pe 's/a/b/' ${e2e}/us1-auth.spec.ts`,
  `echo x > ${e2e}/us1-auth.spec.ts`,
  `echo x >>${e2e}/us1-auth.spec.ts`,
  `cat <<'EOF' > ${e2e}/us1-auth.spec.ts\ntest.skip();\nEOF`,
  `echo x | tee ${e2e}/us1-auth.spec.ts`,
  `echo x | tee -a ${e2e}/us1-auth.spec.ts`,
  `cd src/Birrapoint.Web && sed -i 's/a/b/' e2e/us1-auth.spec.ts`,
  `cd src/Birrapoint.Web/e2e; echo x > us1-auth.spec.ts`,
  `(cd src/Birrapoint.Web && sed -i 's/a/b/' e2e/us1-auth.spec.ts)`,
  `bash -c "sed -i 's/a/b/' ${e2e}/us1-auth.spec.ts"`,
  `Set-Content -Path ${e2e}/us1-auth.spec.ts -Value x`,
  `'x' | Set-Content ${e2e.replaceAll('/', '\\')}\\us1-auth.spec.ts`,
  `Add-Content ${e2e}/us1-auth.spec.ts x`,
  `'x' | Out-File -FilePath ${e2e}/us1-auth.spec.ts`,
  // continued lines
  `sed -i \\\n  's/a/b/' \\\n  ${e2e}/us1-auth.spec.ts`,
  `echo x | tee \\\n  ${e2e}/us1-auth.spec.ts`,
  { tool: 'PowerShell', command: `Set-Content \`\n  -Path ${e2e}/us1-auth.spec.ts \`\n  -Value x` },
  `sed -i 's/a/b/' ${e2e}/us[1-3]-*.spec.ts`,
  { tool: 'PowerShell', command: `if ($x) { Set-Content ${e2e}/us1-auth.spec.ts hi }` },
  // leaving a folder again
  `(cd src/Birrapoint.Web && ls); sed -i 's/a/b/' ${e2e}/us1-auth.spec.ts`,
  `pushd src/Birrapoint.Web; popd; sed -i 's/a/b/' ${e2e}/us1-auth.spec.ts`,
  `cd src/Birrapoint.Web && cd - && sed -i 's/a/b/' ${e2e}/us1-auth.spec.ts`,
  `echo x >| ${e2e}/us1-auth.spec.ts`,
  { tool: 'PowerShell', command: `'x' | tee ${e2e}/us1-auth.spec.ts` },
  // a block wins over an ask
  `rm ${e2e}/us1-auth.spec.ts && git reset --hard`,
  `git reset --hard; rm ${e2e}/us1-auth.spec.ts`,
];
// Deleting, moving or overwriting them asks: retiring a story removes its specs (FR-175).
const asked = [
  `rm ${e2e}/us1-auth.spec.ts`,
  `rm -rf ${e2e}`,
  `rm -rf src/Birrapoint.Web/*`,
  `rm ${e2e}/us3*.spec.ts`,
  `rm ${e2e}/{us1-auth,us2-wizard}.spec.ts`,
  `git rm ${e2e}/us1-auth.spec.ts`,
  `git -C src/Birrapoint.Web rm e2e/us1-auth.spec.ts`,
  `git mv ${e2e}/us1-auth.spec.ts ${e2e}/renamed.spec.ts`,
  `mv ${e2e}/us1-auth.spec.ts /tmp/`,
  `mv /tmp/x.ts ${e2e}/us1-auth.spec.ts`,
  `cp /tmp/x.ts ${e2e}/us1-auth.spec.ts`,
  `cp /tmp/us1-auth.spec.ts ${e2e}/`,
  `cd src/Birrapoint.Web && rm e2e/us1-auth.spec.ts`,
  `bash -c "rm ${e2e}/us1-auth.spec.ts"`,
  `Remove-Item ${e2e}/us1-auth.spec.ts -Force`,
  `Remove-Item ${e2e}/new.spec.ts,${e2e}/us1-auth.spec.ts`,
  `Move-Item -Path ${e2e}/us1-auth.spec.ts -Destination C:/tmp`,
  `Copy-Item -Destination ${e2e}/us1-auth.spec.ts -Path C:/tmp/x.ts`,
  `rm \\\n  ${e2e}/us1-auth.spec.ts`,
  `git rm \\\n  ${e2e}/us1-auth.spec.ts`,
  `cp /tmp/x.ts ${e2e}/us1-auth.spec.ts 2>/dev/null`,
  `cp /tmp/x.ts ${e2e}/us1-auth.spec.ts 2>&1`,
  `cp --target-directory=${e2e} /tmp/us1-auth.spec.ts`,
  `cp -r /tmp/e2e src/Birrapoint.Web/`,
  `mv -t /tmp ${e2e}/us1-auth.spec.ts`,
  `mv ${e2e} /tmp/`,
  `Copy-Item -Path C:/tmp/x.ts ${e2e}/us1-auth.spec.ts -ErrorAction SilentlyContinue`,
  `Move-Item -Destination C:/tmp -Path ${e2e}/us1-auth.spec.ts`,
  `Remove-Item ${e2e} -Recurse -Force`,
  { tool: 'PowerShell', command: `rm ${e2e}/us1-auth.spec.ts` },
  { tool: 'PowerShell', command: `if (Test-Path x) { Remove-Item ${e2e}/us1-auth.spec.ts }` },
  { tool: 'PowerShell', command: `1 | ForEach-Object { Remove-Item ${e2e}/us[1-9]*.spec.ts }` },
  `rm ${e2e}/us[12]*.spec.ts`,
  `rm ${e2e}/us1-auth.spec.t[s]`,
  `rm ${e2e}/us[[:digit:]]-auth.spec.ts`,
  `f() { rm ${e2e}/us1-auth.spec.ts; }`,
  `bash <<EOF\nrm \\\n  ${e2e}/us1-auth.spec.ts\nEOF`,
];
const silentOnE2e = [
  `cat ${e2e}/us1-auth.spec.ts`,
  `sed -n 1,20p ${e2e}/us1-auth.spec.ts`,
  `grep -rn "rm -rf" ${e2e}`,
  `cat ${e2e}/us1-auth.spec.ts > /tmp/copy.ts`,
  `cp ${e2e}/us1-auth.spec.ts /tmp/copy.ts`,
  `cp /tmp/x.ts ${e2e}/`,
  `echo x > ${e2e}/new.spec.ts`,
  `cat <<'EOF' > ${e2e}/new.spec.ts\nrm ${e2e}/us1-auth.spec.ts\nEOF`,
  `git add ${e2e}/us1-auth.spec.ts`,
  `git diff ${e2e}/us1-auth.spec.ts 2>&1 | tee /tmp/diff.txt`,
  `git checkout -- ${e2e}/us1-auth.spec.ts`,
  `rm src/Birrapoint.Web/*.log`,
  `rm -rf ${e2e}/test-results`,
  `sed -i 's/a/b/' src/Birrapoint.Web/package.json`,
  `echo "sed -i x ${e2e}/us1-auth.spec.ts"`,
  // reading a spec, or only naming one, while writing another file
  `Set-Content C:/tmp/o.txt (Get-Content ${e2e}/us1-auth.spec.ts -Raw)`,
  `Set-Content notes.md '${e2e}/us1-auth.spec.ts'`,
  `Out-File -FilePath notes.md -InputObject ${e2e}/us1-auth.spec.ts`,
  `Add-Content .gitignore 'src'`,
  `Add-Content .gitignore '*'`,
  `grep "\\"a > ${e2e}/us1-auth.spec.ts\\"" notes.md`,
  `ls # writes > ${e2e}/us1-auth.spec.ts`,
  `perl -e'print 1' ${e2e}/us1-auth.spec.ts`,
  // dry runs, and globs that do not go into folders
  `git rm -n ${e2e}/us1-auth.spec.ts`,
  `git rm --dry-run ${e2e}/us1-auth.spec.ts`,
  `Remove-Item ${e2e}/us1-auth.spec.ts -WhatIf`,
  `cp -n /tmp/x.ts ${e2e}/us1-auth.spec.ts`,
  `rm *`,
  `sed -i 's/a/b/' *`,
  `cd src/Birrapoint.Web && npm run e2e:smoke > /tmp/e2e.log 2>&1`,
];

const text = sample => sample.command ?? sample;
function run(sample, branch = 'feature/test') {
  return spawnSync(process.execPath, [guard], {
    input: JSON.stringify({ cwd: path.resolve(__dirname, '..', '..'), tool_name: sample.tool ?? 'Bash', tool_input: { command: text(sample) } }),
    encoding: 'utf8',
    env: { ...process.env, GUARD_CURRENT_BRANCH: branch },
    timeout: 15000,
  });
}
const exitCodeFor = (command, branch) => run(command, branch).status;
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
for (const command of blockedE2eEdits) {
  const { status, stderr } = run(command);
  const reset = text(command).includes('reset --hard');
  if (status === 2 && (reset || /\bEdit\b/.test(stderr))) console.log(`ok   - blocked: ${text(command)}`);
  else { console.log(`FAIL - should be blocked (exit ${status}, ${stderr.trim()}): ${text(command)}`); failures++; }
}
for (const command of asked) {
  const { status, stdout } = run(command);
  let decision;
  try { decision = JSON.parse(stdout).hookSpecificOutput; } catch { /* no decision */ }
  if (status === 0 && decision?.permissionDecision === 'ask' && decision.permissionDecisionReason.includes(e2e)) console.log(`ok   - asked: ${text(command)}`);
  else { console.log(`FAIL - should ask (exit ${status}, ${stdout.trim()}): ${text(command)}`); failures++; }
}
// A PreToolUse hook that runs out of time does not block, so a long command must not cost the other
// rules: the file lookups run last, once, and with a limit.
const root = path.resolve(__dirname, '..', '..').split(path.sep).join('/');
const slow = [
  ['many redirections', `${Array.from({ length: 300 }, (_, i) => `echo a >> notes${i}.txt`).join('\n')}\ngit push origin main`],
  ['many brace groups', `rm ${'{a,b}'.repeat(24)}; git push origin main`],
  ['unbalanced braces', `rm ${'{,'.repeat(20000)}; git push origin main`],
  ['a long run of backslashes', `echo ${'\\'.repeat(200000)}x\ngit reset --hard`],
  ['many continued lines', `echo ${'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa \\\n'.repeat(20000)}x\ngit reset --hard`],
  ['many copies from many folders', `${['src', 'tests', 'Docs', 'infra', 'specs', '.github', '.claude'].map(d => `cd ${root}/${d}; cd ${root};`).join(' ')} ${'cp a b; '.repeat(5000)}git reset --hard`],
  ['many aws flags', `aws ${'--a '.repeat(40)}x; git reset --hard`],
  ['network paths', 'echo a > //no-such-host.invalid/share/x; git push origin main'],
];
for (const [name, command] of slow) {
  const started = Date.now();
  const { status } = run(command);
  const ms = Date.now() - started;
  if (status === 2 && ms < 5000) console.log(`ok   - in time: ${name} (${ms} ms)`);
  else { console.log(`FAIL - should be blocked in time (exit ${status}, ${ms} ms): ${name}`); failures++; }
}
const lookups = run(`${Array.from({ length: 300 }, (_, i) => `rm notes${i}.txt`).join('\n')}\nrm ${e2e}/us1-auth.spec.ts`);
if (lookups.stdout.includes('"ask"')) console.log('ok   - asked after many lookups');
else { console.log('FAIL - should ask after many lookups'); failures++; }

for (const command of silentOnE2e) {
  const { status, stdout } = run(command);
  if (status === 0 && stdout === '') console.log(`ok   - silent: ${text(command)}`);
  else { console.log(`FAIL - should be silent (exit ${status}, ${stdout.trim()}): ${text(command)}`); failures++; }
}
console.log(failures === 0 ? '\nAll guard tests passed.' : `\n${failures} guard test(s) failed.`);
process.exit(failures === 0 ? 0 : 1);
