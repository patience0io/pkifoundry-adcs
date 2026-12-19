# Lab child domain

`New-LabChildDomain.ps1` creates a child domain with DNS under the lab forest root, on a second workgroup lab machine. It is shown when the design has a forest root and a child domain, which is the lab default: LAB-DC01 creates the forest root (such as `corp.local`), and LAB-DC02 creates the child domain the servers join (such as `hq.corp.local`).

That layout shows how PKI spans a forest. Enterprise Admins and the forest-wide Public Key Services container live in the root. The enterprise CA joins the child, and installing it needs an Enterprise Admin from the root.

The names come from `lab-directory.target.json`: `forestRootFqdn` is the root, and `domainFqdn` is the child. PKI Foundry for AD CS writes that file when you record the design.

The script:

- refuses to run without `-Lab`, without elevation, on a domain-joined computer, or when the target names no forest root
- checks that the child is one label under the root
- checks that DNS finds a domain controller for the root
- runs `Test-ADDSDomainInstallation` with the same values and stops if the preflight does not succeed
- asks for a forest root Enterprise Admin with Windows' own prompt, and reads the Directory Services Restore Mode password at the console; neither is written to a file
- does not restart the computer

```powershell
New-Item -ItemType Directory -Force -Path D:\PkiFoundry | Out-Null; Set-Location D:\PkiFoundry
.\New-LabChildDomain.ps1 -Lab -TargetPath D:\PkiFoundry\lab-directory.target.json
```

PKI Foundry for AD CS builds labs only; it has no production journey.
