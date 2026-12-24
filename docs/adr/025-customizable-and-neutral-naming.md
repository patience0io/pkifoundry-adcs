# ADR 025: Customizable machine prefixes and neutral script parameters

Status: Accepted. Builds on [ADR 008](008-discovery-and-build-are-separate.md), [ADR 010](010-lab-builder-focus.md), and [ADR 024](024-working-directory-and-data-drive.md).

Foundry builds isolated labs, yet practitioners frequently adapt Foundry designs and PowerShell scripts for staging or production environments. Hardcoding `LAB-` across every suggested hostname, request file, policy section, IIS site, VPN profile, and CA lifetime forced manual edits across multiple files even when the underlying PKI design was sound.

Decisions:

- **Keep explicit safety guardrails intact.** Mandatory intent confirmation switches (`-Lab`), elevation requirements, SHA-256 verification, and typed confirmations remain enforced by `DiscoveryAndBuildStaySeparate`. Primary CA, VM, TLS, and NPS scripts also accept `-ConfirmIntent` as a `[Alias('ConfirmIntent')]` on `-Lab` without breaking existing command lines.
- **Configurable machine name prefix (`lab-host-prefix`).** An optional advanced setting under *Machines > More options* (default `LAB`, 1–6 alphanumeric characters, or `none` for bare role names like `ROOTCA01`, `ISSCA01`, `DC01`) drives every suggested machine name in `LabInventory`, including parallel hierarchies, while preserving per-machine overrides in `LabNames`. Custom prefixes also replace `lab-` in subordinate CA request/certificate filenames (e.g., `corp-issuing.req` or `pki-issuing.req`) and suggest a neutral internal switch name (`<PREFIX>-PKINet` / `PKI-Internal`) while keeping `PKI-LabNet` when the prefix is `LAB`.
- **Parameterized CA lifetimes and service resource names.** `New-LabRootCa.ps1` parameterizes `-ValidityYears`, `-IssuedValidityYears`, `-CrlPeriodWeeks`, and `-CrlOverlapWeeks`; `New-LabEnterpriseRootCa.ps1` parameterizes `-ValidityYears`; `New-LabEnterpriseSubordinateCa.ps1` parameterizes `-PolicyNotice` (with neutral `[CaPolicy]` section name); `New-LabServerTls.ps1` parameterizes `-SiteName`, `-SitePath`, and `-GpoName`; and `New-LabNps.ps1` parameterizes `-VpnName` and `-PolicyName`.
