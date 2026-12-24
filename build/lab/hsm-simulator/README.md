# Enterprise HSM simulator

These scripts build the lab's **Enterprise HSM simulator** use case. They use Utimaco's SecurityServer simulator, which emulates a u.trust General Purpose HSM Se-Series. The RSA and ECDSA CA keys are made in it, through the **Utimaco CryptoServer Key Storage Provider**. When the design also has ML-DSA, the Quantum Protect simulator shows ML-DSA keys inside an HSM over PKCS#11.

PKI Foundry for AD CS does not download Utimaco software and does not run these scripts. The simulators come from the Utimaco support portal, which needs an account and an export check. Bring the installer and its SHA-256 to each machine yourself.

The simulator is evaluation software. It has no physical protection, and its default ADMIN key (`ADMIN_SIM.key`) is the same on every install. The lab therefore scores simulator keys as software keys: the setup steps are what you learn, not the protection. Do not use it outside an isolated lab.

## Where each part runs

| Script | Runs on | What it does |
| --- | --- | --- |
| `Install-LabHsmSimulator.ps1 -AllowFrom <CA addresses>` | LAB-HSM01 (workgroup, Windows Server 2025 Datacenter) | Checks the installer's SHA-256, installs the SecurityServer host software and simulator, starts `bl_sim5.exe -h -o` as SYSTEM at startup, and allows TCP 3001 from the online CAs only |
| `Install-LabHsmSimulator.ps1 -Local` | Each offline root or policy CA | The same software with its own simulator at `3001@127.0.0.1`, so the root stays off the network. It is a separate HSM from LAB-HSM01 |
| `Connect-LabCaToHsm.ps1 -Device <port@address> -UserName <name>` | Each RSA or ECDSA CA, before the CA install | Installs the CNG provider (`CSPCNG=1`) if needed, makes an RSA sign-in key file, adds an HSM user with permission `00000002` and `CXI_GROUP=<name>`, writes `cs_cng.cfg`, and checks `cngtool` and `certutil -csplist` |
| `Test-LabHsmMlDsa.ps1` | LAB-HSM01, when the design has ML-DSA | Starts the Quantum Protect simulator on TCP 3301, checks that `csadm ListFirmware` shows the HBS, ML and PQMI modules, and runs `qptool2` to make, sign with and verify an ML-DSA key in slot 0 |

After `Connect-LabCaToHsm.ps1`, the lab's **Key storage** check runs. Then the CA installs with `-KeyStorageProvider "Utimaco CryptoServer Key Storage Provider"`, and `cngtool ListKeys` shows the CA key.

## How a CA signs in to the HSM

A CA service runs as SYSTEM, so it cannot answer the provider's sign-in dialog. The CSP/CNG manual's `Login` line in `cs_cng.cfg` signs it in instead. These scripts use `RSASign=<key file>`: an RSA key that `csadm GenKey` makes and that only SYSTEM and Administrators can read. No password is written anywhere. Each CA has its own HSM user and key group, named in eight characters or fewer (`CNGROOT1`, `CNGISS1`, `CNGPOL1`, `CNGISSB1` and so on).

## ML-DSA

Utimaco's CNG key storage provider holds RSA keys and ECDSA keys on NIST P-256, P-384 and P-521. It does not hold ML-DSA, and AD CS reaches keys only through CNG. So the ML-DSA CA keys stay in the Microsoft Software Key Storage Provider, and the design page and lab record say so. Quantum Protect adds ML-DSA (security levels 2, 3 and 5, that is ML-DSA-44, -65 and -87) to the HSM firmware, reached over PKCS#11 and CXI. `Test-LabHsmMlDsa.ps1` exercises that path.

## Not validated

Foundry has written these scripts from Utimaco's manuals and has not run them against a simulator. Three things only a real install can show:

- whether the simulator accepts connections from other computers, so that the online CAs reach LAB-HSM01 at `3001@<address>`;
- whether the simulator keeps its users and keys across a restart of LAB-HSM01;
- whether `Login = <user>,RSASign=<file>` signs the CA service in. `qptool2`'s ML-DSA options are also unchecked: `Test-LabHsmMlDsa.ps1` prints `qptool2 -h` and takes `-QpToolArguments` to override them.

## Sources

- Utimaco, *CryptoServer CSP/CNG Key Storage Provider* manual, for SecurityServer 6.7.0: algorithms, `cs_cng.cfg`, `cngtool`
- Utimaco, *Administration Manual* and *csadm Manual* for SecurityServer: the simulator, silent install, `AddUser`, `GenKey`, `ListFirmware`
- Utimaco, *Quantum Protect* README and quick start, version 1.5: the simulator, `SDK_PORT`, `qptool2`
- Utimaco, *Supported Platforms* for SecurityServer 6.7.0
