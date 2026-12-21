#!/usr/bin/env bash
# Fails when a NuGet package, direct or transitive, has a High or Critical advisory; lower
# severities only warn. Reads the JSON report from stdin:
#   dotnet list BirraPoint.sln package --vulnerable --include-transitive --format json \
#     | bash .github/scripts/check-vulnerable-packages.sh
# An unreadable or incomplete report fails too: "no data" must not pass as "no findings".
# Pull requests only (ci.yml). Restore and release.yml never fail on an advisory, so a newly
# published one cannot block an urgent release (Directory.Build.props).
set -uo pipefail

node -e '
let text = "";
process.stdin.on("data", chunk => (text += chunk));
process.stdin.on("end", () => {
  let report;
  try { report = JSON.parse(text); } catch {
    console.log("::error::The vulnerability report is not valid JSON.");
    process.exit(1);
  }
  let failed = false;
  for (const problem of report.problems ?? []) {
    console.log(`::error::Incomplete vulnerability report: ${problem.text}`);
    failed = true;
  }
  if (!report.projects?.length) {
    console.log("::error::The vulnerability report lists no projects.");
    failed = true;
  }
  const findings = new Map();
  for (const project of report.projects ?? []) {
    for (const framework of project.frameworks ?? []) {
      for (const pkg of [...(framework.topLevelPackages ?? []), ...(framework.transitivePackages ?? [])]) {
        for (const { severity, advisoryurl } of pkg.vulnerabilities ?? []) {
          const key = `${severity}: ${pkg.id} ${pkg.resolvedVersion} ${advisoryurl}`;
          const projects = findings.get(key) ?? { severity, names: new Set() };
          projects.names.add(project.path.split(/[\\/]/).pop());
          findings.set(key, projects);
        }
      }
    }
  }
  for (const [key, { severity, names }] of findings) {
    const blocking = !/^(low|moderate)$/i.test(severity);
    failed ||= blocking;
    console.log(`::${blocking ? "error" : "warning"}::${key} (${[...names].join(", ")})`);
  }
  if (!failed) console.log("ok - no High or Critical NuGet advisories");
  process.exit(failed ? 1 : 0);
});
'
