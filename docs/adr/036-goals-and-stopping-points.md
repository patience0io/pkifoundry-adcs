# ADR 036: Goals and stopping points

**Accepted for v0.28.0.** Amends the buildout in [ADR 014](014-use-cases-drive-the-buildout.md) and the way in from [ADR 019](019-home-and-ready-made-labs.md).

A lab was finished only when every step was done. That took most of a day, and someone who stopped earlier had nothing that said what they had achieved. The guide asked for seven pages of choices, showed a time that did not follow the design, and found a missing HSM provider only on its last page.

## Decisions

- **The guide has four pages: Goal, What you have, Design and Review.** They open in any order. A page with a problem says so on its tab, *Next* stops on the page where the problem is fixed, and Review links back to it.
- **There are three goals.** *Try one thing* starts small. *Rehearse a key ceremony* needs one offline machine. *Prepare for production* starts from Standard 2-tier. A goal chooses a starting design and is read back from that design. It locks nothing.
- **What you have is asked once.** Foundry helps build the machines, the person provides them, or they are already running. Running machines and existing domain joins start as *in place, stated by you* under [ADR 035](035-start-from-what-you-have.md). Changing the goal keeps these answers.
- **A build has up to five stopping points:** Foundation, Chain, Operations, Hardening and Use cases. A ceremony rehearsal has two, Foundation and Ceremony. Each says what it gives, and the step list marks where each one ends. The order of the steps follows them, within what each step depends on.
- **A part can be left out and added later.** Adding one reopens only the steps its choices change. A sealed step still has to have its seal broken first.
- **Every count comes from the plan.** The panel, the footer, Review, the step list and the overview count the same planned steps.
- **Times are ranges and are labelled as estimates.** They add up the planned steps, and leave out installing Windows, downloads and patching. A finished lab shows how long its record took, without breaks of more than an hour, and the guide shows the last one of the same kind.

## Consequences

- The seven-page guide is gone. The advanced designer still edits the same answers.
- The fixed duration on each ready-made lab is gone.
- Turning on the Tier 0 baseline later no longer reopens the forest, the joins and the issuing CA. Only the baseline and the steps after it use that choice.
- The disaster recovery step was planned but missing from the step list. It is now listed, under Operations.

## Not validated

The time ranges are the maintainers' estimates. They have not been measured on real builds.
