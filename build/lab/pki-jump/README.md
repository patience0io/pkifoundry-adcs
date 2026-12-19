# Tier 0 PKI Management Jump Server

`New-LabPkiJumpServer.ps1` prepares a dedicated **Windows Server Desktop Experience** Tier 0 jump/bastion server (`LAB-PKIJMP01` or `<PREFIX>-PKIJMP01`) with the GUI and RSAT tools needed to administer hardened Server Core Tier 0 PKI servers:

- `pkiview.msc` (Enterprise PKI health: CDP, AIA, OCSP, expiration)
- `certsrv.msc` (Certification Authority MMC)
- `certtmpl.msc` (Certificate Templates MMC)
- `dsa.msc`, `gpmc.msc`, `dnsmgmt.msc`, and `RSAT-AD-PowerShell`

When combined with `Set-LabNetworkPorts.ps1` (deny-inbound posture), inbound RDP (`TCP 3389`), WinRM/WSMan (`TCP 5985`, `TCP 5986`), and remote MMC/RSAT ports on online Tier 0 PKI infrastructure are source-restricted to the jump server's IP address. Offline Root and Policy CAs remain strictly disconnected (no network adapter; console only).
