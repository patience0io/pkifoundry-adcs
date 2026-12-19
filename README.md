# PKI Foundry for AD CS

*Understand first. Build second.*

<p align="center">
  <img src="docs/images/tour.webp" width="900" alt="A short tour of PKI Foundry for AD CS: the start page, the ready-made labs, the lab designer, a guided build step, and an assessment of an existing PKI with its PKI Security Posture score.">
</p>

PKI Foundry for AD CS is a Windows desktop app for learning, designing, and reviewing Microsoft Active Directory Certificate Services (AD CS). It writes the PowerShell and the step-by-step guides; you read every script and run it yourself.

PKI Foundry for AD CS is an independent open-source project by Patience0. It is not affiliated with, sponsored by, or endorsed by Microsoft.

## What you can do with it

- **Design and build a lab.** Start from a ready-made lab (My first certificate authority, Explore post-quantum PKI, Standard Enterprise PKI, Hardened Enterprise PKI) or from what the lab should do, such as smart card logon, server TLS, 802.1X, or code signing. Foundry recommends a CA hierarchy and key family, explains why, and lets you change any of it. Each step gets the commands for your design, a guide, and a read-only check you can import to record the step.
- **Try post-quantum PKI.** Build an ML-DSA hierarchy beside a classical RSA or ECDSA one. ML-DSA in AD CS needs Windows Server 2025 with the 2026-05 cumulative update (KB5087539) or later. It is for experimentation, not production.
- **Review an existing PKI.** Assess walks through a PKI you already run, section by section. You answer from what you know or import the output of read-only collector scripts that you run. Assess never changes your PKI.
- **Keep a record.** Export a lab report, a runbook, ceremony forms, and the scripts with their SHA-256 hashes.

The PKI Security Posture score that Foundry shows is a projection from a design, or a summary of questionnaire answers. It is a way to see gaps, not a certification or an audit.

## Screenshots

<table>
  <tr>
    <td width="50%" valign="top">
      <a href="docs/images/home.png"><img src="docs/images/home.png" alt="Home: saved labs, and four ready-made labs with their tiers, key protection, time, and projected score."></a>
      <br><sub><b>Ready-made labs.</b> Each one says what it teaches, what it builds, how long it takes, and how it scores.</sub>
    </td>
    <td width="50%" valign="top">
      <a href="docs/images/designer.png"><img src="docs/images/designer.png" alt="The lab designer: architecture, cryptography, key protection, hosting, and connectivity choices."></a>
      <br><sub><b>Design a lab.</b> Choose the architecture, algorithms, key protection, hosting, and connectivity. Foundry says where you differ from the recommendation.</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <a href="docs/images/lab-step.png"><img src="docs/images/lab-step.png" alt="A build step for an enterprise issuing CA, with the lab steps grouped by hierarchy and the lab inventory."></a>
      <br><sub><b>Build step by step.</b> Each step explains the idea, follows the work across machines, and gives you the guide and the script to read before you run it.</sub>
    </td>
    <td width="50%" valign="top">
      <a href="docs/images/assess.png"><img src="docs/images/assess.png" alt="Assess an Existing PKI: questions answered from imported collector output, the PKI Security Posture score, its findings, and scores by area."></a>
      <br><sub><b>Review a PKI you already run.</b> Import the output of read-only collector scripts, and Assess answers what it can, scores the PKI by area, and explains each finding.</sub>
    </td>
  </tr>
</table>

## How it keeps you in control

- The app runs locally. It has no network client and opens no listener. It does not contact a CA, a domain controller, or any other service.
- Foundry never runs a script. You copy it, read it, compare its hash, and run it where you choose.
- Scripts under [`discovery/`](discovery) only read. Scripts under [`build/lab/`](build/lab) change a machine, are written for an isolated lab, and require `-Lab`, elevation, and a typed confirmation. They never store a password, download code, or restart the computer.
- Release builds and scripts are Authenticode-signed. The app says when a build is unsigned.

Foundry is a learning and design tool. It is not a production deployment tool, and a lab built with it is not a production PKI.

## Install

Download the latest zip from [Releases](https://github.com/patience0io/pkifoundry-adcs/releases), extract it, and run `PkiFoundryAdcs.exe`. It needs Windows 10 or 11 (x64) and the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).

To check a download before you run it, see [Checking a download](docs/releasing.md#checking-a-download).

Labs are saved as JSON files under `%LOCALAPPDATA%\Patience0\PkiFoundryAdcs\labs`. Set `FOUNDRY_LABS_DIR` to use another folder.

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
- [Lab build scripts](build/lab/README.md), in the order they run
- [Design decisions (ADRs)](docs/adr/)
- [Development](docs/development.md) and [releasing](docs/releasing.md)
- [Changelog](CHANGELOG.md)

Recommendations cite the Patience0 field guide `microsoft-enterprise-pki-rsa` by chapter and anchor. The guide is not needed to build or run the app.

## Support

Questions, bug reports, and suggestions are welcome in [Issues](https://github.com/patience0io/pkifoundry-adcs/issues). The project is maintained on a best-effort basis, and support is not guaranteed. Please report security problems privately, as described in [SECURITY.md](SECURITY.md). Contributions are welcome; see [CONTRIBUTING.md](CONTRIBUTING.md).

## License

PKI Foundry for AD CS is free and open source under the [Microsoft Public License (Ms-PL)](LICENSE), including for commercial use. It is provided as-is, without warranty. Copyright Patience0 LLC; see [NOTICE.md](NOTICE.md). The license does not cover the project's names or icon; see [TRADEMARKS.md](TRADEMARKS.md).
