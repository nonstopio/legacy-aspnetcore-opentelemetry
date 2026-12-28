# Contributing

Thank you for helping maintain Legacy OpenTelemetry.

## Scope

This project supports applications that cannot yet migrate from ASP.NET Core
2.1 and the OpenTelemetry 1.0/RC2 dependency family. Changes should preserve
legacy compatibility. Features intended only for modern runtimes generally
belong in the official OpenTelemetry .NET ecosystem.

## Before opening an issue

- Remove credentials, customer data, endpoints, and other sensitive details.
- Search existing issues for the same problem.
- Include the runtime, package versions, configuration with secrets redacted,
  expected behavior, and actual behavior.

Security vulnerabilities must be reported privately as described in
[SECURITY.md](SECURITY.md), not in a public issue.

## Development workflow

1. Create a focused branch from the default branch.
2. Restore and build the solution.
3. Add or update automated tests for behavioral changes.
4. Update documentation when configuration or public APIs change.
5. Run the same commands used by CI:

   ```console
   dotnet restore Legacy.OpenTelemetry.sln
   dotnet build Legacy.OpenTelemetry.sln --configuration Release --no-restore
   dotnet test Legacy.OpenTelemetry.sln --configuration Release --no-build
   dotnet pack Legacy.OpenTelemetry.sln --configuration Release --no-build
   ```

The CI workflow also runs smoke tests for the generated package and the
ASP.NET Core 2.1 sample. The scheduled integration job runs the sample against
a pinned OpenTelemetry Collector. The local scripts are available under
`tests/Integration`; the legacy runtime smoke test requires ASP.NET Core and
.NET Core runtime 2.1.30, and the collector test requires Docker.

## Releases

Release preparation, versioning, package validation, and NuGet publication are
documented in [RELEASING.md](RELEASING.md). Release changes must include the
appropriate [CHANGELOG.md](CHANGELOG.md) entry.

## Pull requests

Keep pull requests small and explain the compatibility impact. Public API or
wire-format changes should include tests and a migration note. By contributing,
you agree that your contribution is licensed under the repository's MIT License
and that you have the right to submit it.
