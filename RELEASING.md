# Releasing Legacy.OpenTelemetry

This project publishes a legacy compatibility package. Releases must preserve
the documented ASP.NET Core 2.1 behavior and must not be presented as a secure
baseline for new applications.

## Release policy

- Use Semantic Versioning, with prerelease identifiers such as `-beta.2` or
  `-rc.1` when a release is not final.
- Use a patch version for compatible bug fixes, a minor version for compatible
  functionality, and a major version for breaking API or wire-format changes.
- Use annotated tags in the form `v<package-version>`, for example
  `v1.0.0-beta.2`.
- Every release must have a matching versioned section in `CHANGELOG.md`.
- Do not publish a package unless its dependency audit, tests, smoke tests,
  package validation, and release approval checks pass.

## Before creating a release tag

1. Confirm that the default branch and CI workflow use the same branch name.
2. Create a release pull request from the default branch.
3. Move the completed entries from `Unreleased` into a new version section.
4. Update `<Version>` in `Directory.Build.props` to the release version.
5. Update `PackageReleaseNotes` in
   `src/Legacy.OpenTelemetry/Legacy.OpenTelemetry.csproj` with the release's
   compatibility and security notes.
6. Update `SECURITY.md` if the supported-version table changes.
7. Run the normal build, test, package, legacy-runtime, package-consumer, and
   collector smoke checks.
8. Merge the release pull request only after all required checks pass.

## Publishing

After the release commit is merged:

```console
git checkout main
git pull --ff-only
git tag --annotate v1.0.0-beta.2 --message "Legacy.OpenTelemetry v1.0.0-beta.2"
git push origin v1.0.0-beta.2
```

The tag starts `.github/workflows/release.yml`. It validates that the tag and
project version match, runs the release checks, creates the package, and waits
for approval through the protected `nuget-release` environment. The workflow
then publishes the package to NuGet.org and creates a GitHub Release using the
matching changelog section. Package signing is optional and is not a release
requirement.

The repository must configure these GitHub settings before the first public
release:

- A `nuget-release` environment with required reviewers.
- A `NUGET_API_KEY` secret scoped to that environment.

The workflow fails rather than publishing if the package is missing, release
validation fails, or protected approval is not granted. NuGet API keys must
never be committed to the repository.

## Recovery

If a package is defective, do not rewrite the existing version. De-list or
unlist it according to the NuGet.org policy, fix the issue, increment the patch
or prerelease version, update the changelog, and publish a new package.

## Release checklist

- [ ] Changelog section and package version match.
- [ ] Package release notes identify the legacy compatibility scope.
- [ ] Dependency audit has no unreviewed advisories.
- [ ] Unit tests and coverage pass.
- [ ] .NET Core 2.1 runtime smoke test passes.
- [ ] Clean package-consumer smoke test passes.
- [ ] Real collector interoperability test passes.
- [ ] Package exists and its metadata identifies the correct version and
      compatibility scope.
- [ ] NuGet publication has protected-environment approval.
- [ ] GitHub Release links to the correct changelog section.
