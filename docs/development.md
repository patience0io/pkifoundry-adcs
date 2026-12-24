# Development

## Requirements

- Windows
- .NET 10 SDK (10.0.405 or a later 10.0 feature band; see `global.json`)
- Windows PowerShell 5.1 on the lab servers when you run the scripts for real

Ordinary SDK builds use the shared Windows desktop framework. The [installer build](installation.md#build-and-test) explicitly restores Microsoft runtime packs for win-x64. There are no NuGet package references. `nuget.config` clears package sources so a restore cannot add one quietly.

## Commands

From the repository root:

```powershell
dotnet build PkiFoundryAdcs.sln -c Release
dotnet run --project tests/PkiFoundryAdcs.Domain.Tests -c Release --no-build
dotnet run --project src/PkiFoundryAdcs.Desktop -c Release
dotnet run --project tests/PkiFoundryAdcs.UiCheck -c Release --no-build
```

Build before the UI check. It starts `src/PkiFoundryAdcs.Desktop/bin/Release/net10.0-windows/PkiFoundryAdcs.exe`, designs labs in the lab designer, and walks the design, the VM, readiness, join and CA steps with labeled synthetic data. It needs a desktop session. Set `FOUNDRY_UICHECK_SHOTS` to a folder to save a screenshot of each page it passes.

The domain tests cover catalog visibility, strict import, forbidden keys, schema versions, the lab file round trip and how earlier files load, step gates, reopen on change, per-lab artifacts, lab id validation, script hashes, the discovery and build split, the inventory, network, names and CA lines, the presets, the lab designer and its migration of earlier labs, the checklist, and the report.

Flow tests record gated steps through a `Rec` helper. It answers the design and the target and imports the labeled fixtures, the way a person would. Gate tests call `JourneyPlanner.Record` directly.

### CA regression checks

Run these separately after the Release build on Windows. The PowerShell check exercises the issuance helpers with simulated settings and certificates. It does not install a CA or submit a request. The desktop checks require an interactive session.

```powershell
& ./tests/PkiFoundryAdcs.Domain.Tests/IssuancePolicy.Tests.ps1
& ./tests/PkiFoundryAdcs.Domain.Tests/VmwareNetwork.Tests.ps1
& ./tests/PkiFoundryAdcs.Domain.Tests/VmDisks.Tests.ps1
& ./tests/PkiFoundryAdcs.Domain.Tests/RootCeremony.Tests.ps1
dotnet run --project tests/PkiFoundryAdcs.UiCheck -c Release --no-build -- --second-lab
dotnet run --project tests/PkiFoundryAdcs.UiCheck -c Release --no-build -- --versions
dotnet run --project tests/PkiFoundryAdcs.UiCheck -c Release --no-build -- --guided
dotnet run --project tests/PkiFoundryAdcs.UiCheck -c Release --no-build -- --goals
dotnet run --project tests/PkiFoundryAdcs.UiCheck -c Release --no-build -- --notes
dotnet run --project tests/PkiFoundryAdcs.UiCheck -c Release --no-build -- --own
dotnet run --project tests/PkiFoundryAdcs.UiCheck -c Release --no-build -- --production
dotnet run --project tests/PkiFoundryAdcs.UiCheck -c Release --no-build -- --assess
dotnet run --project tests/PkiFoundryAdcs.UiCheck -c Release --no-build -- --prerequisites
dotnet run --project tests/PkiFoundryAdcs.UiCheck -c Release --no-build -- --compatibility
dotnet run --project tests/PkiFoundryAdcs.UiCheck -c Release --no-build -- --designer-help
dotnet run --project tests/PkiFoundryAdcs.UiCheck -c Release --no-build -- --ca-cards
dotnet run --project tests/PkiFoundryAdcs.UiCheck -c Release --no-build -- --providers
dotnet run --project tests/PkiFoundryAdcs.UiCheck -c Release --no-build -- --hardened
dotnet run --project tests/PkiFoundryAdcs.UiCheck -c Release --no-build -- --mldsa
dotnet run --project tests/PkiFoundryAdcs.UiCheck -c Release --no-build -- --preflight
dotnet run --project tests/PkiFoundryAdcs.UiCheck -c Release --no-build -- --key-evidence
dotnet run --project tests/PkiFoundryAdcs.UiCheck -c Release --no-build -- --hyperv
dotnet run --project tests/PkiFoundryAdcs.UiCheck -c Release --no-build -- --ceremony
dotnet run --project tests/PkiFoundryAdcs.UiCheck -c Release --no-build -- --vmware
dotnet run --project tests/PkiFoundryAdcs.UiCheck -c Release --no-build -- --vmware-airgap
dotnet run --project tests/PkiFoundryAdcs.UiCheck -c Release --no-build -- --vmware-vtpm
```

The provisioning checks open temporary labs and exercise template guidance, compact inventory and build sections, and the transition to guest readiness. The Hyper-V check records read-only confirmations for both required templates while leaving the optional patch unchecked. The Workstation check visits all eight guide pages with separate Server Core and Desktop Experience parent folders. It checks the Custom wizard choices, a saved snapshot name and both VMX paths. The air-gapped check verifies that Internet patching is disabled. The PowerShell tests simulate missing networks, explicit conflicts, confirmations and VMX adapter state. None of these checks executes a provisioning command.

The VMware and Hyper-V checks switch between delivery modes, inspect host and guest package contents and exercise offline readiness. The preflight check inspects the released root guide for receiver hash checks, collection before transcript closure and the evidence return. Domain tests exercise provider counts and event selection in Windows PowerShell with local fixtures replacing the live collector. These checks use the Windows PowerShell 5.1 parser on generated scripts without running them. When adding a guide action, assign its execution destination and stable operation in the guide builder. For shared modules set the command's `RunOn` and register operation names in `GuideActions`. Include support bytes and destinations explicitly. Keep exchange data separate from the package.

On real hosts, test a new online VM and offline root from each applicable media source. Confirm the online adapter works, the offline VM has zero adapters, and offline transfer still works (including Hyper-V Guest Service Interface and transfer VHDX). On Workstation, verify that a mixed batch creates a linked DC and full vTPM CAs. Check the Workstation tab, powered-off state, File > Open fallback and library after restarting Workstation. Confirm there is no parent dependency warning, then encrypt, add the TPM, and verify the root has no adapter and the issuer retains its VMnet and MAC. Test recovery in isolation. Reopen a changed host configuration and check that the guide asks for review again.

See [what has been tested](hardened-validation.md) for what still needs a real machine. CI parses every script with the Windows PowerShell 5.1 parser and runs PSScriptAnalyzer at error severity when it is installed. A real run still needs a lab: see `build/lab/README.md`.

Tests are an executable rather than xUnit. xUnit is a third-party package, and this solution does not take one. CI runs that executable, builds Release, and fails if `HttpClient` or `WebRequest` appears under `src` or `tests`.

## Environment variables

| Variable | Effect |
| --- | --- |
| `FOUNDRY_LABS_DIR` | Folder for lab files, instead of `%LOCALAPPDATA%\Patience0\PkiFoundryAdcs\labs` |
| `FOUNDRY_UI_SCALE` | Page scale, such as `1` for 100%, instead of the saved choice |
| `FOUNDRY_UICHECK_SHOTS` | Folder for the UI check's screenshots. Each one shows only the app's own window |
| `FOUNDRY_SOFTWARE_RENDER` | `1` draws without the graphics card, so screenshots work on a desktop that is not shown |

## Layout

- `LICENSE`, `NOTICE.md`, `TRADEMARKS.md`, `SECURITY.md`, `CONTRIBUTING.md`: the Ms-PL, copyright, marks, vulnerability reports, and contribution expectations
- `.github/workflows`: CI on every push and pull request, and the signed release, run by hand (see [releasing.md](releasing.md))
- `.github/scripts/Test-PublicContent.ps1`: the content check CI runs for keys, tokens, and files that should not be published
- `src/PkiFoundryAdcs.Domain`: catalogs, the lab file, the step planner and gates, the lab model, the checklist, the report
- `src/PkiFoundryAdcs.Desktop`: the WPF window
- `content`: the citation pack, the design catalogs and the step list
- `schemas`: JSON Schema for the lab file and the read-only checks
- `discovery/lab-server-readiness`: a static read-only server observation
- `discovery/lab-directory-check`: a static read-only check of the new forest
- `discovery/pki-assessment`: the read-only posture collector that Assess imports
- `build/lab`: the lab build scripts. See its README for the order.
- `fixtures`: labeled synthetic observations
- `tests/PkiFoundryAdcs.Domain.Tests`: domain checks
- `tests/PkiFoundryAdcs.UiCheck`: window walkthrough

The app does not run any of these scripts.

## Labs

A lab is one JSON file, schema `project.v1`, in a folder of its own with its kept scripts and imported files. Do not commit lab files.

## Updating guide citations

1. Read the new guide revision.
2. Change `content/packs/microsoft-enterprise-pki-rsa/pack.json` and the citation records that should move.
3. Change checklist text only when the cited default changed.
4. Keep the sentences in this repository original. Do not paste chapter prose in.

The running app never opens the guides repository.

## Signing and releases

Development builds are not signed, and the app says so. Releases are built, signed with Azure Artifact Signing, and checked by the release workflow; see [releasing.md](releasing.md). Do not rewrite a script after it is signed. A rewritten script no longer matches the signature a person can verify.
