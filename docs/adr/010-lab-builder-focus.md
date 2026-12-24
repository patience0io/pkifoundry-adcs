# ADR 010: The product is a lab builder

Status: Accepted. Supersedes ADR 001 and ADR 005. Narrows ADR 003 and ADR 006. The start screen of four lab cards is replaced by the lab designer in [ADR 011](011-lab-designer.md). [ADR 037](037-production-preparation.md) adds preparing for production, without deploying it.

Through 0.4.0 the start page offered four goals: assess an existing PKI, design a new PKI, build from a design, and build a lab. Only the lab was finished. The other three were an assessment loop with a CA summary script, findings, a GenAI prompt and decisions, plus two goals marked coming soon. They added a page before every lab, a goal field and branches throughout the code, and wording that described a product the app was not.

Decisions:

- **Patience0 develops and maintains it**, with the tagline *Understand first. Build second.* The product name is recorded in [ADR 026](026-pki-foundry-for-ad-cs.md).
- **The lab builder is the product.** The app opens on the four lab cards (Standard, Single-tier, Hardened, Custom). The flow is launch, choose a lab, configure, review, generate. There is no landing page, dashboard or second navigation layer.
- **The unfinished goals are removed, not hidden.** The assessment journey, the CA summary script and its schema and fixture, findings, the prompt builder and GenAI reply schema, decisions, the collection preference, and the design and build-from-design goals are deleted with their pages, catalog and tests. The journey catalog lists lab steps only, and a catalog question has one default.
- **The app still writes and never runs.** Foundry writes scripts and guides. The person reviews and runs them on an isolated lab. Nothing about that boundary changes.
- **Earlier lab files still open.** `ProjectStore.Load` drops the goal, kind, environment, collection preference and empty assessment lists from a 0.4.0 lab file before the strict read. A file that holds assessment data, or whose goal is not `lab`, is refused with a clear message rather than opened with data silently discarded. The schema id stays `project.v1`, so the file name and format are unchanged.
- **Data moves once.** Labs live in a `labs` folder under `%LOCALAPPDATA%\Patience0`. On first start, an earlier `Patience0\PKI\projects` folder is moved there when the new folder does not exist. Environment variables use the `FOUNDRY_` prefix.

Consequences: assessing an existing PKI, if it comes back, starts from a new design rather than from the removed code. Assessment files saved by 0.4.0 or earlier do not open in 0.5.0.
