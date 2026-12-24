# Architecture

PKI Foundry for AD CS is a .NET 10 WPF application over a domain library. Scripts are static PowerShell files shipped beside it. Labs, imported observations and reports are files.

```text
Person
  -> WPF window (PkiFoundryAdcs.exe)
       -> domain library (PkiFoundryAdcs.Domain)
            -> lab file: <labs>\<id>\project.json
            -> kept scripts: <labs>\<id>\artifacts\<step>\
  -> reads a kept script, checks its SHA-256, runs it on a lab server
  -> runs a read-only check, which writes JSON
  -> imports the JSON into the step, records the step
  -> saves the HTML lab record, or a zip of it, beside the Markdown report
```

The domain library has no UI and no network calls. The window is a shell over it.

## Projects

| Project | Holds |
| --- | --- |
| `src/PkiFoundryAdcs.Domain` | Catalogs, lab file, step planner and gates, the lab model (inventory, names, network, CA lines, transfer, firewall, URLs), the checklist, the report |
| `src/PkiFoundryAdcs.Desktop` | The window: lab designer, design page, step pages, guides, import windows |
| `tests/PkiFoundryAdcs.Domain.Tests` | Domain checks, as a console runner |
| `tests/PkiFoundryAdcs.UiCheck` | A UI Automation walkthrough of the window |

## Flow

1. **Home.** Foundry opens at home (`MainWindow.Home.cs`): recent labs, the ready-made labs in `LabScenarios`, and Combine use cases. `LabScenarios.Apply` runs `LabAdvisor.Apply` on a ready-made lab's use cases and records `lab-scenario`; `LabScenarios.Of` returns it while the use cases are still the scenario's. Each lesson names the steps that teach it, and `LabScenarios.Progress` marks it learned when they are recorded. `PkiGlossary.Mark` finds the PKI terms the pages explain on hover; see [ADR 020](adr/020-lessons-and-glossary.md). See [ADR 019](adr/019-home-and-ready-made-labs.md).
2. **Choose use cases.** Combine use cases opens discovery (`MainWindow.Discovery.cs`, model in `LabAdvisor`). `LabAdvisor.Recommend` maps the chosen use cases to an architecture, a key family, capabilities and reasons; `LabAdvisor.Apply` writes them through `LabDesigner.ChooseArchitecture` and `ChooseCrypto` and records `lab-use-cases`. Skip opens the designer without use cases. `LabAdvisor.Grouped` orders the reasons for display: Notice, Not built, Experimental, Required, Practice, For the lab. See [ADR 013](adr/013-use-case-discovery.md).
3. **Design a lab.** Guided setup (`MainWindow.Setup.cs`, model in `LabSetup`) asks for the goal, what the person already has and the design one page at a time, then reviews them. The advanced designer has the same answers on one page. See [ADR 036](adr/036-goals-and-stopping-points.md). The advanced designer (`MainWindow.LabDesigner.cs`, model in `LabDesigner` and `LabEnvironment`): architecture and cryptography cards, hosting environment (`Hyper-V`, `VMware Workstation Pro`, `My own machines`; see [ADR 028](adr/028-deployment-targets.md)) and connectivity posture (`Fully air-gapped`, `Isolated lab with controlled Internet during prep`, `Connected`), and a summary bar with the capabilities (folded behind Customize lab) and Continue. Continue asks for a name, suggested as `<architecture> lab - yyyy-MM-dd HHmm`, and creates the lab file with the designer's answers. See [ADR 023](adr/023-hosting-connectivity-and-lab-preparation.md).
4. **Configure.** The design page is one combined catalog: `content/catalogs/design-choices.json`, `lab-design.json` and `lab-directory.json`. Questions in the `designer` section belong to the lab designer and are not drawn as questions; the Lab design card above CA design shows them and opens the designer in place. The rest is drawn in sections (`DesignSections.All`): before you build, CA design, operating system, directory, machines, network. A section stays locked until the one before it is finished. A question marked `advanced` is asked under More options in its section; More options opens by itself when an answer in it is not the default or the suggestion (`DesignSections.Changed`). The proposed inventory (`LabInventory.Plan`) follows the answers.
5. **Review.** `Assurance.Evaluate` turns the answers and the imported observations into the architecture's checklist.
6. **Generate.** `content/journeys/pki-journeys.json` is the list of lab steps and what each requires. `JourneyPlanner.Plan` shows the steps that apply to the design. `LabStepGroups` puts each step in the step rail's groups: Foundation, one per CA hierarchy, Operations, Hardening, Use cases and the report, with a stopping point after each part (`LabStops`), and a witnessed ceremony's charter and closeout around them; `JourneyPlanner.LabStepOrder` walks them in that order ([ADR 018](adr/018-step-rail-by-hierarchy.md), [ADR 036](adr/036-goals-and-stopping-points.md)). Each step's page shows the commands for the design and a guide. Keep a copy puts the step's script in the lab folder and records its hash (`ScriptCopy`).

