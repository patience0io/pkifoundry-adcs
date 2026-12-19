# Directory check

`Get-LabDirectoryCheck.ps1` reads the new lab forest and writes `discovery.lab-directory-check.v1`. It compares the live domain name, the DNS role, and whether this computer is a domain controller with `lab-directory.target.json`. PKI Foundry for AD CS does not run it.

When the target selected `tier0-baseline`, the file also says whether `OU=Tier0,OU=Admin` and the named admin account exist. When that option was not selected, those two results are null. They are not failures.

```powershell
New-Item -ItemType Directory -Force -Path D:\PkiFoundry | Out-Null; Set-Location D:\PkiFoundry
.\Get-LabDirectoryCheck.ps1 -Lab -TargetPath D:\PkiFoundry\lab-directory.target.json -OutputPath D:\PkiFoundry\directory-check.json
```

Import the JSON on the directory check step: paste it (over Remote Desktop, `Get-Content D:\PkiFoundry\directory-check.json -Raw | Set-Clipboard` on the domain controller) or choose the file. Importing does not record the step. Record step needs an imported check for the current target, with the domain name, DNS, and domain controller checks all passing. If the target changed after the check ran, run the check again.

`status` describes collection only. A check that reads false still has status `ok`. PKI Foundry for AD CS decides pass or fail when you import the file. A missing Tier 0 OU or account is a note, not a blocker, because the Tier 0 baseline is optional.
