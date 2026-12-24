# Server readiness

## Module version 6

The JSON envelope remains `discovery.server-readiness.v1`. Existing version 5 reports keep
their provider and TPM facts. New reports distinguish a failed probe from an absent device
or service. A missing version means the registration did not supply a numeric version.
Registration metadata alone cannot establish module validation or access by CertSvc.

Run the optional host check locally on the virtualization host, once per intended guest.
Use a different output file for each assignment.

```powershell
.\Get-LabServerReadiness.ps1 -IntendedRole lab-host -GuestName LAB-ROOTCA01 -OutputPath C:\PkiFoundry\host-root.json
```

For Hardened vTPM labs, expand **Check Hyper-V host** under server readiness.
Save the collector and run the displayed command on the host after VM creation.
Import the resulting files together. The check reports VMMS, Hyper-V module availability,
the named VM's ID, vTPM, Secure Boot, automatic checkpoints and switch attachment.
Unavailable settings remain unknown. Checkpoint and Secure Boot findings are advisory.
Resolve an absent VM, disabled vTPM or attached offline root before preflight.
Host collection is optional unless a host is assigned. It gives no key custody credit.

Foundry stores the host files separately. Run the normal
`root-ca` or `enterprise-ca` check inside each guest. The host check reports service hints
and whether VMware USB arbitration is a candidate. A host with conflicting hypervisor
signals stays unknown. An assignment records operator intent. Neither it nor a Yubico USB
vendor match proves which device is attached to the guest.

The service checks use local service names. Versions with different service names need
manual review. No connector endpoint, registry authentication value, USB serial number or
network probe is used. The guest system UUID helps distinguish replacement VMs. Protect
the report as lab inventory. The domain evaluator takes an explicit observation age limit
and checks the project, host, role, CA configuration and workload selection.

## Server collection

`Get-LabServerReadiness.ps1` reads one lab computer and writes `discovery.server-readiness.v1` JSON. PKI Foundry for AD CS can copy the script into a lab project. PKI Foundry for AD CS does not run it.

Run it on the machine you are about to change, before the forest script or a CA script. Pass `-IntendedRole`. Version 2 records `domain-controller`, `root-ca`, `enterprise-ca`, `publication`, `policy-ca`, `standalone-ca`, `dns`, `ocsp`, `member`, or `client`. The readiness step shows one command per server in the design's inventory, with the matching role and an output file named for that server, such as `server-readiness-LAB-DC01.json`, and marks which servers are imported.

The file records the host name, DNS name, IPv4 addresses, DNS servers, Windows version, installation type (`Server` or `Server Core`, from version 3), workgroup or domain, installed role names, free space on the system drive, the time zone, and the Windows Time service state. From module version 5 it also lists the key providers Windows has registered (each CSP and KSP, read from the registry, because `certutil -csplist` stops at the first provider that fails to load) and, when the Microsoft Platform Crypto Provider is registered, what the TPM holds: the largest RSA key and the ECDSA curves, from `certutil -csptest`, which keeps no key. It asks no other provider anything, so an HSM or smart card is not asked for a PIN. Foundry compares a CA's list with where the design puts its key, and the Key storage step skips a check readiness already made. It does not collect passwords, private keys, or certificates. If the computer is already in a domain, that fact is the existing-directory observation. This script does not walk trusts or privileged groups.

```powershell
New-Item -ItemType Directory -Force -Path C:\PkiFoundry | Out-Null; Set-Location C:\PkiFoundry
.\Get-LabServerReadiness.ps1 -IntendedRole domain-controller -OutputPath C:\PkiFoundry\server-readiness-$env:COMPUTERNAME.json
```

On the readiness step, **Collect** on a server's row walks through three pages: put the script on the server (one paste creates C:\PkiFoundry and writes the script), run it (the JSON is then on the clipboard), and import. To import by hand, use the last page: paste it (over Remote Desktop, run `Get-Content <file> -Raw | Set-Clipboard` on the server; the script prints this command) or choose the file. PKI Foundry for AD CS evaluates each file against its role and shows blockers and notes before it is kept, and then on the server's row. For example, a `root-ca` computer that is domain-joined is a blocker, because the root script refuses it. Importing does not record the step. Record step needs at least one imported observation, and none of the observations may have a blocker.
