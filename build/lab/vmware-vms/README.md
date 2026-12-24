# Lab VMs in VMware Workstation Pro

`New-LabVmwareVms.ps1` creates the servers in a lab design's inventory in VMware Workstation Pro on a Windows host. `Set-LabVmwareUsb.ps1` prepares one VM for a USB device, such as a YubiKey, a YubiHSM 2, or a smart card reader. Both are build scripts: they change the host. PKI Foundry for AD CS shows the commands for your design on the **VMs** step. That step appears only when the design's hosting environment is **VMware Workstation Pro**. See [ADR 028](../../../docs/adr/028-deployment-targets.md) for why the scripts do what they do, and what they leave to you.

## Prepare templates in Foundry

In **VMs**, choose **Template** for the server groups you want to clone and save the host settings. Expand **0. Prepare lab environment** and choose **Offline media** or **Temporary Internet** under **Template updates**. Select **Open VMware Workstation template preparation guide**. The guide uses the selected server editions, VMX paths, snapshot names and VMnet. Groups installed directly from ISO, including the Windows 11 client, skip template preparation. An all-ISO plan has no template guide.

Follow **Media**, **VMnet**, **Host**, **Install** and **Patch** for each new reference VM. Use **Generalize** only inside a dedicated reference VM. After [Sysprep](https://learn.microsoft.com/en-us/windows-hardware/manufacture/desktop/sysprep-command-line-options?view=windows-11) shuts it down, take the named **Snapshot** without restarting the parent. Disable shared folders and disconnect installation media before the snapshot. Keep the parent and snapshot intact while clones depend on them.

For existing parents, check **VMnet** and go to **Verify**. Compare the VMX, snapshots and host-only network with the saved settings. Check DHCP in Virtual Network Editor. Reviewing the guide records no successful host check. Build still validates the source and network on the host.

## Create a reference VM in the Custom wizard

Run the wizard once per server edition listed on **Host**. The **Virtual machine name** comes from the saved VMX filename without its extension. Enter the containing folder in **Location**. For example, these settings use a separate folder per edition.

| Saved template VMX | Virtual machine name | Location |
| --- | --- | --- |
| `D:\VMware\TMP-WS2025-Core\WS2025-Core.vmx` | WS2025-Core | `D:\VMware\TMP-WS2025-Core` |
| `D:\VMware\TMP-WS2025-Desktop\WS2025-Desktop.vmx` | WS2025-Desktop | `D:\VMware\TMP-WS2025-Desktop` |

Choose your actual VMX paths under **Change host settings**. The default paths use `D:\VMware\Templates`. A folder called `TMP-…` can still hold a template that linked clones depend on. Keep it in place while any exist.

| Wizard page | Suggested lab settings |
| --- | --- |
| New Virtual Machine | Choose **Custom (advanced)** and keep the installed hardware compatibility level. |
| Guest operating system | Install later. Choose Microsoft Windows and the listed server release. Select Core or Desktop Experience during Windows Setup. |
| Firmware Type | Select **UEFI** and enable **Secure Boot**. |
| Processor Configuration and Memory | Use one processor with one core and 4096 MB during preparation. The generated server script defaults to 1 vCPU and 2048 MB per VM. |
| Network Type | Choose **Use host-only networking**. Keep one adapter. |
| I/O Controller Types and Disk Type | Keep LSI Logic SAS for the SCSI controller. Choose NVMe if recommended for the disk, otherwise use SCSI. |
| Select a Disk, Specify Disk Capacity and Specify Disk File | Create a new 60 GB growable disk as a single file. Keep the VMDK in this VM’s folder. |
| Customize Hardware | Keep one Host-only adapter disconnected and clear **Connect at power on**. The reference VM does not need the dedicated VMnet. Keep the parent unencrypted without a vTPM. |
| Finish | Leave the VM off and check the VMX path. On **Install**, mount the verified ISO and enable **Connect at power on** for the DVD drive. |

## Install VMware Tools and patch each reference VM

After Windows setup, sign in locally, eject the OS ISO and choose **VM > Install VMware Tools**. If the host lacks Tools media, mount a verified Windows VMware Tools ISO. Stage it in advance for an offline build.

- On **Server Core**, exit SConfig to PowerShell. Use `Get-Volume` to find the Tools DVD. If it is drive E, run `E:\setup64.exe` or `E:\setup.exe` according to the media.
- On **Desktop Experience**, use AutoPlay or open the VMware Tools DVD in File Explorer and run its installer.

Choose **Typical**, restart, confirm `Get-Service VMTools` shows **Running**, then eject the Tools media.

**Temporary Internet** is the default for isolated preparation and connected designs. Change the single reference adapter to NAT for updates only. Connect it with automatic IP and DNS settings. Allow reconnection for update reboots. Use [SConfig option 6](https://learn.microsoft.com/en-us/windows-server/administration/server-core/server-core-servicing) on Core or **Settings > Windows Update** on Desktop Experience. After the final reboot disconnect, clear **Connect at power on**, and switch the adapter back to Host-only. Leave the operational network unchanged.

**Offline media** keeps the adapter disconnected. This is the only option for a fully air-gapped design. Transfer verified update packages including any [prerequisite checkpoints](https://learn.microsoft.com/windows/deployment/update/catalog-checkpoint-cumulative-updates). Run `wusa.exe` with each quoted package path in order, restarting when required. Remove the media and run the patch check. The Sysprep command stops if a guest adapter is still up.

## What you need

- A Windows host with VMware Workstation Pro 17 or later, and an elevated Windows PowerShell 5.1 session on it. Workstation Pro needs no license key. If Hyper-V or virtualization-based security is on, Workstation runs in Host VBS Mode (15.5.5 or later): VMs work, may run slower, and get no nested virtualization.
- A **template VM** for the servers: UEFI firmware, one network adapter, not encrypted. Install Windows Server from trusted media, patch it (for ML-DSA, the 2026-05 update or later), and run `sysprep /generalize /oobe /shutdown`. While it is powered off, take a snapshot named after the template with `-Sysprep` added, such as `WS2025-Core-Sysprep` for `WS2025-Core.vmx`, or the name in the design. A Desktop Experience jump server among Server Core servers needs its own Desktop Experience template, with its own snapshot, such as `WS2025-Desktop-Sysprep`. The Windows 11 client is never cloned (see Virtual TPM).
- Or, for any group of servers, a Windows ISO instead of a template: see **Installing from an ISO**. Templates are preferred, because a lab built from them is quick to repeat, and an ML-DSA lab patches the template once instead of every VM.
- A dedicated **host-only network** for the lab. Use the VMnet and address range shown in **1. The VMware Workstation host**.

## Set up the lab network

Open **Edit > Virtual Network Editor** and select **Change Settings** if needed. Select the dedicated VMnet or use **Add Network**. Check that the subnet is free on the host, including any VPNs. Leave networks used by other labs alone.

| Editor field | Default Foundry lab |
| --- | --- |
| Network | VMnet10 |
| Type | Host-only |
| Connect a host virtual adapter to this network | Enable for host access, clear for VM-only access |
| Use local DHCP service | Off |
| Subnet IP | 10.10.10.0 |
| Subnet mask | 255.255.255.0 |

Use the values in Foundry for a custom subnet. Apply the settings. If host access is enabled, check the Windows IPv4 properties of **VMware Network Adapter VMnet10**. Foundry reserves the first usable address for the host (`10.10.10.1` by default), with the same mask and no default gateway. The VM creation script checks the network type. Verify the subnet, mask and DHCP setting yourself.

A host-only VMnet such as VMnet1 can provide temporary host access where permitted. Host-only networking alone provides no Internet access. Keep the reference VM disconnected at capture. Build connects online clones to the selected custom VMnet and removes the adapter from offline CAs.

## When vmrun omits a custom network

**Verify** shows `vmrun -T ws listHostNetworks` and any active device entries in `%ProgramData%\VMware\vmnetnat.conf`. A NAT device match blocks creation. Missing entries do not prove isolation. You do not need to enable the host virtual adapter just to populate this list.

1. In **Virtual Network Editor**, verify the exact VMnet exists, is Host-only, has DHCP off and matches the planned subnet IP and mask. Stop and correct any mismatch.
2. The generated build compares the reported type, DHCP, subnet and mask and refuses conflicting evidence. When vmrun cannot verify a network, the script requires the exact named confirmation, such as `CONFIRM VMnet10`, before creating anything. A normal verified build asks for `CONFIRM`.
3. The script checks the new VMX before startup for the expected single custom adapter or zero adapters for an offline guest. This verifies VM configuration only. It cannot independently establish isolation of an unlisted network.

## What `New-LabVmwareVms.ps1` does

For template servers, Foundry passes the selected snapshot to `vmrun -T ws clone`. The mode is `full` for each name in `-VtpmVmName` and `linked` for the remaining servers in the same command. The script sets these options on the new VM while it is off.

1. memory and processors;
2. the adapter on the lab VMnet (`ethernet0.connectionType = "custom"`, `ethernet0.vnet`), or no adapter for an offline CA in `-DisconnectedVmName`;
3. a fixed MAC address from `-MacAddress`. Workstation accepts manual addresses from `00:50:56:00:00:00` to `00:50:56:3F:FF:FF`.
4. a USB 3 controller for VMs in `-UsbVmName`: an offline CA that receives the USB transfer drive, and a CA whose key the design keeps on a device.

Use the MACs in your lab's generated commands. Foundry reserves a block for each new project, skipping blocks in the local lab list. The server's role determines its MAC within that block. Renaming a lab or server, changing its IP, or reopening the project leaves the MAC unchanged. Guest setup looks for that same MAC.

Earlier projects without a saved block keep `00:50:56:3A:` plus the last two IPv4 octets. The commands below are examples. Copying a project file preserves the MACs. Create a new lab for a separate deployment. Different Foundry libraries allocate independently, so check for overlap before sharing a network. Keep labs with overlapping IP ranges on separate VMnets.

For all clones and ISO installs, the script writes `ethernet0.addressType = "static"` and the planned `ethernet0.address` together. It removes inherited generated address and offset entries, then reads the VMX back before first boot. With `-Start` it reads the file again when `vmrun start` returns. For a networked VM waiting for a USB hardware key, the guide uses `-StartPrepared` with the same checks. For encrypted vTPM VMs, verify the adapter settings in Workstation and start there. The guest still checks the MAC. A mismatch stops the script. A VM that has already started may still be running.

Review the plan and use the requested confirmation before creating VMs. It refuses an encrypted, running, or multi-adapter template, a missing snapshot, a VMnet that `vmrun listHostNetworks` shows as bridged or NAT, an existing VM folder, and a MAC address outside the range.

## Installing from an ISO

`-IsoPath` replaces `-TemplateVmx` and `-TemplateSnapshot`; give one or the other. For each VM the script makes a new, empty disk with `vmware-vdiskmanager` (beside `vmrun`, `-OsDiskGB`, 60 GB by default), writes a new `.vmx` with UEFI, Secure Boot, the disk, and a CD/DVD drive with the ISO, and then sets memory, processors, the adapter and the MAC address as for a clone. Complete any vTPM setup first. Power the VM on, press a key to boot from the CD, and install Windows.

```powershell
.\New-LabVmwareVms.ps1 -Lab -IsoPath D:\ISO\WindowsServer2025.iso -VmName LAB-DC01 -VmRoot D:\VMware\PkiFoundry -Vmnet VMnet10 -MacAddress LAB-DC01=00:50:56:3A:0A:0A
```

An ISO VM starts unpatched: for ML-DSA, install the 2026-05 cumulative update (KB5087539) or later in every VM. This mode has not been run on a Workstation host yet.

## Choosing the disk type

By default every template server is a **full clone**. A server that needs a vTPM, including root and issuing CAs, must be one. The template remains unencrypted and reusable. A full clone takes extra time and disk space, but it no longer needs its parent snapshot after creation. The readiness estimate allows another 12 GB per full clone, based on the existing server image estimate. Check the actual size of the image and leave headroom for encryption and growth. The script checks the free space on the `-VmRoot` volume first. ISO builds already have separate disks.

A name in `-LinkedVmName` gets a **linked clone**. The design's space-saving choice writes this parameter. It leaves out servers with a vTPM and CAs in a Hardened lab. A linked clone keeps only its changes and reads the rest from the template snapshot, like a Hyper-V differencing disk. Keep the template VM and the snapshot. Do not delete the snapshot, revert the template and change it, or move the template folder: every clone breaks.

## Created on disk, missing from the library

With `Start: False`, the script leaves the VM powered off. For a vTPM VM it requests a tab with `vmware.exe -t` in the operator’s session. Check the library and power state. If needed, use **File > Open** in Workstation and select the exact new `.vmx` printed by the script. For example, open `D:\VMware\Lab\VHLAB-ROOTCA01\VHLAB-ROOTCA01.vmx`. Keep the template and the new VM powered off while preparing the root. Check that the root has no network adapter.

The script checks for configured, nonempty virtual disk files. It cannot verify the complete snapshot chain or confirm a successful boot while the VM is off. If the folder appears empty, check the exact path in the same PowerShell session on the Workstation host.

```powershell
Get-ChildItem -LiteralPath 'D:\VMware\Lab\VHLAB-ROOTCA01' -Force |
    Select-Object Name, Length, LastWriteTime
```

If the VMX or disk is missing, preserve the folder and parent snapshot. Check the script output and any Workstation errors before trying the clone again.

## Build directly from an ISO

Select **Build** beside the machine in Foundry. The Windows 11 client uses the Workstation wizard. For a server, run the host checks and creation script in the guide instead, then complete any vTPM setup before first boot.

1. For a client, open **File > New Virtual Machine > Typical**. Choose to install the OS later so you can check the hardware before boot. Select Windows 11 x64 and copy the VM name and its individual folder from **Create the VM**. Save the encryption password outside Foundry.
2. Leave the client off. Check the [Windows 11 requirements](https://www.microsoft.com/en-us/windows/windows-11-specifications) and verify that Hardware lists a Trusted Platform Module. Set the single adapter to **Custom** on the lab VMnet. Mount the selected Windows ISO on CD/DVD and connect it at power on. See the [Workstation Windows 11 wizard](https://manuals.plus/m/5b4da0d014c47dfd3917d6719c7e80bd6f18cffc43d2d68262d4b25301296d7a.pdf#page=56).
3. On **Install Windows**, boot the selected ISO, install the planned edition on the new empty disk, then follow the VMware Tools instructions for that guest. Keep offline roots disconnected. Use verified media to patch the guest.
4. On **Set it up**, choose **Copy / Paste** or **Manual transfer** for the guest commands. The guide hides this choice during manual setup. The exported `00-README.txt` includes those steps in order.

## Virtual TPM

For template and ISO servers, `-VtpmVmName` identifies machines that need manual preparation. The script rejects `-Start` for any batch containing these machines. It never takes a password. For a Windows 11 client, continue to use the Workstation New Virtual Machine wizard with the Windows 11 ISO.

1. **Open the new VM in the library** and keep it powered off. If needed, use **File > Open** on the printed VMX. Verify the machine name. The offline root has no network adapter. On a networked issuer, verify the custom VMnet and fixed MAC.
2. **Choose VM > Settings > Options > Access Control > Encrypt.** For CA disk protection, choose full encryption. Fast encryption covers the files needed for the TPM. Protect the password separately and wait for encryption to finish. Cancel if Workstation warns about an unencrypted parent.
3. **Choose Hardware > Add > Trusted Platform Module > Finish**. Save settings and verify the device is listed. Confirm in Foundry, then power on in Workstation.

### An existing linked root

If the old VM has never booted and contains no CA or keys, cancel encryption and keep it powered off. Close its tab and remove only its library entry. Preserve its entire folder separately, leaving the intended destination free. Keep the original template and snapshot in place. Reopen the build guide and stage the updated script. Verify that the generated command includes `-VtpmVmName` with the expected CA name and that the plan lists a full clone before confirming.

For an installed CA or a VM containing keys, stop and review recovery before any change. A full clone of a clean template removes the parent dependency. It cannot recover existing keys. Protect the complete VM including its vTPM state, the encryption password separately, and the CA backup. Verify recovery in isolation before relying on it.

See the VMware Workstation Pro guide on [full clones](https://manuals.plus/m/5b4da0d014c47dfd3917d6719c7e80bd6f18cffc43d2d68262d4b25301296d7a.pdf#page=401), [encryption](https://manuals.plus/m/5b4da0d014c47dfd3917d6719c7e80bd6f18cffc43d2d68262d4b25301296d7a.pdf#page=495) and [opening tabs](https://manuals.plus/m/5b4da0d014c47dfd3917d6719c7e80bd6f18cffc43d2d68262d4b25301296d7a.pdf#page=681).

## USB devices and hardware-backed keys

The `-UsbVmName` option adds a virtual USB 3 controller. Leave physical devices unplugged during VM creation. A vTPM needs no USB token. If the design uses direct USB hardware for the CA key, follow the separate device passthrough instructions.

For the offline root, **Manual transfer** with USB calls for a drive at the handoff. For a lab using **Copy / Paste**, check VMware Tools and **VM > Settings > Options > Guest Isolation**. Test both directions with a harmless file before starting the ceremony. Text paste alone does not establish that you can transfer files, especially on Server Core. Stage the request from the issuer through the host to the root. Return the issued certificate, root certificate and CRL through the host to the issuer. Compare hashes at each handoff. Use controlled media if file transfer is unavailable or the ceremony requires it. Keep the root disconnected.

- **Connect by hand:** with the VM running, **VM > Removable Devices > (device) > Connect (Disconnect from host)**.
- **Connect at every power-on:** `Set-LabVmwareUsb.ps1 -Lab -VmxPath <vm.vmx> -AutoConnect 1050:0407`. It writes `usb.autoConnect.device0 = "vid:1050 pid:0407"`, after saving the old file as `<vm>.vmx.lab-<time>.bak`. Read the VID:PID from Device Manager (Hardware Ids) or the VM's `vmware.log`.
- **Smart card readers and YubiKey PIV (CCID).** By default, Workstation shares a smart card reader with the VM through a virtual reader, so the guest sees a generic reader, not the YubiKey. Tools that talk to the device itself, such as Yubico's minidriver and management tools, may then not reach it. `-SmartCardPassthrough` writes `usb.generic.allowCCID = "TRUE"` to pass the device itself through. VMware documents that setting for ESXi. For Workstation it is community-reported, and PKI Foundry for AD CS has not validated it.
- **OTP and FIDO (HID).** Workstation hides HID devices unless **Show all USB input devices** is on in the VM's USB settings. `-AllowHid` writes the matching `usb.generic.allowHID` setting (community-reported).

### Limits for hardware-backed crypto testing

- One VM at a time owns a passed-through device. The host and every other VM lose it, so two CAs cannot share one YubiKey.
- A device that re-enumerates disconnects from the VM. Examples: a YubiKey after `ykman config usb` changes its interfaces, or a YubiHSM 2 after a reset. Reconnect it from Removable Devices. Auto-connect acts at power-on.
- **Snapshots do not cover the device.** Reverting a VM snapshot rolls the CA database and registry back, but not the key on the YubiKey or the YubiHSM. A reverted CA can then point at a key that was deleted or replaced. Take snapshots knowing that, and record key generation in the ceremony log.
- Suspending a VM releases its USB devices. Shut down a CA that owns a hardware key instead.
- A vTPM depends on the encrypted VM and its host. Configure it on each selected guest and review the virtual custody boundary and recovery plan. A profile requiring dedicated physical HSMs excludes vTPMs. See the [operator guide](../../../docs/hardened-ca-keys.md).
- Workstation documents passthrough, not its behavior with every token. PKI Foundry for AD CS has not tested passthrough under Host VBS Mode, or every YubiKey and YubiHSM firmware. Test your device before you rely on it.

## After Windows setup

Create the VMs shows one block per VM to run in its console. It finds the adapter by its MAC address, sets the fixed address and the lab DNS server, names the computer, and restarts it. If Windows reports zero or multiple matches, the block lists the expected MAC and observed adapters and stops before setting IP, DNS or the computer name.

**If the MAC differs or you started the VM manually**, compare the planned MAC with **VM > Settings > Network Adapter > Advanced**. If needed, shut down the VM fully, enter the planned MAC there, and power it back on. In Windows, run `Get-NetAdapter | Select-Object Name, MacAddress` and check for the same bytes with hyphens. Retry the guest address block. You can keep the existing VM. The creation command refuses to overwrite it.

## What it does not do

The scripts do not create a VMnet, encrypt a VM, add a TPM, install roles, join a domain, or download anything. `New-LabVmwareVms.ps1` does not change or delete an existing VM. `Set-LabVmwareUsb.ps1` changes only the powered-off VM it names, after saving a backup.