## Lab file

A lab is one JSON file, schema `project.v1` (`schemas/project.v1.json`), read strictly: an unknown field fails. It holds the name, organization, description, design answers, step records, kept scripts with hashes, imported observations, machine names and addresses, Hyper-V host settings, build, join and CA install marks, an activity log, any ceremony sheets, and optional environment preparation & media provenance (`environmentPrep`). A recorded step also keeps the design answers and the script hashes from that moment, and an optional note. A replaced script or observation stays under `artifacts/<step>/history/`. `savedWith` records the Foundry version.

Foundry opens labs saved by 0.27.0 or later. `LabDesigner.Migrate` and `LabWorkspace.KeepExisting` give such a lab the answers this version reads, without changing what it builds. Earlier versions were never public. A lab one of them saved may hold a field that the strict read refuses.

## Scripts: discovery and build

- `discovery/` only reads: server readiness and the lab directory check.
- `build/lab/` changes infrastructure: the Hyper-V or VMware Workstation VMs, the forest, the child domain, Tier 0, the domain join, the CAs, the PKI web server, CA publishing and the Online Responder. Each requires `-Lab`, elevation and a typed confirmation. The CA scripts require `-KeyAlgorithm`.

A domain test enforces that split. See [ADR 008](adr/008-discovery-and-build-are-separate.md).

## Recording a step

Moving between steps only navigates and saves answers. **Record step** is the record, and `JourneyPlanner.Record` runs a gate first (`StepGates`):

| Step | Gate |
| --- | --- |
| Design | Every design section is complete, including the isolation acknowledgment. |
| Directory target | The domain, NetBIOS and Tier 0 account names match the script rules. |
| Server readiness | At least one observation is imported, and none has a blocker for its role. |
| Directory check | The latest check matches the current target, and its checks pass. |
| Join, CA steps | Each server is marked joined, and each CA is marked installed with the design's key. |

`ObservationEvaluator` turns each imported observation into blockers and notes. When an answer, the directory choice or the directory target changes, `ReopenForChangedAnswers` reopens the recorded steps built on it, with a reason. See [ADR 007](adr/007-recording-is-gated-and-reversible.md).

A foundation step can also be *in place* (`LabInPlace`, mark `InPlace`): the person says it was there already. `JourneyPlanner.SettledIds` holds recorded and in-place steps and opens what comes next. `RecordedIds` holds only recorded ones, and it is what reports and scores count. `LabAddressing` covers labs on the person's own network: `LabMachine.Address` stays null there, and commands use `KnownAddress`, which comes from a typed address or a readiness file. See [ADR 035](adr/035-start-from-what-you-have.md).

## The lab designer, presets and the checklist

The designer keeps three concerns apart, each stored as design answers the scripts already read (see [ADR 011](adr/011-lab-designer.md)):

