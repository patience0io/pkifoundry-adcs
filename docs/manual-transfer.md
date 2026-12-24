# Manual transfer

Use **Copy / Paste** when a shared clipboard is available. Use **Manual transfer** when taking files to a console or a separate host. Foundry remembers your choice with the lab. Switching modes in an offline CA or readiness guide can change the handoff steps. Review the guide again from the first page.

## Build a domain controller

1. Open the machine's **Build** guide. Select **Manual transfer** and then **View instructions**. Check the project, platform, machine and date in `00-README.txt`. Use the current guide for the order across machines.
2. Select **Open folder** to see the local package or **Save to USB or folder…** to write a separate revision. Each export uses a new timestamped folder under the phase and guide. A folder ending in `.partial` is incomplete. Leave old packages out of the current deployment.
3. Keep `HOST` on the hypervisor. Copy it locally with its `Support` subfolder. Check the SHA-256 of each file against the original index held on the Foundry computer. Inspect the numbered files, then open Windows PowerShell in the local copy of `HOST`. Follow the account and elevation instructions.
4. Run the template check first. Resolve any stop condition. Run the creation script and review its confirmation prompt. The script checks and stages the matching support file before calling it. Never launch support files as separate guide steps.
5. Finish Windows setup. Copy only the guest folder into that VM. Use the name shown in the VM inventory to identify it before Windows has been renamed. A local staging folder such as `C:\FoundryStage\GUEST-HLAB-DC01` works before the first-boot step creates the lab folder. Open PowerShell there, verify the files and run the guest step. Expect a restart.

A typical VMware package under `artifacts\guide-scripts\02-Provisioning\Build-HLAB-DC01\<revision>` looks like this.

```text
00-README.txt
HOST\01-01-Test-VMwareTemplate.ps1
HOST\02-01-New-HLAB-DC01.ps1
HOST\Support\New-LabVmwareVms.ps1
GUEST-HLAB-DC01\03-01-Set-NetworkAndComputerName.ps1
```

The two numbers identify the guide page and the card on that page. Gaps are normal. Some cards supply a dependency, explain a manual action or show work already completed. In the correct folder, type the first two numbers and press Tab to complete the filename. Keep the same console open during a recorded ceremony.

## Other destinations

- **SOURCE** holds media checks for the computer preparing the installation files.
- **BUILDER** holds actions for disposable reference VMs. Run Sysprep only on the specified reference VM.
- **SERVER** and **OFFLINE** identify the named server or offline CA. **ADMIN** identifies the administrative computer handling an exchange.
- The phase folders organize files. Follow the current journey and guide for dependencies between steps. For parallel CAs check the key family under `05-CertificationAuthorities` as well as the machine name.

## Offline handoffs

Stage the recipient's numbered files and Support folder locally before starting the exchange. When using the same USB drive or transfer VHDX, keep packages outside the volume's `PkiFoundryAdcs` exchange folder. The transfer actions replace that folder's contents and may take the disk offline. Bring the intended transfer volume online before copying if Windows has left it offline. Never run a handoff script from the disk it will detach.

Use one writable volume labeled `PKITRANSFER` with a drive letter. If the guest leaves it offline, identify it by its size and attachment in Disk Management before bringing that disk online. On Server Core, use `Get-Disk`, `Get-Partition` and `Get-Volume` to compare the attachment with the host record. Stop if the identity is uncertain. For Hyper-V USB pass-through use the same Windows account on the host throughout the exchange. The host records the disk number and unique ID under `%LOCALAPPDATA%` for that VM and checks them before moving or detaching the drive.

Follow the index across the host, issuer and root. Move the request, approval script, certificates, CRL or evidence only when the guide asks. Check the request hash against the issuer's independent record when required. Respect preflight decisions, witness requirements, confirmations and operator sign-in changes. A file hash or a completed export does not record a successful deployment.

The receiving runner checks each carried PowerShell helper against the package hash before calling it. If the check fails, return to the original package and repeat the handoff. For subordinate issuance, the root stages a fresh folder with only the issued certificate, the selected root certificate and its CRL.

## Collect evidence during an offline root installation

1. In **Check it**, run **Get-CAKeyEvidence** on the root in the same 64-bit Windows PowerShell console, before closing the transcript. Record the displayed SHA-256 values with the witness. Collection is optional.
2. A standard offline root returns one observation. A Hardened root also returns the completed installation event matching the release, host, CA, certificate and public key. If zero or multiple events match, review the local records. Incomplete attempts stay in separate `.partial` folders. Only a successful collection is eligible for transfer.
3. Close the ceremony record when enabled. Record and sign the transcript hash. Keep the transcript on the root.
4. Run **Export-CeremonyEvidence** on the root and **Receive-CeremonyEvidence** on the host or admin computer. These steps release the disk even if you skipped collection. Compare the returned hashes with the witness record. Without a guided disk exchange, use controlled media to return the selected JSON files.
5. For Hardened, mark the installation and open **Check installed root** to review the event and observation. Continue the separate custody, generation and export reviews. A successful transfer alone gives no verification credit.

After a design or provider change, reopen the guide and use its new package. Older files on external media remain independent of Foundry.
