# Releasing

Releases are started by hand. A maintainer runs the Release workflow from the Actions tab; GitHub Actions builds, signs with [Azure Artifact Signing](https://learn.microsoft.com/azure/artifact-signing/), checks, and creates a draft release that the maintainer publishes. Merging to `main` never builds or signs a release, and nobody signs on a workstation.

## Hardened validation gate

Review the [combination matrix](hardened-validation.md) before describing any hardware or client path as tested. Include outstanding combinations in the release notes. Keep operator evidence outside the distributable. Run the Release build and domain suite. Include the [CA regression checks](development.md#ca-regression-checks) for the candidate revision. Record the simulated signing results and the targeted desktop checks separately from the full walkthrough and any live deployments.

## What a release contains

- `PkiFoundryAdcs-<version>-Setup.exe` for managed installation and `PkiFoundryAdcs-<version>-Portable.zip` for manual extraction. Both include the same self-contained win-x64 publish.
- `SHA256SUMS.txt` and a GitHub build-provenance attestation covering both downloads.

The workflow stages only application resources. It signs the scripts first and embeds their final hashes and the other resource hashes into the desktop assembly. It signs only Foundry binaries, keeping the Microsoft runtime files intact. Inno Setup emits an unsigned uninstaller stub on its first pass. Azure signs an executable copy and the second compiler pass embeds it. Azure then signs Setup. Verify timestamps, the public trust certificate subject **Patience0 LLC** and the [installation checklist](installation.md#release-validation) before publishing. Use the SDK with the current .NET security patch and republish when servicing the bundled runtime.

## Repository model

Patience0 develops PKI Foundry in a private repository. This public repository, `patience0io/pkifoundry-adcs`, receives reviewed source snapshots from it, and every release is built and signed here, from public source.

- `main` is a series of snapshot commits by `Patience0 <opensource@patience0.io>`, titled `PKI Foundry for AD CS <version>`, plus merged contributions. Each snapshot arrives as a pull request, so it passes the same CI as any other change.
- A snapshot's `Promoted-From` trailer names the private commit it came from, so Patience0 can trace any public line back to its development history.
- Contributions are reviewed and merged here as usual, then carried into private development. The next snapshot includes them, so the two never drift apart.

## One-time setup

**GitHub**

1. In the repository settings, turn on **Private vulnerability reporting**, **Secret scanning**, and **Push protection**. Allow rebase merging, which keeps a snapshot's trailers on `main`.
2. Create an environment named `release`. Add yourself as a required reviewer, and under deployment branches allow only `main`.
3. Add these variables to the `release` environment. None of them is a secret.

   | Variable | Value |
   | --- | --- |
   | `AZURE_CLIENT_ID` | The app registration's client ID |
   | `AZURE_TENANT_ID` | The Azure tenant ID |
   | `AZURE_SUBSCRIPTION_ID` | The subscription that holds the signing account |
   | `ARTIFACT_SIGNING_ENDPOINT` | The signing account's regional endpoint, such as `https://eus.codesigning.azure.net/` |
   | `ARTIFACT_SIGNING_ACCOUNT` | The signing account name |
   | `ARTIFACT_SIGNING_PROFILE` | The Public Trust certificate profile name |

4. If the repository uses SHA-1 objects (the GitHub default), add a repository variable `GIT_OBJECT_FORMAT` with the value `sha1`. CI and the release workflow default to SHA-256.

**Azure Artifact Signing**

1. Create an Artifact Signing account.
2. Complete identity validation for Patience0 LLC as an organization. Validation follows the Microsoft PKI Services CPS and can take several business days.
3. Create a **Public Trust** certificate profile from that identity.
4. Create an app registration for the workflow. Add a federated credential for GitHub Actions with the subject `repo:patience0io/pkifoundry-adcs:environment:release`. No client secret is needed.
5. Give the app registration the **Artifact Signing Certificate Profile Signer** role on the certificate profile.

## Each release

1. Set `<Version>` in `Directory.Build.props`.
2. Add a `## [<version>] - <date>` section to `CHANGELOG.md`. It becomes the release notes.
3. Run the domain tests and the UI check locally (see [development.md](development.md)).
4. Get the release commit onto `main`: merge its snapshot pull request.
5. On GitHub, open **Actions**, choose **Release**, then **Run workflow**. Leave the branch on `main` and type the version, such as `0.28.0`. From a terminal, the same thing is:

   ```powershell
   gh workflow run release.yml --ref main -f version=<version>
   ```

6. Approve the `release` environment when the run asks. The workflow checks that the version matches `Directory.Build.props`, that the changelog has its section, and that no tag or release with that version exists. Then it builds, tests, publishes, signs, verifies every signature, and creates a **draft** release.
7. Download both draft packages, verify them and complete the installation checklist. Then publish the release. Publishing creates the tag `v<version>` on the commit that was built. To start over, delete the draft and run the workflow again.

## Checking a download

Save the two packages and the checksum file in a clean folder. Use the actual version in these examples. Check the hashes against the release and confirm the publisher. GitHub CLI verification requires access to GitHub and can be done before transfer into an isolated environment.

~~~powershell
$version = '0.28.0'
$setup = "PkiFoundryAdcs-$version-Setup.exe"
$zip = "PkiFoundryAdcs-$version-Portable.zip"
Get-Content SHA256SUMS.txt
Get-FileHash $setup,$zip -Algorithm SHA256
Get-AuthenticodeSignature $setup | Format-List Status,SignerCertificate,TimeStamperCertificate
gh attestation verify $setup --repo patience0io/pkifoundry-adcs
gh attestation verify $zip --repo patience0io/pkifoundry-adcs
~~~

Check the Foundry executable, both Foundry DLLs and PowerShell scripts after extraction. Microsoft runtime files retain their original signatures. Run the following from the extracted folder.

~~~powershell
Get-ChildItem -Recurse -Include PkiFoundryAdcs.exe,PkiFoundryAdcs*.dll,*.ps1 |
    Get-AuthenticodeSignature | Where-Object Status -ne Valid
$check = Start-Process .\PkiFoundryAdcs.exe -ArgumentList '--verify-package' -Wait -PassThru
if ($check.ExitCode) { throw "Package verification failed" }
~~~

Signing a script does not change what it does. Read it before you run it.
