# Minimal AD DS and DNS lab

`New-LabDirectory.ps1` creates a new Active Directory forest with DNS on the computer where you run it. It does not install AD CS. PKI Foundry for AD CS shows the script after the directory target is recorded, and it can copy the script into the project. It does not start the script.

The domain name, NetBIOS name, and DNS choice come from `lab-directory.target.json`. Pass that file. Do not pass the names on the command line.

The script:

- refuses to run without `-Lab`, without elevation, or on a computer that is already domain-joined
- warns when an adapter uses DHCP
- runs `Test-ADDSForestInstallation` with the same values and stops if the preflight does not succeed
- reads the Directory Services Restore Mode password at the console and never writes it to a file
- does not restart the computer

```powershell
New-Item -ItemType Directory -Force -Path D:\PkiFoundry | Out-Null; Set-Location D:\PkiFoundry
.\New-LabDirectory.ps1 -Lab -TargetPath D:\PkiFoundry\lab-directory.target.json
```

PKI Foundry for AD CS builds labs only; it has no production journey.
