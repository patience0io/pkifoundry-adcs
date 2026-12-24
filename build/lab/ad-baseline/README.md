# Optional Tier 0 baseline

`New-LabTier0Baseline.ps1` is the first optional AD build-out. It runs only when `lab-directory.target.json` lists `tier0-baseline` and the computer is in the target domain. The forest script does not call it, and the CA steps do not require it. PKI Foundry for AD CS does not run it.

It creates `OU=Admin` / `OU=Tier0` / Accounts, Groups, and Servers if they are missing. It also creates the group `Lab Tier 0 Admins` and the admin account named in the target. The password is typed at the console and is not written to a file.

On this one-domain-controller PKI lab, the account is also added to Domain Admins and Enterprise Admins, so an enterprise CA can be tested later. That is standing privilege for the lab, not a production administration model. The two groups are found by their well-known SIDs (`-512`, `-519`), so the script works on localized domain controllers. Version 1 used English group names. The account password follows the domain password policy. Version 1 set it to never expire.

```powershell
New-Item -ItemType Directory -Force -Path C:\PkiFoundry | Out-Null; Set-Location C:\PkiFoundry
.\New-LabTier0Baseline.ps1 -Lab -TargetPath C:\PkiFoundry\lab-directory.target.json
```
