# ADR 026: The product is PKI Foundry for AD CS

Status: Accepted. Supersedes [ADR 001](001-working-name.md) and the default folders in [ADR 024](024-working-directory-and-data-drive.md). The independence notice and repository model are revised by [ADR 027](027-public-release.md).

The product is one of a family. This tool is PKI Foundry for AD CS. The public repository is `patience0io/pkifoundry-adcs`.

Decisions:

- **Name.** The window, reports, scripts, and living docs say PKI Foundry for AD CS. The executable, assemblies, solution, projects, and namespaces are `PkiFoundryAdcs`. The corner of the window stays Patience0. Copyright stays Patience0 LLC.
- **Working directory.** (Updated by [ADR 033](033-independent-vm-disks-and-c-drive.md): new labs use `C:\PkiFoundry` on every host.) A new Hyper-V lab with a data disk uses `D:\PkiFoundry`. A single-disk, bare metal, or manual lab uses `C:\PkiFoundry`. A saved answer is left alone. A lab with no answer still uses `C:\Temp\P0.PKI`. The template update script looks in the new folders first, then in earlier default folders.
- **App data.** Labs, the page scale, and the first-launch acknowledgment live in `%LOCALAPPDATA%\Patience0\PkiFoundryAdcs`. The first start moves an earlier app folder under `%LOCALAPPDATA%\Patience0` there when the new folder does not exist, and the older `Patience0\PKI\projects` move remains.
- **Independence.** The readme, the welcome header, and the first-launch acknowledgment say the project is not affiliated with, sponsored by, or endorsed by Microsoft Corporation, and that Microsoft, Active Directory, and Active Directory Certificate Services are Microsoft trademarks. The Ms-PL still grants no trademark license. See `TRADEMARKS.md`.