- **Architecture** (`lab-preset`: single-tier, standard, hardened, custom). Each option's `sets` in `lab-design.json` is the preset: the hierarchy, platform defaults, a key size for every family, and the capabilities it recommends. `LabDesigner.ChooseArchitecture` applies it through `LabPresets.Apply`, which keeps a name the person typed and skips an answer another answer rules out, then keeps any answer the person changed from the previous architecture's default.
- **Cryptography** (`algorithm-intent`: pqc, ecc, rsa). `LabDesigner.ChooseCrypto` sets it on its own and moves a Windows Server 2022 lab to 2025 for ML-DSA.
- **Capabilities** (`LabDesigner.Capabilities`): CRL distribution point and OCSP (`lab-revocation`), forest root and child domain (`directory-layout`), Tier 0 (`directory-option-tier0`), CA auditing (`lab-ca-audit`) and the root key ceremony (`lab-key-ceremony`). `LabDesigner.Status` says for each whether it is recommended, selected, turned off by the person, required (OCSP needs CRLs), or unavailable and why. The person's choices are kept in `lab-designer-choices`, so `Resolve` reapplies them after a change of architecture. A capability resolves from the person's choice, then the use cases in `lab-use-cases` (`LabAdvisor.CapabilitiesFor`), then the architecture. `LabAdvisor.Deviations` lists where the design differs from the use-case recommendation. The Use cases group (`tls-site`, `key-archival`, `nps-vpn`, `kdc-check`, with code signing and the virtual smart card) turns on template parameters, journey steps and, for NPS, the server `LAB-NPS01`; see [ADR 014](adr/014-use-cases-drive-the-buildout.md). Parallel hierarchies (`lab-parallel-hierarchies`) add one offline root and one enterprise issuing CA per extra key family. `LabHierarchies` numbers them, and `LabCa` takes the hierarchy from the step id (`lab-root-ca-2`, `lab-enterprise-ca-3`); see [ADR 016](adr/016-parallel-ca-hierarchies.md). A saved `lab-second-hierarchy` lab is still read.

`LabDesigner.Problems` lists designs the scripts cannot generate (a policy CA, a standalone issuing CA, OCSP without an enterprise CA); the CA section reports them, so such a design cannot be recorded. `LabDesigner.Migrate` gives an older lab the answers this version reads without changing what it builds. `LabPresets.Changed` lists the design-page choices that differ from the architecture's defaults.

`Assurance.Evaluate` gives each control a recommendation (with citation ids), a design state (in the design, gap, procedure, not in this lab, not applicable) and a verified state (observed, synthetic, contradicted, marked by you, not yet, not checked by Foundry). Verified comes only from facts in imported read-only files. The checklist gates nothing. Custom has no checklist. See [ADR 009](adr/009-lab-presets-and-checklist.md).

## Cryptography

`DesignAnswers.LabKeyAlgorithm` gives a hierarchy's key: `RSA-2048`, `RSA-3072`, `RSA-4096`, `ECDSA-P256`, `ECDSA-P384`, `ECDSA-P521`, `ML-DSA-44`, `ML-DSA-65` or `ML-DSA-87`. Every CA step's commands pass its own hierarchy's key as `-KeyAlgorithm`. The advisor prefers RSA for directory services, certificate sign-in, network access, SCEP and legacy devices. It puts web and Remote Desktop on the ECDSA hierarchy when one exists. Any ML-DSA hierarchy rules out Windows Server 2022, and the VM guide patches the template with the 2026-05 update (KB5087539). See [ADR 017](adr/017-ecc-hierarchies-and-constraints.md).

### Compatibility

`LabCompatibility` combines the use cases, enabled capabilities, optional `lab-compatibility` choices and earlier Hardened client records. The designer shows this plan on all three presets. Only Hardened enforces the RSA path for applicable workloads. Changing client groups alone does not create a service, a VM or a verified result. `HardenedDesigner.Paths` filters operations by client class. `HardenedAssessment` binds evidence to the effective plan, operation, client and installed path.

