# Contributing

Thanks for your interest in PKI Foundry for AD CS. Bug reports, corrections to PKI guidance, and focused pull requests are welcome.

## Before you start

- For anything larger than a small fix, open an issue first so we can agree on the approach.
- Read [docs/development.md](docs/development.md) for the build, the tests, and the repository layout.
- Report security problems privately, as described in [SECURITY.md](SECURITY.md).

## Ground rules

These keep the project trustworthy for the people who run its scripts:

- **The app stays offline.** No HTTP client, no listener, and nothing that starts a script. CI checks for this.
- **Scripts stay static and reviewable.** A `build/lab` script has a `HOW TO USE` header, `#Requires -RunAsAdministrator`, a `-Lab` switch, and a typed confirmation. It never restarts the computer, stores a password, or downloads anything. `discovery/` scripts only read.
- **Claims stay accurate.** A score, check, or report describes what Foundry saw or projected. It should not read as a certification of someone's PKI. Cite Microsoft or standards documentation for PKI behavior where you can.
- **No secrets or real data.** Do not commit lab files, keys, certificates with private keys, or data from a production environment. Fixtures are synthetic and labeled. CI checks for keys, tokens, and personal paths and addresses:

  ```powershell
  .\.github\scripts\Test-PublicContent.ps1 -Path .
  ```

Run the domain tests before you open a pull request:

```powershell
dotnet build PkiFoundryAdcs.sln -c Release
dotnet run --project tests/PkiFoundryAdcs.Domain.Tests -c Release --no-build
```

## How changes reach a release

AI coding tools help build this project, and a person reviews every change before it is released.

Patience0 develops in a private repository and publishes reviewed snapshots here. Your merged pull request is carried into that development, so the next snapshot and release include it. In the history, you'll see snapshot commits titled `PKI Foundry for AD CS <version>` between merged contributions.

## License

Contributions are accepted under the same license as the project, the [Microsoft Public License](LICENSE). By opening a pull request, you confirm that you wrote the change or otherwise have the right to submit it under that license.
