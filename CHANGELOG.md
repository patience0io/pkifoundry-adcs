# Changelog

Notable changes to PKI Foundry for AD CS. A version is a change to the app and its scripts; it never means a certification authority was contacted or changed.

## [0.27.0] - 2026-12-18

The first public release.

### Added

- A short welcome on first start, with the full Ms-PL one click away. Continue accepts the license.
- A **License** link at the bottom of the main window.
- Signed releases. The app and every script carry an Azure Artifact Signing signature, and each release has SHA-256 checksums and a build-provenance attestation. See [docs/releasing.md](docs/releasing.md).
- Issue templates, with security reports routed to private reporting.

## Earlier versions

Versions 0.1.0 to 0.26.0 were not released publicly. In summary:

- **0.1 to 0.4:** lab design questions, the proposed inventory, static read-only checks and lab build scripts, gated step recording, and the lab report.
- **0.5 to 0.9:** the lab designer with single-tier and two-tier architectures, lab exercises, use-case discovery, parallel RSA, ECDSA, and ML-DSA hierarchies, and the step rail.
- **0.10 to 0.16:** the home screen and ready-made labs, lessons and a PKI glossary, step history and a lab journal, ceremony protection modes, hosting and connectivity choices, and configurable names and paths.
- **0.17 to 0.21:** a Tier 0 jump server, witnessed step ratification, ML-DSA provider detection, and fixes to the CA, template, and publishing scripts.
- **0.22 to 0.26:** Assess for an existing PKI with read-only collectors, the PKI Security Posture score, CA lifetime guidance against NIST IR 8547, key protection guidance with a CSP/KSP provider catalog, and the Ms-PL license.

Design decisions from these versions are recorded in [docs/adr](docs/adr/).
