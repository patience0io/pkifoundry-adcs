# Lab VMs on Hyper-V

`New-LabHyperVVms.ps1` creates the VMs in a lab design's inventory on a Hyper-V host. It is a build script: it changes the host. PKI Foundry for AD CS shows the command for your design on the **VMs** step. That step appears only when the design answers "Hyper-V script" to "How do you plan to build the VMs?".

## Guided build

On the VMs step, save the host settings once, then confirm the inventory's names and addresses (a built VM keeps its name, so rename first). Host settings: create the internal switch `P0-LabNet` or use a switch the host already has, the server and Windows 11 template paths, the VM folder, and memory and processors. PKI Foundry for AD CS checks the paths' form and says whether this computer has them, which helps when PKI Foundry for AD CS runs on the host. Then **Build** on a server's row opens a three-page guide for that one VM:

1. **Prepare the host.** A read-only check, pasted as one block with the values it checks as variables at the top, that prints one table with OK or STOP for an administrator session, the Hyper-V module, the template (and whether it is read-only), the switch, the folder, and whether the VM or its disk exists. If it says STOP, stop there, or mark the VM built if you made it before; one paste that creates C:\PkiFoundry and writes this script there; and, optionally, marking the template read-only.
2. **Create the VM.** This script with `-VmName` set to that one VM and `-Start`. It asks you to type 1.
3. **Set it up.** `vmconnect` to finish Windows setup, then the name-and-address lines inside the VM.

The last page marks the VM built. A built VM keeps its name; **Not built** clears the mark. Build VMs in the order you need them, and collect each one's readiness as soon as it is built. The whole-design line and every address row stay under **Manual steps**.

## What you need

- A Hyper-V host, and an elevated Windows PowerShell 5.1 session on it.
- A sysprepped (generalized) template VHDX for the servers. Use Server Core or Desktop Experience to match the design. For a Windows 11 test client, a second template.
- A virtual switch for the lab network, or `-CreateInternalSwitch` to create one. PKI Foundry for AD CS's command creates the internal switch `P0-LabNet`.

## ML-DSA: patch the template first

ML-DSA needs Windows Server 2025 with the 2026-05 cumulative update (KB5087539, build 26100.32860) or later, and the offline root never sees Windows Update. `Update-LabTemplate.ps1` adds the update to the template VHDX offline, so every VM built on it starts with the update. Run it before the first VM: a VM's differencing disk breaks if its template changes, so the script refuses a template that a VM is built on.

1. Download the Windows Server 2025 (24H2) x64 update from the [Microsoft Update Catalog](https://www.catalog.update.microsoft.com/Search.aspx?q=KB5087539) into `C:\PkiFoundry\Updates` on the host. If the Catalog lists a checkpoint update with it, download that into the same folder.
2. Run, elevated:

   ```powershell
   Set-Location C:\PkiFoundry
   .\Update-LabTemplate.ps1 -Lab -TemplateVhdx D:\Hyper-V\Templates\WS2025-Desktop.vhdx
   ```

It mounts the template, runs `dism /Image:<volume> /Add-Package /PackagePath:C:\PkiFoundry\Updates`, prints the cumulative update build before and after, and dismounts it. It asks you to type the template's file name first. It refuses a template that is read-only (it prints how to clear the flag), mounted, a VM's own disk, a VM's parent disk, or not GPT. Make the template read-only again afterwards. It does not download anything.

No template yet? The Windows Server 2025 evaluation is on the [Microsoft Evaluation Center](https://www.microsoft.com/evalcenter/download-windows-server-2025). This script creates Generation 2 VMs, so the template must be a GPT VHDX, sysprepped. A template built from the ISO works.

For VMs already built on an unpatched template, install the update inside each one: copy the `.msu` files into `C:\PkiFoundry\Updates` and run `Add-WindowsPackage -Online -PackagePath C:\PkiFoundry\Updates -NoRestart`, then restart. The Root CA guide carries them to the offline root on the transfer disk.

## The lab network

The servers share one internal network. The design's address space (10.10.10.0/24 unless you choose another) gives each online server a fixed address: .10 for the domain controller, .11 for a DNS server, .20 to .22 for the CAs, .30 and .31 for the PKI web server and Online Responder, .40 for a member server, and .50 for a client. The host takes .1 through `-HostAddress`, so you can reach the VMs from it.

Offline CAs are listed in `-DisconnectedVmName`: their adapter is not connected, and guest services are on so `Copy-VMFile` can move files in. The guides move files to and from them on a transfer disk (`P0-Transfer.vhdx` beside the VM folders, labeled `P0TRANSFER`), a USB drive, or copy and paste, as the design chose. The host attaches the disk to one VM's SCSI controller at a time; inside the VM, it is brought online, read or written, and taken offline before the host detaches it.

When the design asks for a second adapter, `-UplinkSwitchName` and `-UplinkVmName` add one named `Uplink`, for example on the Default Switch for internet access through the host. The domain controller and DNS server never get one, because a DNS server with two adapters registers both addresses.

## What it does

It creates the internal switch with `-CreateInternalSwitch` if it is not there, and gives the host `-HostAddress` on it. Then, for each name in `-VmName`, it:

1. creates a differencing disk from the template under `-VmRoot\<name>`;
2. creates a generation 2 VM whose adapter, named `Lab`, is on the switch (or not connected), with device naming on;
3. adds the `Uplink` adapter for VMs in `-UplinkVmName`;
4. sets the processor count and turns off automatic checkpoints;
5. adds a virtual TPM with `-EnableTpm`, which Windows 11 needs;
6. starts the VM with `-Start`.

It asks you to type the number of VMs before it creates anything.

## After Windows setup

The VMs step shows one line per VM to run in its console. It finds the adapter named `Lab`, sets the fixed address and the lab DNS server, names the computer, and restarts it. Do this before the readiness step: the readiness import compares each server's name, address, and DNS server with the inventory.

## What it does not do

It does not install roles, join a domain, set an address inside a VM, or name the guest computer. It does not change or delete an existing VM, disk, or switch, apart from adding `-HostAddress` to the host's adapter on an internal switch. It does not download anything. Keep the template read-only. Every VM disk depends on it.

An offline VM, such as an offline root CA, built on its own needs no switch. Leave out `-SwitchName`, and the script creates every VM unconnected; it refuses `-CreateInternalSwitch` and `-HostAddress` without a switch.
