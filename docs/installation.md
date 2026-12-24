# Installing and updating PKI Foundry for AD CS

Choose the signed Windows x64 installer for routine use or the portable ZIP for a folder you manage yourself. [Verify both downloads](releasing.md#checking-a-download) before bringing them into an isolated network. The target needs no runtime download or updater. On an offline host, confirm the signing and timestamp chains are already trusted by Windows. Foundry uses cached trust data without online revocation checks. If verification fails, check trust on that machine and obtain a verified copy before continuing.

## Installation scope

| Choice | Location | Windows integration |
|---|---|---|
| Current user | `%LOCALAPPDATA%\Programs\Patience0\PkiFoundryAdcs\<version>` | User Start menu, optional desktop icon, Installed Apps |
| All users | `%ProgramFiles%\Patience0\PkiFoundryAdcs\<version>` | Shared shortcuts and Installed Apps, elevation during setup |
| Portable | Fresh folder chosen at extraction | No shortcuts, managed upgrades or uninstaller |

Foundry runs as the user. For witnessed deployments, prefer Program Files and restrict who can change application files. Neither distribution installs AD CS, runs lab scripts, creates scheduled tasks or checks for updates. Portable refers to the binaries. Labs still use `%LOCALAPPDATA%\Patience0\PkiFoundryAdcs\labs` or the absolute path specified by `FOUNDRY_LABS_DIR`.

## Repair, remove or change scope

Close Foundry and double-click Setup for the installed version. Setup reuses the registered scope. Choose **Repair** to restore application files and shortcuts, **Uninstall** to open the uninstaller for that copy, or **Cancel** to leave it alone. Removal includes the retained version. Labs and settings stay in place. Windows Installed Apps also supports removal.

Run Setup normally for a current-user copy. If you used **Run as administrator**, reopen it without elevation. For an all-users copy, allow Setup to request elevation. Setup checks the current Windows account and the machine, so supplying credentials for another administrator can change which user installation it sees. It does not search other profiles.

To change scope, uninstall the existing copy first and then run Setup again. Setup stops if the requested scope would create a second copy alongside a detected installation. Portable folders are independent.

## Upgrades and rollback

Back up the entire lab folder including scripts, observations, reports and ceremony evidence. Run the newer Setup in the same scope. The Start shortcut targets the newest install. Keep the previous release for rollback or clear the retention task to remove it. An older Setup refuses to replace a newer managed installation. To remove a retained release later, rerun the current installer, choose **Repair** and clear **Keep the previous version for rollback**. This option only appears during an upgrade or when there is a retained release.

Select the version in the footer. Close the open lab before launching another release. This checks the other release's Foundry executable and libraries for a trusted publisher and matching version. The previous release can open older labs but cannot edit labs written by a newer release. A portable installation made before this feature cannot be automatically retained. Keep that folder if needed.

New labs record their creator and last writer. Earlier labs keep an unknown creator. Before replacing an older lab JSON on first save, Foundry preserves the old file as `project.json.before-<version>-<id>.bak` next to it. An unsupported schema is rejected. For rollback, restore a complete pre-upgrade folder to a separate location and open its project file with the compatible release. The automatic JSON backup does not include external artifacts. Keep it protected like the lab itself. Avoid sharing a live lab between running instances.

## Silent setup

Run from a deployment tool that waits for process exit. Use `/CURRENTUSER` as the unelevated target user or `/ALLUSERS` from an elevated context. A silent rerun of the same version repairs it. A scope conflict returns a nonzero exit code. Use `/TASKS="retain,desktopicon"` to include a desktop icon and keep an available prior version or `/TASKS=""` to opt out of both tasks.

~~~powershell
$setup = '.\PkiFoundryAdcs-0.28.0-Setup.exe'
$p = Start-Process $setup -ArgumentList '/CURRENTUSER /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG' -PassThru -Wait
if ($p.ExitCode) { throw "Setup returned $($p.ExitCode)" }
~~~

For silent removal use the registered uninstaller in the chosen scope with `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART`.

## Build and test

Use PowerShell 7 on Windows with the .NET 10 SDK. The compiler fetch checks the official Inno Setup 6.7.4 SHA-256 and Windows signature, then extracts a portable compiler into ignored build output. Packaging uses the Microsoft runtime packs from NuGet. Ordinary application builds do not require Inno Setup. Use a fresh output folder per run.

~~~powershell
./installer/Get-Compiler.ps1
$out = Join-Path $PWD "out/local-$([guid]::NewGuid().ToString('N'))"
foreach ($phase in 'Stage','Publish','Collect') { ./installer/Publish.ps1 $phase -Output $out }
./installer/Compile.ps1 -Output $out
./installer/Test-Install.ps1 -Output $out
./installer/Package.ps1 -Output $out
~~~

These local outputs are unsigned development builds. Use the public release workflow for signing. The isolated smoke test uses a unique output directory without shortcuts, registration, elevation or automatic app launch. It installs the real payload, checks three tamper cases, simulates subsequent versions with small fixtures, verifies retention and removal, and leaves logs and test files in the output directory.

## Release validation

- On clean Windows 10 and 11 x64 VMs without a shared .NET desktop runtime, test offline install and portable extraction from verified copies. Confirm local trust and unsigned or changed file behavior.
- Verify Setup, the installed uninstaller, both application DLLs, the application EXE and all scripts are signed and timestamped. Verify both attestations. Test `--verify-package` and opening and exporting a script.
- Check current-user and elevated all-users installation, ownership and permissions, shortcut targets, silent deployment, Installed Apps and uninstall. Check upgrade and removal with Foundry open.
- Reopen the same Setup normally after a current-user install. Check Repair, Uninstall and Cancel, including a missing file and no prior version. Repeat after an all-users install. Verify the displayed scope, uninstall confirmation and shortcuts. Test elevation with the same account and with alternate credentials, then both scope overrides. Check for duplicate registrations and folders.
- Use two genuine signed versions to test switching from the footer, version refusal and recovery with a disposable lab. Check the Start shortcut still selects the current release. Check third-install cleanup, repair and retention opt-out.
- Confirm user settings, complete lab folders, evidence and custom lab paths survive. Never use an active ceremony for release tests.
