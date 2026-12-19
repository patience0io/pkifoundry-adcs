# Security policy

## Reporting a vulnerability

Please report security problems privately, through GitHub's **Report a vulnerability** button on the [Security tab](https://github.com/patience0io/pkifoundry-adcs/security/advisories/new) of the repository. Do not open a public issue.

A useful report includes the Foundry version, what you did, what happened, and the smallest steps that reproduce it. Never send private keys, passwords, PINs, PFX files, or data from a production CA. Synthetic or lab data is enough.

This is a small open-source project maintained on a best-effort basis. We aim to acknowledge a report within a week and to agree on a disclosure date with you. Fixes are released in the next version; older versions are not patched.

## What Foundry does and does not do

Foundry is a local Windows app. It writes PowerShell scripts and guides; it does not run them. The app has no network client, opens no listener, and does not contact a CA or Active Directory. The scripts under `discovery/` only read; the scripts under `build/lab/` change a lab machine and require `-Lab`, elevation, and a typed confirmation. See the [threat model](docs/threat-model.md) for details.

## In scope

- The app running a script, opening a network connection, or sending data anywhere
- A script that behaves differently from its header, downloads code, stores a secret, restarts a computer, or skips `-Lab` or its confirmation
- A `discovery/` script that changes a computer
- Import, export, or report code that writes a secret the schema should reject
- A release whose signature does not verify, or a build that reports itself as signed when it is not

## Out of scope

- A lab script doing what its guide describes, on a machine where you chose to run it
- Disagreement with how the PKI Security Posture weights a control
- Unsigned development builds (the app labels them)
