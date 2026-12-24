# Lab VMs on Hyper-V

`New-LabHyperVVms.ps1` creates the VMs in a lab design's inventory on a Hyper-V host. It is a build script: it changes the host. PKI Foundry for AD CS shows the command for your design on the **VMs** step. That step appears only when the design answers "Hyper-V script" to "How do you plan to build the VMs?".

## Guided build

On **Create the VMs**, save the host settings once, then confirm the inventory's names and addresses (a built VM keeps its name, so rename first). Host settings: create the internal switch `PKI-LabNet` or use a switch the host already has, the server and Windows 11 template paths, the VM folder, and memory and processors. PKI Foundry for AD CS checks the paths' form and says whether this computer has them, which helps when PKI Foundry for AD CS runs on the host. Then **Build** on a server's row opens a three-page guide for that one VM:

1. **Prepare the host.** A read-only check, pasted as one block with the values it checks as variables at the top, that prints one table with OK or STOP for an administrator session, the Hyper-V module, the template (and whether it is read-only), the switch, the folder, and whether the VM or its disk exists. If it says STOP, stop there, or mark the VM built if you made it before; one paste that creates C:\PkiFoundry and writes this script there; and, optionally, marking the template read-only.
2. **Create the VM.** This script with `-VmName` set to that one VM and `-Start`. It asks you to type CONFIRM.
3. **Set it up.** `vmconnect` to finish Windows setup, then the name-and-address lines inside the VM.

The last page marks the VM built. A built VM keeps its name; **Not built** clears the mark. Build VMs in the order you need them, and collect each one's readiness as soon as it is built. The whole-design line and every address row stay under **Manual steps**.

## What you need

- A Hyper-V host, and an elevated Windows PowerShell 5.1 session on it.
- For each group of machines, a sysprepped (generalized) template VHDX or a Windows ISO. The groups are the servers (Server Core or Desktop Experience, to match the design), a Desktop Experience jump server among Server Core servers, and a Windows 11 test client. Create the VMs shows one row per group with a **VM template** / **ISO** choice.
- Templates are preferred: a lab built from them is quick to repeat, and an ML-DSA lab patches the template once with `Update-LabTemplate.ps1` instead of every VM.
- A virtual switch for the lab network, or `-CreateInternalSwitch` to create one. PKI Foundry for AD CS's command creates the internal switch `PKI-LabNet`.

## ML-DSA: patch the template first

ML-DSA needs Windows Server 2025 with the 2026-05 cumulative update (KB5087539, build 26100.32860) or later, and the offline root never sees Windows Update. `Update-LabTemplate.ps1` adds the update to the template VHDX offline, so every VM built on it starts with the update. Run it before the first VM. A VM that shares the template breaks if the template changes, so the script refuses a template that a VM shares. VMs with their own disk do not stop it, and do not get the update from it.

