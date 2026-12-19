# ADR 002: Desktop app and static scripts

Status: Accepted

The engineer who runs this next to a CA should not have to install Node, trust an `npm` tree, or leave a local HTTP server running. A packaged browser shell would hide that same stack.

The application is a .NET 10 WPF program. .NET 10 is the current long-term release. WPF is in the Windows desktop runtime, so the UI does not add the Windows App SDK or a third-party toolkit. PowerShell is the form of the discovery script, and later of build scripts, because an engineer can read it before it runs. PowerShell is not the application. A decision record and a report are documents, and a console questionnaire makes them harder to review.

The script is a file copied beside the app. The app does not generate its source and does not start it. The app does not listen on a port. There are no NuGet dependencies.

Release signing is required before distribution and is not implemented in this version. Unsigned builds say so in the window.