### From the designer to an installed CA

1. `LabCaChoices` and `HardenedLab` resolve the active preset, family and role against `LabInventory`. `CaTerm` resolves the lifetimes and cutoffs. The cards edit these choices independently of which family is primary.
2. `KeyReadiness` matches host and guest observations separately. `CaPreflight` checks each target and the relevant parent. `LabCa` generates commands from the effective choices. A blocking parent prevents release of dependent request, approval and completion commands. `LabRunbook` uses the same decision for script inclusion.
3. `LabCa.Installed` matches an installation against the current design and parent. The historical record survives a mismatch. `CaState` summarizes each active CA at the supplied UTC evaluation time. It uses matching observations, then projects from installation or, for a planned CA, from evaluation. It reports conflicts and the reasons records became stale.
4. `LabScorecard` evaluates installation coverage and the weakest classical key across active hierarchies. `HardenedAssessment` separately evaluates the nine controls from current reviews. `Assurance` checks each recorded algorithm against its own design. The desktop, Markdown, HTML and ceremony outputs distinguish the effective configuration from past choices.

See [ADR 032](adr/032-hardened-ca-keys.md) and [what has been tested](hardened-validation.md).

## Report

`ReportWriter.Write` produces Markdown: the architecture, CA key and capabilities, the lab's answers, the steps and their state, a journal, the notes and issues ([ADR 034](adr/034-step-notes.md)), the kept scripts with hashes (a replaced copy says so), the current observations, the preset checklist, and the citations the checklist uses. A lab with synthetic data is labeled synthetic at the top.

`LabRecordHtml` fills `Report/LabRecord.html` after every string is encoded. The page has no network requests. Without its script every section is visible, which is what print uses. With the script, a bar switches Summary, Design, Journal, Scripts, Evidence, and Ceremonies when the lab has a ceremony sheet. Ceremony sheets optionally record protection modes (`single-operator`, `witnessed`, `dual-control`, `split-knowledge`, `quorum`), enforcement mechanisms, sealed envelopes and distinct storage locations, chain-of-custody transfers, and recovery exercises, and can save a standalone printable custody packet (`CeremonyFormsHtml`) under `artifacts/<step>/ceremony/`. Save HTML writes `record.html` beside `project.json`. ZIP export regenerates reports from a reduced project copy and includes applicable scripts and reviewed references. Local files, history and attachments stay in the lab folder. See [ADR 032](adr/032-hardened-ca-keys.md). See [ADR 021](adr/021-lab-record.md) and [ADR 022](adr/022-ceremony-protection-and-custody.md).

## Reference content

`content/packs/microsoft-enterprise-pki-rsa` pins guide version `0.6.0`, updated `2026-12-12`. Citations point at a chapter and an anchor. The app does not read a guides checkout. To take a guide update, review the guide, change the pack version and the citations that should move, and adjust the checklist text in the same change.

## Data folders

| What | Where |
| --- | --- |
| Labs | `%LOCALAPPDATA%\Patience0\PkiFoundryAdcs\labs`, or `FOUNDRY_LABS_DIR` |
| Page scale | `%LOCALAPPDATA%\Patience0\PkiFoundryAdcs\ui-scale.txt`, or `FOUNDRY_UI_SCALE` |

## Distribution

The default build is framework-dependent: `PkiFoundryAdcs.exe`, its DLLs, and `content`, `discovery`, `build`, `fixtures` and `schemas`, on the Microsoft .NET 10 desktop runtime.

Release builds should be Authenticode-signed, including `PkiFoundryAdcs*.exe`, `PkiFoundryAdcs*.dll` and the scripts. This repository does not include the signing pipeline. The window verifies the application assembly with `WinVerifyTrust`, with no revocation fetch, and shows a banner when the build is unsigned or its signature does not verify. The manifest requests `asInvoker`.
