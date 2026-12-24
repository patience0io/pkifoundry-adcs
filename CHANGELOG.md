# Changelog

Notable changes to PKI Foundry for AD CS. A version is a change to the app and its scripts; it never means a certification authority was contacted or changed.

## [0.28.0] - 2026-12-24

**PKI Foundry for AD CS v0.28.0 adds guided lab design and VMware Workstation Pro support.** You can plan hardware-backed CA keys, rehearse a witnessed root key ceremony and compare your lab with the PKI you intend to build in production.

Choose the new Windows installer for managed upgrades and rollback, or download the portable ZIP. Both include the .NET 10 desktop runtime.

### Windows installation

- Setup installs for the current user or all users, keeps the previous installed release by default and leaves labs in place on uninstall. Click the footer version to switch releases. A portable ZIP remains available.
- Reopening the same Setup offers Repair and Uninstall. Setup remembers the installation scope and warns if a different scope would create another copy.
- Both packages bundle the .NET desktop runtime and check shipped resources against hashes embedded in the application. Official builds require local Windows trust for the signed manifest.
- New labs record their creating version. The first save after upgrading preserves the previous project JSON beside the lab. Back up the complete lab folder separately for recovery.

### Before you update

- **Keep a copy of your labs folder if you may go back.** This version opens labs saved by 0.27.0. Once it saves a lab, 0.27.0 cannot open it.
- **A lab in progress keeps what it uses:** its working folder, disks, virtual switch and transfer disk. New labs get the new defaults below.
- **Save each script again before you run it.** Most of them changed, so their hashes changed too. VM commands copied from 0.27.0 now need more disk space, because every VM gets its own disk unless you name it in `-DifferencingVmName`.

### Added

#### Design and build

- **A four-page guide.** Goal, What you have, Design and Review open in any order. A panel beside them shows the machines, steps, first stopping point and estimated time. The advanced designer has the same answers on one page. See [ADR 036](docs/adr/036-goals-and-stopping-points.md).
- **Start from what you have.** Mark servers, a domain or domain joins as *in place, stated by you*, and later steps open. Use DHCP or your own addresses if you prefer. A file you import confirms or contradicts what you stated. See [ADR 035](docs/adr/035-start-from-what-you-have.md).
- **Stopping points.** Build the foundation and a working chain first. Add operations, hardening and use cases later, or leave them out.
- **Notes and issues** on every step and guide page. An issue stays open until you write what fixed it. See [ADR 034](docs/adr/034-step-notes.md).
- **VMware Workstation Pro**, with a script that clones the servers and guides for templates, ISO installs, networks, virtual TPMs and USB devices. See [ADR 028](docs/adr/028-deployment-targets.md).
- **Build from an ISO** instead of a template, on Hyper-V or VMware.
- **What it does.** Every script and generated command has a plain-English summary and the guard rails read from the script itself.
- **Manual transfer packages** for isolated machines: numbered files grouped by where they run, with hashes and handoffs. See the [transfer guide](docs/manual-transfer.md).

#### Ceremonies and production

- **Rehearse a root key ceremony** on one offline machine, from charter to closeout, alone or with a team.
- **Witnessed ceremonies.** Participants agree to a charter. Key steps are then witnessed and sealed read-only, and breaking a seal takes agreement and a written reason. The seal log is hash-chained, and participants can sign it with their own password-protected keys. See [ADR 031](docs/adr/031-witnessed-ceremony-seals.md).
- **Prepare for production.** Write down the PKI you intend to build, see what the lab rehearsed and what is still open, and write a pack with that comparison, a ceremony kit and CAPolicy drafts. It deploys nothing and approves nothing. See [ADR 037](docs/adr/037-production-preparation.md).

#### Keys, revocation and monitoring

- **Key, provider and lifetime for each CA**, with a searchable catalog of CSPs and KSPs and planning limits on RSA and ECDSA lifetimes.
- **Three security profiles for Hardened 2-tier:** Hardened, Hardened + FIPS 140-3 and High Assurance. Each control needs its own evidence before it earns credit. See the [operator guide](docs/hardened-ca-keys.md).
- **Installed key checks.** Read-only collectors report a CA key's provider, certificate and export policy, in a lab and in Assess. They do not prove where a key was generated.
- **Enterprise HSM simulator** (experimental). Keeps RSA and ECDSA CA keys in Utimaco's simulator, which you download yourself. The lab scores them as software keys. See [ADR 029](docs/adr/029-enterprise-hsm-simulator.md).
- **OCSP for every RSA and ECDSA hierarchy.** The responder also stops answering *good* for a serial number its CA never issued.
- **PKI alerts** from the jump server by default, or through a relay. They now cover the responder too. **Outbound firewall rules** are on in Hardened 2-tier. See [ADR 030](docs/adr/030-outbound-firewall-and-alert-delivery.md).

### Changed

- **Bare Metal and Manual / Other are now one choice, My own machines.** The two led to the same steps.
- **New labs work in `C:\PkiFoundry`,** with no D: data disk. Each VM gets its own disk; choose **Space-saving disks** to share the template's. The VM scripts check for free space first. See [ADR 033](docs/adr/033-independent-vm-disks-and-c-drive.md).
- **Neutral names.** New labs use the switch `PKI-LabNet` and the transfer label `PKITRANSFER`.
- **Smaller servers.** Server VMs start with 1 vCPU and 2 GB of memory. Windows 11 clients keep 2 vCPUs and 4 GB.
- **Hardened Enterprise PKI** builds RSA and ECDSA hierarchies. ML-DSA has its own starting points.
- **Assess reads more plainly.** Questions, areas and reports use everyday words.
- **The report ZIP** holds fresh reports, a runbook and the scripts that apply. It cannot restore a lab, so keep the lab folder.

### Fixed

- With more than one hierarchy, a readiness file now counts only for the server it names.
- Address commands no longer assume a network adapter called `Ethernet`. They stop before the rename if they can't find exactly one.
- **How to use** no longer shows wrapped sentences as commands to copy.
- The Windows 11 local account steps no longer use `ms-cxh:localonly`, and check for `bypassnro.cmd` before using it.
- Approving a subordinate CA checks the root's remaining life and settings before it signs.
- Changing a CA's host, provider, key or lifetime reopens only the steps it affects.

### Removed

- Support for labs saved before 0.27.0. None of those versions were public.

### Not validated

Automated tests use fixtures and stand-ins. These have not run on the real thing:

- the Hyper-V and VMware scripts and the Windows 11 setup steps, on a real host
- the root ceremony scripts, on a real root CA
- the Online Responder changes, on a real responder
- the HSM simulator scripts, against the simulator
- CA keys in a virtual TPM, an HSM, a smart card or a YubiKey

Read each script before you run it, and please report what you find. [What has been tested](docs/hardened-validation.md) has the details.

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
