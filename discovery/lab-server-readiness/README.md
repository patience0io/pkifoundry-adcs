# Server readiness

`Get-LabServerReadiness.ps1` reads one lab computer and writes `discovery.server-readiness.v1` JSON. PKI Foundry for AD CS can copy the script into a lab project. PKI Foundry for AD CS does not run it.

Run it on the machine you are about to change, before the forest script or a CA script. Pass `-IntendedRole`. Version 2 records `domain-controller`, `root-ca`, `enterprise-ca`, `publication`, `policy-ca`, `standalone-ca`, `dns`, `ocsp`, `member`, or `client`. The readiness step shows one command per server in the design's inventory, with the matching role and an output file named for that server, such as `server-readiness-LAB-DC01.json`, and marks which servers are imported.

The file records the host name, DNS name, IPv4 addresses, DNS servers, Windows version, installation type (`Server` or `Server Core`, from version 3), workgroup or domain, installed role names, free space on the system drive, the time zone, and the Windows Time service state. It does not collect passwords, private keys, or certificates. If the computer is already in a domain, that fact is the existing-directory observation. This script does not walk trusts or privileged groups.

```powershell
New-Item -ItemType Directory -Force -Path D:\PkiFoundry | Out-Null; Set-Location D:\PkiFoundry
.\Get-LabServerReadiness.ps1 -IntendedRole domain-controller -OutputPath D:\PkiFoundry\server-readiness-$env:COMPUTERNAME.json
```

On the readiness step, **Collect** on a server's row walks through three pages: put the script on the server (one paste creates D:\PkiFoundry and writes the script), run it (the JSON is then on the clipboard), and import. To import by hand, use the last page: paste it (over Remote Desktop, run `Get-Content <file> -Raw | Set-Clipboard` on the server; the script prints this command) or choose the file. PKI Foundry for AD CS evaluates each file against its role and shows blockers and notes before it is kept, and then on the server's row. For example, a `root-ca` computer that is domain-joined is a blocker, because the root script refuses it. Importing does not record the step. Record step needs at least one imported observation, and none of the observations may have a blocker.
