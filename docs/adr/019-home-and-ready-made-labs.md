# ADR 019: A home screen, ready-made labs, and More options

Status: Accepted. Changes where a new lab starts from [ADR 013](013-use-case-discovery.md): Foundry now opens at home, not on discovery.

Discovery asks what the lab should let you do, then the designer asks for an architecture and a key family, then naming, then six design sections. That suits an engineer who knows which use cases they need. Someone exploring PKI first has to make four screens of decisions before seeing what a lab is, and a returning user lands on discovery although they usually want the lab they left.

Decisions:

- **Foundry opens at home, a page rather than a dialog.** Home has three parts. Continue a lab lists up to three saved labs, newest first, each with Open, plus All labs. It is absent until a lab is saved. Explore PKI offers the ready-made labs. Design my lab leads to discovery (Choose use cases) or to the designer (Go straight to the designer). A dialog would cover the page, be dismissed once and be hard to find again, and could not list recent labs. Close lab returns home. A Home button in the product header returns there from discovery, the designer and a ready-made lab.
- **The paths follow intent, not experience.** Explore PKI and Design my lab sit side by side on one page. Neither is a beginner or advanced mode, and both lead to the same designer.
- **A ready-made lab is a named recommendation.** `LabScenarios` holds three: My first certificate authority (Issue certificates by hand), Explore post-quantum PKI (Post-quantum and Server TLS), and Build an enterprise PKI (Domain controller certificates and Server TLS). `LabScenarios.Apply` runs `LabAdvisor.Apply` on those use cases and records `lab-scenario`. The design is then an ordinary design: the same answers, the same checks, the same steps and scripts. No settings are written past the advisor's, so the advisor's reasons and `LabAdvisor.Deviations` apply unchanged.
- **Post-quantum keeps a classical hierarchy.** An ML-DSA-only lab cannot show Windows sign-in or web TLS, and the ML-DSA chain test is clearer beside a classical chain. With Server TLS chosen, the advisor builds ECDSA P-384 with ML-DSA beside it, so the scenario needs no override.
- **A ready-made lab explains itself before anything is created.** Its page lists what you will learn and what Foundry builds (the architecture, key, Windows Server version, hierarchies, servers and guided steps). Beside that is Before you build. It says Foundry writes the scripts and you run them in an isolated lab, and that the first step asks you to confirm that. Below come the advisor's notices, what is not built, experimental limits and RSA requirements, the same notes discovery shows. Start this lab goes to naming, and Back from naming returns to the ready-made lab. Customize first opens the designer with the lab.
- **Moving to a custom design keeps the work.** The designer says "Started from" the ready-made lab, and a change is listed as "Changed from the ready-made lab". The scenario is kept while the use cases are still the scenario's. Choosing other use cases, or designing by hand, forgets it (`LabAdvisor.Apply` and `Forget` remove `lab-scenario`). The report and the lab overview say which ready-made lab a lab started from.
- **The isolation acknowledgment is never given for the person.** A ready-made lab completes every design section from its answers and the lab defaults, except Before you build. A domain test checks this for each one.
- **Advanced questions fold behind More options.** A catalog question marked `advanced` is asked under More options in its section. Twelve are marked:
  - the CA common names, the CRL and OCSP URLs, and the offline transfer;
  - DNS and the NetBIOS names;
  - CA and domain controller RPC planning.

  Each has a default or a suggestion, so folding never hides a blank answer. The choices that shape the lab, or carry a security tradeoff, stay in view: the hierarchy, the key, key storage, the Windows Server version and install, the VM build, test machines, the address space, the firewall posture, the domain, the Tier 0 admin and the isolation acknowledgment.
- **More options never hides a setting that matters.** Its line says how many settings it holds and how many are not at the lab default. It opens by itself when an answer in it is not the default or the suggestion (`DesignSections.Changed`), or when the section failed its check. Once the person opens or closes it, that choice holds while the lab is open. Folded questions are still built and read, so they are saved with their section. A completed section, including one a ready-made lab completed, already shows as a one-line summary.

Not in this change: a learning checklist on the report.
