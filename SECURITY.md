# Security Policy

## Supported versions

Until the first public release, only the latest commit on the default branch is
eligible for security fixes. After release, this table should be updated with
the maintained package versions.

| Version | Supported |
| --- | --- |
| Default branch | Yes |
| Unreleased or older builds | No |

The package's release process is documented in
[RELEASING.md](RELEASING.md). Package signing is optional and is not required
for publication.

The project depends on end-of-support frameworks for compatibility. A supported
version of this library does not make the underlying runtime or its dependencies
supported or secure.

## Legacy OpenTelemetry instrumentation

The ASP.NET Core 2.1 integration is pinned to OpenTelemetry instrumentation that
predates upstream query-string redaction. To preserve compatibility, the custom
trace exporter removes `url.query` and strips query strings and fragments from
`http.url`, `url.full`, and `http.target` before producing OTLP JSON.

This is a defense at the exporter boundary, not an upgrade of the affected
dependency. NuGet will therefore continue to report the upstream advisory. It
also cannot sanitize query data that an application writes into unrelated custom
attributes or log messages.

The underlying `Activity` remains unchanged in memory. Applications must not
register another trace exporter unless that exporter independently removes the
same query-string attributes; otherwise, the additional exporter can transmit
the original unsanitized values.

## Reporting a vulnerability

Do not open a public issue or include credentials or exploit details in public
logs. Use GitHub's **Report a vulnerability** link on the repository's Security
tab to submit a private advisory.

Include affected versions, impact, reproduction steps, and any suggested
mitigation. Maintainers will acknowledge a report as soon as practical and will
coordinate disclosure after assessing it.

If private vulnerability reporting is not enabled for the repository, contact
the maintainers privately through the organization contact listed on the GitHub
profile. Enable GitHub private vulnerability reporting before the first release.