1. Download the Windows Server 2025 (24H2) x64 update from the [Microsoft Update Catalog](https://www.catalog.update.microsoft.com/Search.aspx?q=KB5087539) into `C:\PkiFoundry\Updates` on the host. If the Catalog lists a checkpoint update with it, download that into the same folder.
2. Run, elevated:

   ```powershell
   Set-Location C:\PkiFoundry
   .\Update-LabTemplate.ps1 -Lab -TemplateVhdx D:\Hyper-V\Templates\WS2025-Desktop.vhdx
   ```

It mounts the template, runs `dism /Image:<volume> /Add-Package /PackagePath:C:\PkiFoundry\Updates`, prints the cumulative update build before and after, and dismounts it. It asks you to type the template's file name first. It refuses a template that is read-only (it prints how to clear the flag), mounted, a VM's own disk, a VM's parent disk, or not GPT. Make the template read-only again afterwards. It does not download anything.

No template yet? The Windows Server 2025 evaluation is on the [Microsoft Evaluation Center](https://www.microsoft.com/evalcenter/download-windows-server-2025). This script creates Generation 2 VMs, so the template must be a GPT VHDX, sysprepped. A template built from the ISO works.

For VMs already built on an unpatched template, install the update inside each one: copy the `.msu` files into `C:\PkiFoundry\Updates` and run `Add-WindowsPackage -Online -PackagePath C:\PkiFoundry\Updates -NoRestart`, then restart. The Root CA guide carries them to the offline root on the transfer disk.

## Choosing the disk type

By default each VM gets its **own disk**: the script copies the template to a new dynamic VHDX with `Convert-VHD`, then checks that the copy is dynamic, has no parent and is writable. The VM does not need the template afterwards. Each copy needs the template's size in free space and takes time.

A name in `-DifferencingVmName` gets a **differencing disk** instead. It stores only its changes and reads the rest from the template. Keep the template read-only and in place: every VM that shares it breaks if it changes, moves or is deleted. The design's space-saving choice writes this parameter. It leaves out CAs in a Hardened lab.

The script checks the free space on the `-VmRoot` volume before it creates anything. It counts what the VMs need to start with. The disks grow as you use them.

If a VM that shares the template is running, Hyper-V may refuse to copy the template. Shut that VM down first.

## Installing from an ISO

`-IsoPath` replaces `-TemplateVhdx`; give one or the other, not both. Each VM then gets a new, empty dynamic disk (`-OsDiskSizeBytes`, 60 GB by default) and a DVD drive with the ISO, and boots from it. Open the console with `vmconnect`, press a key to boot from the DVD, and install Windows. The name-and-address lines run after setup, as with a template.

```powershell
.\New-LabHyperVVms.ps1 -Lab -IsoPath D:\ISO\WindowsServer2025.iso -VmName LAB-DC01 -SwitchName PKI-LabNet -VmRoot D:\Hyper-V\PkiFoundry -Start
```

An ISO VM starts unpatched. For ML-DSA, install the 2026-05 cumulative update (KB5087539) or later in every VM before its CA is installed. The offline root gets it on the transfer disk.

## The lab network

The servers share one internal network. The design's address space (10.10.10.0/24 unless you choose another) gives each online server a fixed address: .10 for the domain controller, .11 for a DNS server, .20 to .22 for the CAs, .30 and .31 for the PKI web server and Online Responder, .40 for a member server, and .50 for a client. The host takes .1 through `-HostAddress`, so you can reach the VMs from it.

Offline CAs are listed in `-DisconnectedVmName`: they have no network adapter, and guest services are on so `Copy-VMFile` can move files in. The guides move files to and from them on a transfer disk (`PKI-Transfer.vhdx` beside the VM folders, labeled `PKITRANSFER`), a USB drive, or copy and paste, as the design chose. The host attaches the disk to one VM's SCSI controller at a time; inside the VM, it is brought online, read or written, and taken offline before the host detaches it.

When the design asks for a second adapter, `-UplinkSwitchName` and `-UplinkVmName` add one named `Uplink`, for example on the Default Switch for internet access through the host. The domain controller and DNS server never get one, because a DNS server with two adapters registers both addresses.

## What it does

It creates the internal switch with `-CreateInternalSwitch` if it is not there, and gives the host `-HostAddress` on it. Then, for each name in `-VmName`, it:

1. copies the template to a new disk under `-VmRoot\<name>`, or creates a differencing disk for a name in `-DifferencingVmName`, or with `-IsoPath`, an empty disk and a DVD drive with the ISO;
2. creates a generation 2 VM with a named `Lab` adapter on the switch for online guests, or removes and checks for the absence of network adapters for offline guests.
3. adds the `Uplink` adapter for VMs in `-UplinkVmName`;
4. sets the processor count and turns off automatic checkpoints;
5. adds a virtual TPM to the machines in `-TpmVmName`, or to every VM on the command with `-EnableTpm`. Check the list against the selected CA devices and Windows 11 requirements.
6. starts the VM with `-Start`.

It asks you to type CONFIRM before it creates anything.

For a Hardened vTPM lab, run [host readiness](../../../discovery/lab-server-readiness/README.md) on the Hyper-V host and collect a separate readiness file inside each guest. A configured vTPM alone cannot establish that a CA key is present or supported.

## After Windows setup

Create the VMs shows one line per VM to run in its console. It finds the adapter named `Lab`, sets the fixed address and the lab DNS server, names the computer, and restarts it. Do this before the readiness step: the readiness import compares each server's name, address, and DNS server with the inventory.

## What it does not do

It does not install roles, join a domain, set an address inside a VM, or name the guest computer. It does not change or delete an existing VM, disk, or switch, apart from adding `-HostAddress` to the host's adapter on an internal switch. It does not download anything. Keep the template read-only. Every VM disk depends on it.

An offline VM, such as an offline root CA, built on its own needs no switch. Leave out `-SwitchName`, and the script creates every VM without a network adapter; it refuses `-CreateInternalSwitch` and `-HostAddress` without a switch.
