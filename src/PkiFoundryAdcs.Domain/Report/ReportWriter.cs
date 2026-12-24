using System.Text;

namespace PkiFoundryAdcs.Domain;

public sealed class Citation
{
    public required string Id { get; init; }

    public required string GuideId { get; init; }

    public required string GuideVersion { get; init; }

    public required string Chapter { get; init; }

    public required string Anchor { get; init; }

    public required string StatementKind { get; init; }

    public required string Title { get; init; }
}

public sealed class ContentPack
{
    public required string Id { get; init; }

    public required string GuideVersion { get; init; }

    public required string GuideUpdated { get; init; }

    public required string Status { get; init; }

    public required string Title { get; init; }

    public required string Notes { get; init; }
}

/// <summary>The lab report: what the design says, what the engineer recorded and imported, and the preset checklist.</summary>
public static class ReportWriter
{
    public const string ProductName = "PKI Foundry for AD CS";

    /// <summary>The steps in the order the lab walks them: by phase, then in the walk order within a phase.</summary>
    public static IReadOnlyList<PlannedModule> OrderedByPhase(IReadOnlyList<PlannedModule> journey)
    {
        int Rank(PlannedModule step)
        {
            var at = JourneyPlanner.LabStepOrder.ToList().IndexOf(step.Module.Id);
            return at < 0 ? int.MaxValue : at;
        }

        return journey
            .Select((step, index) => (step, index))
            .OrderBy(item => JourneyPlanner.Phases.ToList().IndexOf(JourneyPlanner.PhaseOf(item.step.Module)))
            .ThenBy(item => Rank(item.step))
            .ThenBy(item => item.index)
            .Select(item => item.step)
            .ToList();
    }

    /// <summary>
    /// One block per use case: its support, any notice, the test steps that exercise it and whether each is recorded,
    /// and what the lab does not build.
    /// </summary>
    public static IReadOnlyList<string> UseCaseTests(IReadOnlyList<string> chosen, IReadOnlyList<PlannedModule> journey)
    {
        var lines = new List<string>();
        foreach (var id in chosen)
        {
            var useCase = LabAdvisor.UseCase(id);
            var capabilities = LabAdvisor.CapabilitiesFor([id]).ToList();
            var support = useCase.Support switch
            {
                UseCaseSupport.Partial => "partly built",
                UseCaseSupport.Experimental => "experimental",
                _ => "built"
            };
            lines.Add("- " + useCase.Title + " (" + support + ")");
            if (useCase.Notice is { } notice)
                lines.Add("  - Notice: " + notice);
            var tests = journey
                .Where(step => JourneyPlanner.PhaseOf(step.Module) == JourneyPlanner.PhaseTest
                    && step.Module.Capability is { } capability && capabilities.Contains(capability))
                .ToList();
            if (id == LabAdvisor.PostQuantum)
            {
                foreach (var step in journey.Where(item => item.Module.Id == "lab-pqc-test"))
                    tests.Add(step);
            }

            if (tests.Count == 0)
                lines.Add("  - Tested by: no test step of its own. The build steps issue and check its certificates.");
            foreach (var step in tests)
                lines.Add("  - Tested by: " + step.Module.Title + " — " + (step.Availability == ModuleAvailability.Recorded ? "recorded" : "not recorded yet"));
            if (useCase.Gap is { } gap)
                lines.Add("  - Not built: " + gap);
        }

        return lines;
    }

