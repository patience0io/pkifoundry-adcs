# PKI Foundry for AD CS

*Understand first. Build second.*

<p align="center">
  <img src="docs/images/tour.webp" width="900" alt="A short tour of PKI Foundry for AD CS: the start page, the ready-made labs, the lab designer, a guided build step, and an assessment of an existing PKI with its PKI Security Posture score.">
</p>

PKI Foundry for AD CS is a Windows desktop app for learning, designing, and reviewing Microsoft Active Directory Certificate Services (AD CS). It writes the PowerShell and the step-by-step guides; you read every script and run it yourself.

PKI Foundry for AD CS is an independent open-source project by Patience0. It is not affiliated with, sponsored by, or endorsed by Microsoft.

## What do you want to do?

- **Try one thing.** Choose one of seven ready-made labs, such as an enterprise PKI, a post-quantum CA or domain controller enrollment, or say what the lab should let you do. Foundry plans the machines and writes the steps. Build it in parts, and stop when you have what you came for. [Choose a lab](docs/lab-experiments.md).
- **Rehearse a root key ceremony.** Practice on one offline machine, alone or with your team. A charter opens the ceremony, the key steps are witnessed and sealed, and a closeout ends it with everyone's attestation.
- **Prepare for production.** Write down the PKI you intend to build. See what the lab rehearsed, what it did differently and what is still open, then take away a comparison, a ceremony kit and CAPolicy drafts to review.
- **Assess a PKI you already run.** Answer from what you know, or import the output of read-only collector scripts that you run. Foundry shows the gaps and what to do first. It never changes your PKI.

## Install

