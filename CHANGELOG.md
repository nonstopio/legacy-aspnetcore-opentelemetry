# Changelog

All notable changes to `Legacy.OpenTelemetry` are documented here.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Changed

- Documentation and release automation are being prepared for repeatable
  legacy-compatibility releases.

## [1.0.0-beta.1] - 2026-11-17

### Added

- A .NET Standard 2.0 compatibility package for applications that remain on
  ASP.NET Core 2.1.
- OTLP/HTTP JSON trace exporting and Serilog log exporting.
- Configuration, package-consumer, legacy-runtime, and collector integration
  smoke tests.

### Security

- Exporter-boundary URL sanitization for query strings and fragments.
- Dependency auditing with an explicit reviewed-advisory baseline.

### Known limitations

- ASP.NET Core 2.1 and the package's legacy dependency family are out of
  support. This package is not recommended as a secure production baseline.
- Applications must protect collector credentials and must not put secrets in
  arbitrary activity attributes or log messages.
