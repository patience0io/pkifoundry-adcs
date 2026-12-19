# ADR 012: The five lab exercises are choices, and they stay lab exercises

Status: Accepted. Amends ADR 011 (the lab designer).

ADR 011 kept CA backup and recovery, NDES/SCEP, and CEP/CES as planned, because a capability is offered only once a script can build it. Version 0.6.0 adds those three, plus a small Tier 0 hardening step and AD CS role separation. Each is a yes/no answer in the lab designer. Policy 3-tier, multi-issuer, certificate lifecycle exercises, and a dedicated DNS server build stay planned.

Decisions:

- **These are lab exercises.** The scripts are static files the engineer reviews and runs. Foundry does not run them, and it does not contact a CA or Active Directory. The Tier 0 hardening script creates one Group Policy. It does not import Microsoft's GPO backups and it does not call the Active Directory Tier Model module; that module stays outside this repository as reference material. The CA backup script restores onto the same lab CA and says so. It is not a production disaster-recovery procedure.
- **A new Hardened lab recommends three of them:** Tier 0 hardening, AD CS role separation, and the CA backup drill. NDES and CEP/CES add a server each, so no architecture recommends them. They stay off until chosen.
- **A saved lab does not gain them on open.** A lab that already has `lab-designer-choices` is not migrated onto the new answers. An answer that was never recorded stays off, and the designer does not describe that as a choice the person declined.
- **What each script refuses.** Tier 0 hardening leaves the Tier 0 admin in Domain Admins and Enterprise Admins, and it does not add a second or third tier. Role separation does not remove Domain Admins from CA administrator, so the account that installed the CA is not locked out. NDES does not install a third-party policy module. CEP/CES is Kerberos inside the forest: no key-based renewal on a custom port, and no cross-forest enrollment. None of the scripts store a password or change the firewall. HTTP 80 for MSCEP and TCP 443 for CEP/CES are recorded only.

Consequences: turning Tier 0 hardening on requires the Tier 0 baseline, the same way OCSP requires CRLs. NDES and CEP/CES require an enterprise CA, and each adds its server to the inventory only while it is on. Changing one of these answers reopens the design, and adding or removing NDES or CEP/CES also reopens the VM and readiness steps.