Choose a Windows 10 or 11 x64 download from [Releases](https://github.com/patience0io/pkifoundry-adcs/releases/latest). Both include the .NET 10 desktop runtime and work offline. Download `SHA256SUMS.txt` too, then [check the download](docs/releasing.md#checking-a-download) and confirm the publisher is **Patience0 LLC**.

| Download | Getting started |
|---|---|
| **Installer** · `PkiFoundryAdcs-0.28.0-Setup.exe` | Double-click Setup. Choose the current user or all users, then open **PKI Foundry for AD CS** from Start. |
| **Portable** · `PkiFoundryAdcs-0.28.0-Portable.zip` | Extract the entire ZIP to a fresh folder and open `PkiFoundryAdcs.exe`. Keep the files together. |

To **Repair** or **Uninstall**, close Foundry and run Setup again for the installed version. For a current-user installation, open Setup without administrator privileges. Uninstalling keeps your labs and settings.

Both downloads save labs under `%LOCALAPPDATA%\Patience0\PkiFoundryAdcs\labs` by default. Set `FOUNDRY_LABS_DIR` to use another folder.

Before upgrading, back up complete lab folders including artifacts and evidence. Select the version in the footer to launch a retained release. A retained version can open only compatible projects. [Installation and rollback](docs/installation.md) covers offline trust, silent setup and recovery.

## How a lab works

- **Start from what you have.** Foundry can help you build the machines and the domain, or work with ones that are already running.
- **Choose where it runs:** Hyper-V, VMware Workstation Pro or your own machines.
- **Choose the keys.** Pick RSA, ECDSA or ML-DSA, then a provider and a lifetime for each CA. In Hardened labs, you can check which provider holds the key, whether it matches the CA certificate and what the export policy allows. An experimental option uses Utimaco's HSM simulator. See [CA keys and lifetimes](docs/hardened-ca-keys.md).
- **Read before you run.** Every script has a plain-English summary of what it does and what it checks first.
- **Carry scripts to isolated machines** as numbered files with their hashes. See [manual transfer](docs/manual-transfer.md).
- **Write down what happened.** Add a note or report an issue on any step. Export a report, a runbook and ceremony forms at the end.

The PKI Security Posture score is a projection from a design, or a summary of your answers. Use it to find gaps. It is not a certification or an audit.

## What is and isn't tested

Automated tests cover the designs, the generated commands and the app itself. The provisioning and ceremony scripts are tested with stand-ins for Hyper-V, VMware and the CA. **Most of what is new in 0.28.0 has not run on real hosts yet,** and no CA key in a virtual TPM, HSM or smart card has been tested. [What has been tested](docs/hardened-validation.md) has the list. If you try something on it, [tell us how it went](https://github.com/patience0io/pkifoundry-adcs/issues).

## Screenshots

<table>
  <tr>
    <td width="50%" valign="top">
      <a href="docs/images/home.png"><img src="docs/images/home.png" alt="Seven starting points: three for post-quantum PKI and four for enterprise PKI, with a lab to continue at the top."></a>
      <br><sub><b>Choose a goal.</b> Open one to see its machines, what you need first and about how long it takes.</sub>
    </td>
    <td width="50%" valign="top">
      <a href="docs/images/designer.png"><img src="docs/images/designer.png" alt="Standard 2-tier with RSA and ECDSA hierarchies, each with its own key storage and root and issuer lifetimes."></a>
      <br><sub><b>Design a lab.</b> Choose the hierarchy, key families, key storage and lifetimes on one page, or let Guided setup ask for them one at a time.</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <a href="docs/images/lab-step.png"><img src="docs/images/lab-step.png" alt="The issuing CA step: the idea behind it, its guide, and the lab steps grouped by hierarchy with stopping points."></a>
      <br><sub><b>Build step by step.</b> Each step explains the idea, follows the work across machines, and gives you the guide and the script to read before you run it.</sub>
    </td>
    <td width="50%" valign="top">
      <a href="docs/images/assess.png"><img src="docs/images/assess.png" alt="Assess an existing PKI: questions answered from imported collector output, the PKI Security Posture score, its findings, and scores by area."></a>
      <br><sub><b>Review a PKI you already run.</b> Import the output of read-only collector scripts, and Assess answers what it can, scores the PKI by area, and explains each finding.</sub>
    </td>
  </tr>
</table>

## How it keeps you in control

- The app runs locally. It has no network client and opens no listener. It does not contact a CA, a domain controller, or any other service.
- Foundry never runs a script. You copy it, read it, compare its hash, and run it where you choose.
- Scripts under [`discovery/`](discovery) only read. Scripts under [`build/lab/`](build/lab) change a machine, are written for an isolated lab, and require `-Lab`, elevation, and a typed confirmation. They never store a password, download code, or restart the computer.
- Release builds and scripts are Authenticode-signed. The app says when a build is unsigned.

Foundry is a learning and design tool. It helps you prepare for a production PKI. It is not a production deployment tool, and a lab built with it is not a production PKI.

## Build from source

With the [.NET 10 SDK](https://dotnet.microsoft.com/download):

```powershell
dotnet build PkiFoundryAdcs.sln -c Release
dotnet run --project tests/PkiFoundryAdcs.Domain.Tests -c Release --no-build
dotnet run --project src/PkiFoundryAdcs.Desktop -c Release
```

The solution has no NuGet dependencies. See [docs/development.md](docs/development.md) for the tests, the UI check, and the layout.

## Documentation

- [Architecture](docs/architecture.md) and [threat model](docs/threat-model.md)
- [CA keys and lifetimes](docs/hardened-ca-keys.md) and [what has been tested](docs/hardened-validation.md)
- [Lab build scripts](build/lab/README.md), in the order they run
- [Design decisions (ADRs)](docs/adr/README.md)
- [Development](docs/development.md) and [releasing](docs/releasing.md)
- [Changelog](CHANGELOG.md)

Recommendations cite the Patience0 field guide `microsoft-enterprise-pki-rsa` by chapter and anchor. The guide is not needed to build or run the app.

## Support

Questions, bug reports, and suggestions are welcome in [Issues](https://github.com/patience0io/pkifoundry-adcs/issues). The project is maintained on a best-effort basis, and support is not guaranteed. Please report security problems privately, as described in [SECURITY.md](SECURITY.md). Contributions are welcome; see [CONTRIBUTING.md](CONTRIBUTING.md).

## License

PKI Foundry for AD CS is free and open source under the [Microsoft Public License (Ms-PL)](LICENSE), including for commercial use. It is provided as-is, without warranty. Copyright Patience0 LLC; see [NOTICE.md](NOTICE.md). The license does not cover the project's names or icon; see [TRADEMARKS.md](TRADEMARKS.md).
