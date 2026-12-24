# ADR 030: Outbound Host Firewall Allowlisting & Configurable PKI Alert Delivery

- **Status:** Accepted (v0.28.0)
- **Context:** Hardened Tier 0 PKI environments need egress containment (default-deny outbound with explicit peer allowlists) as well as flexible alert delivery architectures that do not force online Issuing CAs to hold OAuth2 secrets or direct outbound Internet access.

## 1. Outbound Host Firewall Hardening (`deny-inbound-outbound`)

Previously, `lab-firewall` supported `role-defaults` and `deny-inbound` (inbound blocked by default, outbound allowed). Hardened 2-tier now defaults to `deny-inbound-outbound`:

- `Set-LabNetworkPorts.ps1` supports an optional 6th field on `-FirewallPolicy` (`policy|group|link|computers|inboundPorts|outboundPorts`) as well as `-OutboundFirewallPort` + `-BlockOutbound` for workgroup machines.
- When the 6th field is present, the generated role GPO sets `DefaultOutboundAction = 1` (Block) on Domain, Private, and Public profiles and writes explicit `Dir=Out` allowlist rules scoped by destination IP (`RA4=<peerIP>|RPort=<port>`) derived directly from `LabInventory`:
  - **Domain-joined roles:** AD/DNS/Kerberos/LDAP/SMB/RPC strictly to lab Domain Controller IP(s).
  - **Issuing CAs (`PKI - Firewall Certification Authority`):** DC IP(s), `PKIWEB` IP(s) (`TCP:445`, `TCP:80`), `OCSP` IP(s) (`TCP:80`), `HSM01` (`TCP:3001` when HSM simulator is enabled), and `SMTP01` (`TCP:25` only in `private-smtp` / `smtp2graph`). Under `pull-pkijmp`, Issuing CAs receive **zero** outbound alerting rules.
  - **Tier 0 Jump Server (`PKI - Firewall Tier 0 Jump Server`):** DC IP(s), Tier 0 management ports (`3389`, `5985`, `5986`, `135`, `445`) to Tier 0 peers, CA RPC ports, HTTP 80 to `PKIWEB`/`OCSP`, and `TCP:25` to `SMTP01` when `pull-pkijmp` is enabled. `PKIJMP01` **never** receives direct outbound HTTPS 443.
  - **SMTP Relay (`PKI - Firewall SMTP Relay`):** DC IP(s), plus outbound `TCP:443` **only** when `smtp2graph` is selected.
  - **Offline Root & Policy CAs:** Strictly air-gapped with no virtual network adapter in every mode.

## 2. Configurable PKI Alert Delivery Architectures (`lab-pki-alert-delivery`)

| Architecture | Where Monitor Runs | Egress Boundary | Auth / Credentials | Tradeoffs & Tier 0 Impact |
| :--- | :--- | :--- | :--- | :--- |
| **1. Pull-Based Monitoring (`pull-pkijmp`, Default)** | Tier 0 `PKIJMP01` (no extra `SMTP01` VM) | `PKIJMP01` queries CAs over read-only RPC/HTTP; logs locally (`-LocalOnly` -> `pki-alerts.log` + Application Event Log) or forwards to an existing internal SMTP relay / Graph / SIEM | Read-only CA Auditor / monitoring context on `PKIJMP01`; zero credentials or alert scripts on CAs | Eliminates an extra lab VM and removes alert scripts + outbound SMTP rules from every Issuing CA. **Tier 0 egress disclaimer:** prefer routing alerts internally over a controlled network path rather than opening direct outbound Internet access on `PKIJMP01`. |
| **2. Lab Private SMTP Relay (`private-smtp`)** | Online Issuing CAs | Adds `SMTP01` VM (TCP 25, IP-allowlisted; zero Internet egress in lab) | Source-IP allowlist (Firewall + socket accept loop); no secrets on CAs | Strong Tier 0 isolation with an isolated capture server. In production, point to a hardened corporate SMTP relay with TLS/auth. |
| **3. SMTP2Graph Relay (`smtp2graph`)** | Online Issuing CAs | Adds `SMTP01` VM translating internal TCP 25 -> HTTPS 443 to Microsoft Graph | Entra ID App (`Mail.Send`, scoped via Exchange Online RBAC for Applications to 1 mailbox); secret encrypted via Windows DPAPI on `SMTP01` only | Centralizes OAuth2 credentials and Internet egress outside Tier 0 CA and jump hosts. Optional third-party integration attributed to [SMTP2Graph](https://github.com/SMTP2Graph/SMTP2Graph); Foundry never downloads third-party binaries. |
| **4. Direct Delivery (`direct-delivery`)** | Online Issuing CAs | Direct outbound TCP 587 (STARTTLS) / HTTPS 443 from every Issuing CA | DPAPI-encrypted `Export-Clixml` per CA (never embedded in scripts) | Simplest single-hop setup, but breaks strict Tier 0 network isolation and spreads mail credentials across CA hosts. Surfaced with an explicit warning in `Design a lab`, Readiness, and scripts. |

## 3. Legacy & Unsupported Configurations

- **IIS 6.0 SMTP Server (`SMTP-Server` feature):** Deprecated by Microsoft and **removed in Windows Server 2025**. It lacks modern OAuth2 / TLS 1.3 authentication and expands the Windows Server attack surface. PKI Foundry documents it only as an educational/legacy reference and deploys either a zero-dependency private capture relay (`New-LabSmtpRelay.ps1`) or the optional `SMTP2Graph` boundary (`New-LabSmtp2GraphRelay.ps1`) instead.
- **Plaintext credentials in scripts:** Prohibited across all delivery architectures. Both `New-LabPkiAlerting.ps1 -Mode DirectSmtp` and `New-LabSmtp2GraphRelay.ps1` use Windows DPAPI (`Export-Clixml` / `ConvertFrom-SecureString`) captured interactively at runtime.
- **Offline Root / Policy CAs:** Never receive alert scripts, credentials, or network adapters. Root CRL expiration is monitored passively from published CRLs on online Issuing CAs or HTTP CDP endpoints.
