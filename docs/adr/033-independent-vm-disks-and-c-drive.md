# ADR 033: Independent VM disks and the C: working folder

**Accepted for v0.28.0.** Replaces the data disk decision in [ADR 024](024-working-directory-and-data-drive.md). Updates the working folder in [ADR 026](026-pki-foundry-for-ad-cs.md) and the cloning decision in [ADR 028](028-deployment-targets.md).

Until 0.28.0 every VM built from a template depended on it. A Hyper-V VM was a differencing disk. A VMware server without a vTPM was a linked clone. Changing, moving or deleting the template broke every VM in the lab, and a template could not be patched after its first VM. New Hyper-V labs also got a second disk, and their commands used D:, while labs on every other host used C:.

## Decisions

- **A VM gets its own disk by default.** `lab-vm-disks` is `independent` for a new lab on Hyper-V or VMware. Hyper-V copies the template with `Convert-VHD` to a new dynamic disk. Before attaching it, the script checks that the copy is dynamic, has no parent and is writable. VMware makes a full clone. This takes more space and time, and nothing depends on the template afterwards.
- **Sharing is a choice, `space-saving`.** The scripts share only for VMs named in `-DifferencingVmName` or `-LinkedVmName`. A line without those names makes independent disks, so a mistake costs space, not a VM.
- **Some machines never share.** A CA in a Hardened lab does not, so its keys and state do not sit on a disk that other VMs depend on. A VMware server with a vTPM cannot, because Workstation encrypts it and its template is not encrypted. A machine installed from an ISO has no template. The designer names the machines that are left out and says why.
- **The scripts check free space before they create anything.** They count the template's size for each copy, 15 GB for each ISO install, and 1 GB for each VM to start. If the free space cannot be read, they warn and continue. The disks still grow later, so this is not a capacity plan.
- **A built machine records its disk.** `machineBuilds[].disk` is `own` or `shared`. It is absent when Foundry does not know: the record is older, or the VM was there already. Absent counts as shared, so the offline template update stays hidden while a VM might depend on the template. Foundry also records when a template was patched. A VM built before then does not count as updated.
- **New labs use `C:\PkiFoundry` on every host.** Foundry no longer offers the D: data disk. First-boot and readiness commands create the folder. Anyone with a second volume can still set another folder.
- **Labs in progress stay as they are.** A lab with a recorded step, a built machine or saved host settings keeps its folder, its data disk and shared disks. A Hyper-V lab that has the data disk still shows the setting. A lab that uses D: without a Foundry data disk asks once whether to use C: or keep D:. Foundry does not move files or convert disks.

## Consequences

- A lab needs more space on the host. The two cards in the designer show both totals. They are estimates based on typical image sizes.
- An older version of the app cannot open a lab saved by this one, because the project file has a new field and the reader rejects unknown fields.
- `Convert-VHD` documents neither a read-only source nor a source that other disks use. The script clears the read-only flag on the copy, never on the template, and stops with advice if the copy fails.

## Not validated

No part of this has run on a real Hyper-V or VMware Workstation host. `VmDisks.Tests.ps1` runs both scripts with stand-ins for Hyper-V, `vmrun` and free space. The host checks still to do are in [what has been tested](../hardened-validation.md#hosts-and-scripts).
