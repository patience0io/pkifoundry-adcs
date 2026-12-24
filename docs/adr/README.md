# Design decisions

Each record says what was decided and why, at the time it was written. Later records change some of the earlier ones, so check the last column before you rely on a detail. For how the app works today, read [the architecture](../architecture.md).

| ADR | Decision | Status | Note |
|---|---|---|---|
| [001](001-working-name.md) | Working name | **Replaced** | Working name, replaced by ADR 026 |
| [002](002-desktop-app-and-static-scripts.md) | Desktop app and static scripts | Applies |  |
| [003](003-evidence-versus-conclusions.md) | Evidence versus conclusions | Applies in part | Changed by ADR 010 |
| [004](004-citation-boundary.md) | Citation boundary | Applies |  |
| [005](005-genai-is-analysis.md) | GenAI is analysis | **Replaced** | Replaced by ADR 010, which removed GenAI features |
| [006](006-journeys.md) | Journeys are a dependency list | Applies in part | Changed by ADR 007, 008 and 010 |
| [007](007-recording-is-gated-and-reversible.md) | Recording is a separate, evidence-gated, reversible act | Applies in part | Changed by ADR 035 |
| [008](008-discovery-and-build-are-separate.md) | Discovery reads, build changes, and each project owns its files | Applies |  |
| [009](009-lab-presets-and-checklist.md) | A lab preset fills in the design and sets the bar its checklist measures | Applies in part | Changed by ADR 011 and 027 |
| [010](010-lab-builder-focus.md) | The product is a lab builder | Applies in part | Changed by ADR 011 and 037 |
| [011](011-lab-designer.md) | The lab designer keeps architecture, cryptography and capabilities apart | Applies in part | Changed by ADR 012 |
| [012](012-lab-exercises.md) | The five lab exercises are choices, and they stay lab exercises | Applies |  |
| [013](013-use-case-discovery.md) | Use-case discovery recommends; the designer decides | Applies in part | Changed by ADR 015 and 019 |
| [014](014-use-cases-drive-the-buildout.md) | Use cases drive the buildout | Applies in part | Changed by ADR 036 |
| [015](015-second-ca-hierarchy.md) | A second CA hierarchy in one lab | Applies in part | Changed by ADR 016 and 018 |
| [016](016-parallel-ca-hierarchies.md) | Parallel CA hierarchies | Applies in part | Changed by ADR 017 and 018 |
| [017](017-ecc-hierarchies-and-constraints.md) | ECDSA hierarchies and CA constraints | Applies |  |
| [018](018-step-rail-by-hierarchy.md) | A step rail grouped by hierarchy | Applies |  |
| [019](019-home-and-ready-made-labs.md) | A home screen, ready-made labs, and More options | Applies in part | Changed by ADR 036 |
| [020](020-lessons-and-glossary.md) | Lessons, a glossary, and Harden a CA | Applies |  |
| [021](021-lab-record.md) | The lab file is the lab record | Applies in part | Changed by ADR 032 and 034 |
| [022](022-ceremony-protection-and-custody.md) | Ceremony protection modes, physical custody, and printable forms | Applies |  |
| [023](023-hosting-connectivity-and-lab-preparation.md) | Hosting environment, connectivity posture, and lab environment preparation | Applies in part | Changed by ADR 028 and 035 |
| [024](024-working-directory-and-data-drive.md) | Configurable script working directory and optional Hyper-V D:\ data drive | Applies in part | Changed by ADR 026 and 033 |
| [025](025-customizable-and-neutral-naming.md) | Customizable machine prefixes and neutral script parameters | Applies |  |
| [026](026-pki-foundry-for-ad-cs.md) | The product is PKI Foundry for AD CS | Applies in part | Changed by ADR 027 and 033 |
| [027](027-public-release.md) | Public release | Applies |  |
| [028](028-deployment-targets.md) | Deployment targets: Hyper-V, VMware Workstation Pro, and bare metal or manual | Applies in part | Changed by ADR 035 |
| [029](029-enterprise-hsm-simulator.md) | Enterprise HSM simulator, and ML-DSA keys outside the hardware provider | Applies |  |
| [030](030-outbound-firewall-and-alert-delivery.md) | Outbound Host Firewall Allowlisting & Configurable PKI Alert Delivery | Applies |  |
| [031](031-witnessed-ceremony-seals.md) | Witnessed Ceremony Seals, Charter, and Closeout | Applies in part | Changed by ADR 034 |
| [032](032-hardened-ca-keys.md) | Hardened CA key policy and evidence | Applies |  |
| [033](033-independent-vm-disks-and-c-drive.md) | Independent VM disks and the C: working folder | Applies |  |
| [034](034-step-notes.md) | Notes and issues on every step | Applies |  |
| [035](035-start-from-what-you-have.md) | Start from what you have | Applies |  |
| [036](036-goals-and-stopping-points.md) | Goals and stopping points | Applies |  |
| [037](037-production-preparation.md) | Preparing for production | Applies |  |