    private static void Notes(StringBuilder builder, LabProject project, IReadOnlyList<PlannedModule> journey)
    {
        builder.AppendLine("Written by people during the lab. Names are not verified, and notes are not evidence.");
        if (project.Notes.Count == 0)
            builder.AppendLine("The notes are beside the steps they were recorded with.");
        foreach (var (heading, notes) in LabNotes.Sections(project))
        {
            builder.AppendLine();
            builder.AppendLine("### " + heading);
            builder.AppendLine();
            foreach (var note in notes)
            {
                var title = note.ModuleId.Length == 0 ? "The lab" : journey.FirstOrDefault(step => step.Module.Id == note.ModuleId)?.Module.Title ?? note.ModuleId;
                var where = LabNotes.Where(note);
                builder.AppendLine("- **" + title + "**" + (where.Length > 0 ? " (" + where + ")" : "") + ", " + LabJournal.Stamp(note.At) + " UTC"
                    + LabNotes.By(note.Author) + (LabNotes.IsAfterCloseout(project, note) ? ", added after closeout" : ""));
                foreach (var line in (note.Text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
                    builder.AppendLine("  > " + line + "  ");
                if (LabNotes.State(note) is { Length: > 0 } state && !note.IsOpenIssue)
                    builder.AppendLine("  - " + state.Replace("\n", " / ", StringComparison.Ordinal));
            }
        }
    }

    public static string Write(
        LabProject project,
        IReadOnlyList<Citation> citations,
        DateTimeOffset generatedAt,
        IReadOnlyList<PlannedModule> journey,
        bool includeNotes = true)
    {
        var synthetic = project.Observations.Any(item => item.Synthetic);
        var builder = new StringBuilder();
        builder.AppendLine("> Lab report. Scripts and keys from this lab are for an isolated lab. They are not production material.");
        builder.AppendLine();
        if (synthetic)
        {
            builder.AppendLine("> Synthetic data. This report includes a labeled fixture. A step recorded on it was not verified on a real server.");
            builder.AppendLine();
        }

        builder.AppendLine("# " + project.Name);
        builder.AppendLine();
        builder.AppendLine("Generated " + Utc(generatedAt) + " UTC by " + ProductName + " " + ProjectOverviews.AppVersion + " (" + project.SchemaVersion + ").");
        builder.AppendLine("This report records the lab design, what the engineer recorded and imported, and what the preset recommends. "
            + ProductName + " generates scripts and guides; it does not run them or change any server.");
        builder.AppendLine();
        builder.AppendLine("## Lab");
        builder.AppendLine();
        builder.AppendLine("- Organization: " + Blank(project.Organization));
        builder.AppendLine("- Purpose: " + Blank(project.Scope));
        var scorecard = LabScorecard.Evaluate(project, journey, generatedAt);
        if (scorecard.Hardened != null)
            builder.AppendLine(scorecard.Hardened.Markdown + "\n## General posture\n");
        if (!scorecard.Comparable)
            builder.AppendLine("- Progress: " + LabStops.Describe(scorecard.Parts) + ". " + LabScorecard.NotComparedYet);
        else
        {
            builder.AppendLine("- PKI Security Posture: " + scorecard.Score + " / " + scorecard.MaxScore + " (" + scorecard.Band + ")"
                + (scorecard.PenaltyPoints > 0 ? $", from {scorecard.BaseScore} minus {scorecard.PenaltyPoints} for an online CA key in software" : ""));
            if (scorecard.PenaltyPoints > 0 && !string.IsNullOrWhiteSpace(scorecard.PenaltyReason))
                builder.AppendLine("- Software key deduction: -" + scorecard.PenaltyPoints + " points. " + scorecard.PenaltyReason);
            if (!string.IsNullOrWhiteSpace(scorecard.DisasterResiliencyVerdict))
                builder.AppendLine("- Disaster Resiliency: " + scorecard.DisasterResiliencyVerdict);
        }

        if (!string.IsNullOrWhiteSpace(scorecard.ValidityAdvisory))
            builder.AppendLine("- CA Validity / NIST IR 8547: " + scorecard.ValidityAdvisory);
        var design = DesignAnswers.Latest(project.Answers);
        if (LabSetup.Existing(design) && design.ContainsKey(LabSetup.ExistingDns)) builder.AppendLine("- " + LabSetup.ManualNetworkNote);
        if (design.ContainsKey(LabSetup.Intent)) builder.AppendLine("- Deployment intent: " + LabSetup.Purpose(design));
        if (LabStops.Parts(journey, design) is { Count: > 0 } stops)
            builder.AppendLine("- Stopping points: " + LabStops.Describe(stops));
        if (LabTimes.Worked(project) is { } worked)
            builder.AppendLine("- Time recorded: " + LabRootCeremony.Duration(worked) + ", without breaks over an hour");
        if (LabScenarios.Of(design) is { } scenario)
            builder.AppendLine("- Started from: " + scenario.Title + ", a ready-made lab");
        if (LabAdvisor.Chosen(design) is { Count: > 0 } useCases)
        {
            builder.AppendLine("- Use cases: " + LabAdvisor.Titles(useCases));
            foreach (var deviation in LabAdvisor.Deviations(design))
                builder.AppendLine("- Changed from the recommendation: " + deviation.Text);
        }

        builder.AppendLine("- Architecture: " + LabDesigner.Title(LabDesigner.Architecture(design)));
        builder.AppendLine("- Hosting environment: " + LabEnvironment.HostingInfo(LabEnvironment.Hosting(design)).Title);
        builder.AppendLine("- Connectivity posture: " + LabEnvironment.ConnectivityInfo(LabEnvironment.Connectivity(design)).Title);
        builder.AppendLine("- Working directory: " + LabWorkspace.Folder(project)
            + (LabWorkspace.UseDataDisk(project) ? " (" + LabWorkspace.DataDiskGb(project.HyperVHost) + " GB D:\\ data disk)" : ""));
        if (project.EnvironmentPrep is { Media.Count: > 0 } prep)
        {
            builder.AppendLine("- Media and template provenance (operator-attested):");
            foreach (var item in prep.Media)
            {
                var parts = new List<string> { LabEnvironment.MediaKindLabel(item.Kind), item.Label };
                if (item.Source is { Length: > 0 } src)
                    parts.Add("source: " + src);
                if (item.PathOrFile is { Length: > 0 } file)
                    parts.Add("file: " + file);
                if (item.Sha256 is { Length: > 0 } sha)
                    parts.Add("SHA-256: " + sha);
                if (item.BuildVersion is { Length: > 0 } build)
                    parts.Add("build: " + build);
                if (item.Notes is { Length: > 0 } note)
                    parts.Add(note);
                builder.AppendLine("  - " + string.Join(" · ", parts));
            }
        }
        if (LabDesigner.Architecture(design) != LabPresets.Custom)
            builder.AppendLine("- " + LabCompatibility.For(design, project.Hardened?.Design.Scope).Summary);
        var cas = CaState.All(project, generatedAt);
        if (cas.Length > 0)
        {
            builder.AppendLine("\n### Effective CA configuration\n");
            foreach (var ca in cas) builder.AppendLine("- " + ca.Summary);
        }
        builder.AppendLine("- Primary CA key: " + (DesignAnswers.LabKeyAlgorithm(design) is { } key ? LabCa.Describe(key) + " (" + key + ")" : "not chosen"));
        if (CaPreflight.Applies(project))
            foreach (var step in journey.Where(s => LabCa.IsCaStep(s.Module.Id)))
                builder.AppendLine("- " + step.Module.Title + " · " + (CaPreflight.Problem(project, step.Module.Id, generatedAt)
                    ?? "Preflight released for the current configuration."));
        foreach (var hierarchy in LabHierarchies.All(design).Where(item => !item.IsPrimary))
            builder.AppendLine("- " + hierarchy.Title + ": " + LabCaNames.Root(project, hierarchy.Number) + " on " + (cas.FirstOrDefault(c => c.Identity.Target == new CaTarget(hierarchy.Family, CaTier.Root))?.Identity.Host ?? hierarchy.RootHost)
                + " and " + LabCaNames.Issuing(project, hierarchy.Number) + " on " + (cas.FirstOrDefault(c => c.Identity.Target == new CaTarget(hierarchy.Family, CaTier.Issuing))?.Identity.Host ?? hierarchy.IssuingHost) + ", "
                + LabCa.Describe(hierarchy.KeyAlgorithm) + " (" + hierarchy.KeyAlgorithm + ").");
        var on = LabDesigner.Capabilities.Where(item => LabDesigner.Has(item.Id, design)).Select(item => item.Title).ToList();
        builder.AppendLine("- Capabilities: " + (on.Count == 0 ? "none" : string.Join(", ", on)));
        foreach (var group in LabFirewall.Groups(design))
            builder.AppendLine("- " + group.Title + " ports: " + string.Join(", ", group.Ports.Select(port => port.Protocol + " " + port.Port)));
        var answers = project.Answers
            .Where(answer => !answer.QuestionId.StartsWith("checklist-", StringComparison.Ordinal))
            .ToList();
        if (answers.Count == 0)
        {
            builder.AppendLine("- Design answers: none");
        }
        else
        {
            builder.AppendLine("- Design answer history (includes inherited defaults and superseded values)");
            foreach (var answer in answers)
                builder.AppendLine("  - " + answer.QuestionId + ": " + answer.Value + " (" + answer.Provenance + ")");
        }

        if (LabScenarios.Of(design) is { } started && LabScenarios.Progress(project, journey) is { Count: > 0 } lessons)
        {
            builder.AppendLine();
            builder.AppendLine("## What this lab teaches");
            builder.AppendLine();
            builder.AppendLine(started.Title + ": " + lessons.Count(item => item.State == LessonState.Learned) + " of " + lessons.Count
                + " learned. A lesson is learned when the steps that teach it are recorded.");
            builder.AppendLine();
            foreach (var lesson in lessons)
            {
                builder.AppendLine(lesson.State switch
                {
                    LessonState.Learned => "- [x] " + lesson.Lesson.Text + " Learned in " + string.Join(", ", lesson.StepTitles) + ".",
                    LessonState.Open => "- [ ] " + lesson.Lesson.Text + " Taught in " + string.Join(", ", lesson.StepTitles) + ".",
                    _ => "- [ ] " + lesson.Lesson.Text + " Not in this design: the steps that teach it were removed."
                });
            }
        }

        builder.AppendLine();
        builder.AppendLine("## Steps");
        builder.AppendLine();
        builder.AppendLine("Only the steps this design needs are listed, by phase: design, build, then the tests. This report is the document phase. A step stays waiting until every step it depends on is recorded.");
        var phase = "";
        foreach (var step in OrderedByPhase(journey))
        {
            var stepPhase = JourneyPlanner.PhaseOf(step.Module);
            if (stepPhase != phase)
            {
                phase = stepPhase;
                builder.AppendLine();
                builder.AppendLine("### " + JourneyPlanner.PhaseTitle(phase));
                builder.AppendLine();
            }

            var status = step.Availability switch
            {
                ModuleAvailability.Recorded => "Recorded",
                ModuleAvailability.Waiting => "Waiting",
                ModuleAvailability.InPlace => LabInPlace.Label + ". " + LabInPlace.Evidence(project, step.Module.Id).Text,
                _ => "Active"
            };
            var latest = JourneyPlanner.LatestProgress(project, step.Module.Id);
            if (latest is { Mark: ModuleMark.Open, Reason: { Length: > 0 } reason })
                status += " (reopened: " + reason + ")";
            else if (step.Availability == ModuleAvailability.Recorded && latest is not null)
                status += " " + Utc(latest.At) + " UTC";
            var recordedNote = includeNotes && step.Availability == ModuleAvailability.Recorded
                ? latest?.Note
                : null;
            var ratification = step.Availability == ModuleAvailability.Recorded
                ? latest?.Ratification ?? LabRatification.Current(project, step.Module.Id)
                : LabRatification.Current(project, step.Module.Id);
            builder.AppendLine("- " + step.Module.Title + " — " + status
                + (ratification is not null ? " [" + LabRatification.Describe(ratification) + "]" : "")
                + (recordedNote is { Length: > 0 } note ? " Note: " + note : ""));
        }

        if (LabSeals.ReportLines(project, journey) is { Count: > 0 } sealLines)
        {
            builder.AppendLine();
            builder.AppendLine("## Ceremony seals");
            builder.AppendLine();
            foreach (var line in sealLines)
                builder.AppendLine("- " + line);
        }

        if (LabNotes.Count(project) > 0 || project.Notes.Count > 0)
        {
            builder.AppendLine();
            builder.AppendLine("## Notes and issues");
            builder.AppendLine();
            if (!includeNotes)
                builder.AppendLine(LabNotes.LeftOut(project));
            else
                Notes(builder, project, journey);
        }

        builder.AppendLine();
        builder.AppendLine("## Journal");
        builder.AppendLine();
        builder.AppendLine("Oldest first. Planned is the design. Generated is a script Foundry copied and did not run. Operator-attested is what someone recorded. Checked is an imported file. Note is what someone wrote. Notes are not evidence.");
        builder.AppendLine();
        var journal = LabJournal.Build(project, journey, includeNotes);
        if (journal.Count == 0)
            builder.AppendLine("Nothing has been copied, recorded, or imported yet.");
        for (var index = 0; index < journal.Count; index++)
        {
            var entry = journal[index];
            builder.AppendLine((index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + ". "
                + LabJournal.Stamp(entry.At) + " UTC — " + entry.Label + ". " + entry.Text);
        }

        if (LabAdvisor.Chosen(design) is { Count: > 0 } tested)
        {
            builder.AppendLine();
            builder.AppendLine("## Use cases and their tests");
            builder.AppendLine();
            builder.AppendLine("Each use case the lab was built for, how much of it the lab builds, and the steps that test it.");
            builder.AppendLine();
            foreach (var line in UseCaseTests(tested, journey))
                builder.AppendLine(line);
        }

        builder.AppendLine();
        builder.AppendLine("## Scripts");
        builder.AppendLine();
        if (project.ScriptArtifacts.Count == 0)
        {
            builder.AppendLine("No script has been kept in this lab.");
        }
        else
        {
            builder.AppendLine("Scripts kept in this lab. " + ProductName + " does not run them. Compare each SHA-256 with Get-FileHash on the server before you run it:");
            foreach (var artifact in project.ScriptArtifacts)
                builder.AppendLine("- " + artifact.RelativePath
                    + (artifact.Sha256 is { Length: > 0 } hash ? " (SHA-256 " + hash + ")" : " (no hash recorded)")
                    + (artifact.SupersededAt is { } replaced ? " — replaced " + Utc(replaced) + " UTC" : ""));
        }

        builder.AppendLine();
        builder.AppendLine("## Observations");
        builder.AppendLine();
        var skippedReadiness = ObservationStore.Assumed(project)
            && project.Observations.All(item => item.ModuleId != ObservationStore.ReadinessModule);
        var skippedCheck = ObservationStore.CheckAssumed(project)
            && project.Observations.All(item => item.ModuleId != ObservationStore.DirectoryCheckModule);
        var currentObservations = project.Observations.Where(ObservationStore.IsCurrent).ToList();
        if (currentObservations.Count == 0)
            builder.AppendLine("No readiness or directory check observation has been imported.");
        if (skippedReadiness)
            builder.AppendLine("Readiness collection was skipped, and the servers were assumed to match the design.");
        if (skippedCheck)
            builder.AppendLine("The directory check was skipped, and the domain was assumed to match the target.");
        if (currentObservations.Count > 0)
        {
            builder.AppendLine("Observations are read-only files the engineer ran and imported. Blockers and notes are " + ProductName + "'s evaluation of those files. They are not decisions.");
            builder.AppendLine();
            foreach (var observation in currentObservations)
            {
                builder.AppendLine("- " + ObservationStore.Describe(observation)
                    + ", observed " + Utc(observation.ObservedAt) + " UTC"
                    + ", status " + (observation.Status ?? "not evaluated")
                    + (observation.Synthetic ? ", synthetic" : "")
                    + (string.IsNullOrWhiteSpace(observation.TargetDomain) ? "" : ", target " + observation.TargetDomain));
                foreach (var blocker in observation.Blockers)
                    builder.AppendLine("  - Blocker: " + blocker);
                foreach (var note in observation.Notes)
                    builder.AppendLine("  - Note: " + note);
            }
        }

        if (project.Ceremonies.Count > 0)
        {
            builder.AppendLine();
            builder.AppendLine("## Ceremonies");
            builder.AppendLine();
            builder.AppendLine("Operator-attested ceremony sheets. Foundry did not watch the ceremony and did not fetch any transcript. " + LabCeremony.NoSecretsNotice);
            foreach (var ceremony in project.Ceremonies)
            {
                var stepTitle = journey.FirstOrDefault(step => step.Module.Id == ceremony.ModuleId)?.Module.Title ?? ceremony.ModuleId;
                var mechanism = LabCeremony.MechanismInfo(LabCeremony.EffectiveMechanism(ceremony));
                builder.AppendLine();
                builder.AppendLine("### " + LabCeremony.Title(ceremony.Kind) + " — " + stepTitle);
                builder.AppendLine();
                builder.AppendLine("- Protection mode: " + LabCeremony.DescribeMode(ceremony) + " (" + mechanism.Title + ")");
                foreach (var advisory in LabCeremony.Advisories(ceremony, design, project))
                    builder.AppendLine("- Advisory: " + advisory);
                if (ceremony.Started is { Length: > 0 } ceremonyStarted)
                    builder.AppendLine("- Timing: started " + ceremonyStarted + (ceremony.Ended is { Length: > 0 } ceremonyEnded ? ", ended " + ceremonyEnded : ""));
                if (ceremony.People.Count > 0)
                {
                    builder.AppendLine("- Participants:");
                    foreach (var person in ceremony.People)
                    {
                        var extra = string.Join(", ", new[] { person.Affiliation, person.Attestation }.Where(part => !string.IsNullOrWhiteSpace(part)));
                        builder.AppendLine("  - " + person.Name + " (" + LabCeremony.RoleLabel(person.Role) + ")" + (extra.Length > 0 ? " — " + extra : ""));
                    }
                }

                if (ceremony.Checks.Count > 0)
                {
                    builder.AppendLine("- Checklist:");
                    foreach (var check in ceremony.Checks)
                        builder.AppendLine("  - [" + (check.Done ? "x" : " ") + "] " + check.Text);
                }

                if (ceremony.PhysicalSecurity is { } phys)
                {
                    var sInfo = LabCeremony.StorageArrangementInfoOf(phys.StorageArrangement);
                    builder.AppendLine("- Physical security & custody (" + sInfo.ShortTitle + "): " + sInfo.ProceduralVsEnforcedNote);
                    if (phys.PrimaryLocation is { Length: > 0 } loc)
                        builder.AppendLine("  - Storage location: " + loc);
                    if (phys.AccessRestrictions is { Length: > 0 } access)
                        builder.AppendLine("  - Access restrictions: " + access);
                    if (phys.FacilityControls.Count > 0)
                        builder.AppendLine("  - Facility controls: " + string.Join("; ", phys.FacilityControls.Select(LabCeremony.FacilityControlLabel)));
                    if (phys.Notes is { Length: > 0 } pNotes)
                        builder.AppendLine("  - Physical notes: " + pNotes);
                }

                if (ceremony.Envelopes.Count > 0)
                {
                    builder.AppendLine("- Sealed envelopes (identifiers only):");
                    foreach (var env in ceremony.Envelopes)
                    {
                        var details = new List<string> { env.ComponentLabel, "custodian " + env.Custodian };
                        if (env.SealId is { Length: > 0 } seal)
                            details.Add("seal " + seal);
                        if (env.StorageLocation is { Length: > 0 } loc)
                            details.Add("location " + loc);
                        if (env.MediaType is { Length: > 0 } media)
                            details.Add("media " + media);
                        if (env.SealedAt is { Length: > 0 } at)
                            details.Add("sealed " + at);
                        if (env.Witness is { Length: > 0 } w)
                            details.Add("witness " + w);
                        builder.AppendLine("  - " + env.EnvelopeId + ": " + string.Join(", ", details));
                    }
                }

                if (ceremony.CustodyTransfers.Count > 0)
                {
                    builder.AppendLine("- Chain-of-custody transfers:");
                    foreach (var transfer in ceremony.CustodyTransfers)
                    {
                        var details = new List<string> { transfer.At, transfer.ItemId, transfer.FromPerson + " → " + transfer.ToPerson };
                        if (transfer.Witness is { Length: > 0 } w)
                            details.Add("witness " + w);
                        if (transfer.SealChecked is { Length: > 0 } seal)
                            details.Add("seal: " + seal);
                        if (transfer.Location is { Length: > 0 } loc)
                            details.Add("location: " + loc);
                        if (transfer.Purpose is { Length: > 0 } purpose)
                            details.Add("purpose: " + purpose);
                        builder.AppendLine("  - " + string.Join(" · ", details));
                    }
                }

                if (ceremony.Recovery is { } recovery)
                {
                    builder.AppendLine("- Recovery exercise: " + LabCeremony.ExerciseStatusLabel(recovery.ExerciseStatus)
                        + (recovery.ExerciseDate is { Length: > 0 } exDate ? " (" + exDate + ")" : ""));
                    if (recovery.ExerciseParticipants is { Length: > 0 } exPeople)
                        builder.AppendLine("  - Participants: " + exPeople);
                    if (recovery.SealsReplaced is { Length: > 0 } seals)
                        builder.AppendLine("  - Seals verified/replaced: " + seals);
                    if (recovery.Outcome is { Length: > 0 } outcome)
                        builder.AppendLine("  - Outcome: " + outcome);
                    if (recovery.Procedure is { Length: > 0 } proc)
                        builder.AppendLine("  - Procedure: " + proc.Replace("\r", "", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal));
                }

                if (ceremony.Exceptions is { Length: > 0 } exceptions)
                    builder.AppendLine("- Exceptions: " + exceptions);
                if (ceremony.TranscriptHash is { Length: > 0 } hash)
                    builder.AppendLine("- Transcript hash (operator-entered): " + hash);
                if (ceremony.EvidenceSha256 is { Length: > 0 } evidence)
                    builder.AppendLine("- Imported ceremony file SHA-256: " + evidence);
            }
        }

        var used = new SortedSet<string>(StringComparer.Ordinal);
        if (Assurance.Evaluate(project) is { } checklist)
        {
            builder.AppendLine();
            builder.AppendLine("## Preset checklist");
            builder.AppendLine();
            builder.AppendLine("Preset: " + Assurance.Title(checklist.Profile) + ". " + checklist.Summary + ".");
            builder.AppendLine("Recommended is " + ProductName + " guidance. Design is what the answers configure. Verified is what an imported read-only file showed; "
                + "a control the engineer only marked done in a guide, or one no " + ProductName + " check reads, says so.");
            builder.AppendLine();
            foreach (var item in checklist.Asked)
            {
                builder.AppendLine("- " + item.Control.Title);
                builder.AppendLine("  - Recommended: " + item.Recommendation
                    + (item.Control.CitationIds.Count > 0 ? " (cites " + string.Join(", ", item.Control.CitationIds) + ")" : ""));
                builder.AppendLine("  - Design: " + Assurance.Label(item.Configured) + ". " + item.ConfiguredText);
                builder.AppendLine("  - Verified: " + Assurance.Label(item.Verified) + (item.VerifiedText.Length > 0 ? ". " + item.VerifiedText : "."));
                foreach (var id in item.Control.CitationIds)
                    used.Add(id);
            }
        }

        if (used.Count > 0)
        {
            builder.AppendLine();
            builder.AppendLine("## Citations");
            builder.AppendLine();
            foreach (var id in used)
            {
                var citation = citations.FirstOrDefault(item => item.Id == id);
                builder.AppendLine(citation is null
                    ? "- " + id
                    : "- " + citation.Title + " (" + citation.Id + "): " + citation.GuideId + " " + citation.GuideVersion + ", " + citation.Chapter + " #" + citation.Anchor + ", " + citation.StatementKind);
            }
        }

        return builder.ToString();
    }

    private static string Utc(DateTimeOffset at) => at.ToUniversalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    private static string Blank(string value) => string.IsNullOrWhiteSpace(value) ? "(not provided)" : value.Trim();
}
