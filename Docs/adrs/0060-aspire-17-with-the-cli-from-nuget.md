# 0060 - Aspire 17 with the CLI from NuGet

**Status:** Accepted
**Date:** 2027-01-02

## Context
The local stack ran on Aspire 13.6. Aspire 17 changes the AppHost model: `Aspire.AppHost.Sdk` is obsolete (`ASPIRE012`), so is `AddProject<Projects.X>` (`CS0618`, an error here), and C# AppHosts take DCP and the dashboard from the Aspire CLI bundle (opting out is error `ASPIRE013`). The CLI therefore becomes a requirement to run the stack, and its version matters.

## Decision
- The AppHost is a `Microsoft.NET.Sdk` project that references `Aspire.Hosting.AppHost` and `Aspire.Hosting.Dotnet` 17.
- The API is added with `AddDotnetProject("api", <path>)`. There is no `ProjectReference` to `BirraPoint.Host`; Aspire builds it on start.
- `AspireCliInvocationMode=DnxPinned`: `dotnet build` and `dotnet run` get `Aspire.Cli` from NuGet, in the version of `Aspire.Hosting.AppHost`.
- `dotnet run --project src/Aspire/BirraPoint.AppHost` stays the command. It hands over to `aspire run` and keeps the launch profiles.

## Consequences
- No developer or CI installs the CLI, and an older one on the `PATH` is not used by `dotnet run`.
- Building the AppHost needs NuGet access to get the CLI.
- Starting through the CLI itself (`aspire run`, VS Code Aspire launch) uses the CLI on the `PATH`. Keep it on the same major: `aspire update --self`.
- The console only shows a summary. Details are in `~/.aspire/logs`, which `e2e.yml` uploads on failure.
- `aspire run --watch` is not available with `AddDotnetProject`.
- Default images moved: RabbitMQ 4.3 to 4.4, Mailpit 1.31.2 to 1.35.1. Postgres (16) and Keycloak (26.2) stay pinned. Container and volume names are the same, so local data is kept.
- Alternatives rejected:
  - Stay on 13.6: holds back package versions.
  - Staged migration with suppressed `ASPIRE012`/`CS0618`: suppressions and the legacy model.
  - CLI installed on each machine and in CI (Path mode): an extra step and version drift.
  - Unversioned `dnx` mode: takes the latest CLI, not the one of the packages.
- Supersedes the `ASPIRE010` consequence of ADR-0039.
