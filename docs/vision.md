# Product vision

PKI Foundry for AD CS helps a person build a Microsoft AD CS lab and understand it while they build it, and review a PKI they already run. A lab is a set of design answers, a sequence of steps, and the scripts and guides for each step. The person reads each script and runs it on their own isolated machines. It is an independent open-source project by Patience0, not affiliated with Microsoft.

The field guides explain the technology. A lab is where a person sees it work: an offline root signing a subordinate request that came in on a transfer disk, a domain enrolling for a certificate, a CRL served over HTTP, an ML-DSA signature on a certificate.

## Philosophy

*Understand first. Build second.*

The loop is **Design → Configure → Review → Generate → Run it yourself → Check → Record**. The person picks an architecture, a key family and the capabilities to include; the architecture fills in a coherent design around them. The person reads and changes it. The checklist shows where the design and the lab differ from the architecture's recommendations. Each step shows the commands for that design and a guide. The person runs them. A read-only script checks the result, and its JSON file is imported before the step can be recorded. If an answer changes later, the steps built on it reopen.

Foundry does not change infrastructure. Moving through the steps is not a record. **Record step** is.

## Principles

- Every lab teaches something. Each architecture is a lab worth building for what it shows, not a rung on a difficulty ladder.
- A design is the person's own answers. An architecture fills them in; it does not hide or lock them, and it keeps the capabilities the person chose.
- Nothing is offered that Foundry cannot generate. Planned architectures and exercises are shown as planned, not as choices.
- The designer is a professional tool, not a game: plain cards, plain words, one summary.
- Four things stay distinct: Foundry's recommendation, the person's design, what an imported file shows, and what the person marked by hand.
- Scripts are static files. The app copies them and records their hashes. It does not assemble or run them.
- Guides are cited, not copied.
- A lab can prepare someone for production. Foundry compares the design they intend with what the lab rehearsed, and says what was not rehearsed first. It approves nothing (see [ADR 037](adr/037-production-preparation.md)).
- The app runs locally and has no network client.
- The interface stays plain: one lab at a time, one step at a time, no dashboards.

## Non-goals

- Running scripts, or any remote execution
- Production deployment, migration or renewal of an existing PKI
- Changing an existing PKI. Assess reads what you give it and changes nothing.
- GenAI analysis inside the app. Earlier versions had unfinished work here; 0.5.0 removed it (see [ADR 010](adr/010-lab-builder-focus.md)).
- Accounts, telemetry and automatic updates
- A rules language or workflow engine

## Next

- A self-contained build for machines with no .NET runtime
- Install scripts for the steps that still have none: a policy CA in a three-tier design and a standalone issuing CA
