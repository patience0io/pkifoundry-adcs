using System.Globalization;
using System.Text;

namespace PkiFoundryAdcs.Domain;

/// <summary>
/// One self-contained HTML report and runbook. Text is encoded before it is placed. The page script only switches
/// sections and copies command blocks; without it, every section is visible on the page, which is what print uses.
/// Nothing is loaded from the network.
/// </summary>
public static class LabRecordHtml
{
    public static string Encode(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        return text.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal);
    }

    public static string Write(
        string template,
        LabProject project,
        IReadOnlyList<Citation> citations,
        DateTimeOffset generatedAt,
        IReadOnlyList<PlannedModule> journey,
        string? contentRoot = null,
        bool includeNotes = true)
    {
        var design = DesignAnswers.Latest(project.Answers);
        var synthetic = project.Observations.Any(item => ObservationStore.IsCurrent(item) && item.Synthetic);
        var ceremonies = project.Ceremonies;
        var scorecard = LabScorecard.Evaluate(project, journey, generatedAt);
        var runbook = LabRunbook.Build(project, journey, contentRoot, generatedAt, includeNotes);

        var tokens = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Title"] = Encode(project.Name),
            ["Generated"] = Encode(LabJournal.Stamp(generatedAt) + " UTC · " + ReportWriter.ProductName + " " + ProjectOverviews.AppVersion),
            ["ScoreHeadline"] = Encode(scorecard.Score + " / " + scorecard.MaxScore),
            ["ScoreBand"] = Encode(scorecard.Band),
            ["BannerHtml"] = synthetic
                ? "<div class=\"lab-banner\">Synthetic data. A step recorded on a labeled fixture was not checked on a real server.</div>"
                : "",
            ["SummaryHtml"] = Summary(project, design, journey, scorecard, runbook),
            ["ScorecardHtml"] = (scorecard.Hardened != null ? scorecard.Hardened.Html + "<h2>General posture</h2>" : "") + Scorecard(scorecard),
            ["RunbookHtml"] = Runbook(runbook),
            ["DesignHtml"] = "<h3>Effective CA configuration</h3><ul>"
                + string.Concat(CaState.All(project, generatedAt).Select(c => "<li>" + Encode(c.Summary) + "</li>"))
                + "</ul>" + (LabDesigner.Architecture(design) == LabPresets.Custom ? ""
                    : "<p>" + Encode(LabCompatibility.For(design, project.Hardened?.Design.Scope).Summary) + "</p>")
                + Design(project, design, citations, journey),
            ["JournalHtml"] = Notes(project, journey, includeNotes) + Journal(project, journey, includeNotes),
            ["ScriptsHtml"] = Scripts(project, runbook),
            ["EvidenceHtml"] = Evidence(project),
            ["CeremonyNav"] = ceremonies.Count == 0 ? "" : "<button type=\"button\" data-page=\"ceremonies\">Ceremonies</button>",
            ["CeremoniesHtml"] = ceremonies.Count == 0 ? "" : "<section id=\"page-ceremonies\" class=\"lab-page\"><h2>Ceremonies</h2>" + Ceremonies(project, design, ceremonies, journey) + "</section>"
        };
        return Fill(template, tokens);
    }

    public static string Fill(string template, IReadOnlyDictionary<string, string> tokens)
    {
        var result = template;
        foreach (var token in tokens.OrderByDescending(item => item.Key.Length))
            result = result.Replace("{" + token.Key + "}", token.Value, StringComparison.Ordinal);
        return result;
    }

    private static string Summary(
        LabProject project,
        IReadOnlyDictionary<string, string> design,
        IReadOnlyList<PlannedModule> journey,
        LabScorecardResult scorecard,
        LabRunbookDocument runbook)
    {
        var recorded = journey.Count(step => step.Availability == ModuleAvailability.Recorded);
        var plan = LabInventory.Plan(project);
        var domain = DirectoryTarget.Domain(project);
        var html = new StringBuilder();
        html.Append("<p class=\"lab-lead\">").Append(Encode(project.Organization.Length == 0 ? "No organization named." : project.Organization));
        if (project.Scope.Length > 0)
            html.Append(" · ").Append(Encode(project.Scope));
        html.Append("</p>");

        if (scorecard.Comparable)
            Posture(html, scorecard);
        else
            html.Append("<div class=\"lab-card\"><strong>This lab so far</strong><p>").Append(Encode(LabStops.Describe(scorecard.Parts))).Append(".</p><p class=\"lab-note\">")
                .Append(Encode(LabScorecard.NotComparedYet)).Append("</p></div>");

        html.Append("<div class=\"lab-tiles\">");
        Tile(html, "Architecture", LabDesigner.Title(LabDesigner.Architecture(design)));
        Tile(html, "Key", DesignAnswers.LabKeyAlgorithm(design) is { } key ? LabCa.Describe(key) : "Not chosen");
        Tile(html, "Hosting", LabEnvironment.HostingInfo(LabEnvironment.Hosting(design)).ShortTitle);
        Tile(html, "Connectivity", LabEnvironment.ConnectivityInfo(LabEnvironment.Connectivity(design)).ShortTitle);
        Tile(html, "Hierarchies", string.Join(" + ", LabHierarchies.All(design).Select(h => h.ChainLabel)));
        Tile(html, "Machines", plan.ToBuild.Count.ToString(CultureInfo.InvariantCulture));
        Tile(html, "Domain", domain ?? "None");
        Tile(html, "Recorded", recorded + " of " + journey.Count);
        Tile(html, "Bundled scripts", runbook.Scripts.Count.ToString(CultureInfo.InvariantCulture));
        html.Append("</div>");

        Suggestions(html, "Still to do in this lab", scorecard.StillToDo, open: true);
        if (scorecard.Comparable)
            Suggestions(html, LabScorecard.ProductionHeading, scorecard.ForProduction, open: false);

        html.Append("<p class=\"lab-note\">Foundry writes scripts and guides. It does not run them. A recorded step is what the operator attested. An imported file is checked only as far as its contents.</p>");
        return html.ToString();
    }

    /// <summary>The score ring and the pillars.</summary>
    private static void Posture(StringBuilder html, LabScorecardResult scorecard)
    {
        // SVG radial gauge + 6-pillar bars
        var radius = 58.0;
        var circumference = 2.0 * Math.PI * radius;
        var dashOffset = circumference * (1.0 - Math.Clamp(scorecard.Score, 0, 100) / 100.0);
        var strokeColor = scorecard.Score >= 85 ? "#059669" : scorecard.Score >= 70 ? "#0F5C5A" : scorecard.Score >= 45 ? "#D97706" : "#DC2626";
        html.Append("<div class=\"lab-score-hero\">");
        html.Append("<div class=\"lab-gauge\">");
        html.Append("<svg viewBox=\"0 0 140 140\" role=\"img\" aria-label=\"PKI Security Posture ")
            .Append(scorecard.Score).Append(" out of 100\">")
            .Append("<circle cx=\"70\" cy=\"70\" r=\"58\" fill=\"none\" stroke=\"#E5E7EB\" stroke-width=\"12\" />")
            .Append("<circle cx=\"70\" cy=\"70\" r=\"58\" fill=\"none\" stroke=\"").Append(strokeColor)
            .Append("\" stroke-width=\"12\" stroke-linecap=\"round\" transform=\"rotate(-90 70 70)\" stroke-dasharray=\"")
            .Append(circumference.ToString("F1", CultureInfo.InvariantCulture))
            .Append("\" stroke-dashoffset=\"")
            .Append(dashOffset.ToString("F1", CultureInfo.InvariantCulture))
            .Append("\" />")
            .Append("<text x=\"70\" y=\"68\" text-anchor=\"middle\" font-size=\"30\" font-weight=\"700\" fill=\"#0F172A\">")
            .Append(scorecard.Score).Append("</text>")
            .Append("<text x=\"70\" y=\"88\" text-anchor=\"middle\" font-size=\"12\" fill=\"#5C6570\">out of 100</text>")
            .Append("</svg>");
        html.Append("<span class=\"lab-band\">").Append(Encode(scorecard.Band)).Append("</span>");
        html.Append("</div>");

        html.Append("<div>");
        html.Append("<p style=\"margin:0 0 8px;font-size:13.5px;color:#334155;\"><strong>").Append(Encode(scorecard.Summary)).Append("</strong></p>");
        if (!string.IsNullOrWhiteSpace(scorecard.DisasterResiliencyVerdict))
            html.Append("<p style=\"margin:0 0 8px;padding:8px 12px;border-radius:6px;background:#f0fdfa;border:1px solid #99f6e4;color:#115e59;font-size:12.5px;\"><strong>Disaster Resiliency:</strong> ").Append(Encode(scorecard.DisasterResiliencyVerdict)).Append("</p>");
        if (!string.IsNullOrWhiteSpace(scorecard.ValidityAdvisory))
            html.Append("<p style=\"margin:0 0 10px;padding:8px 12px;border-radius:6px;background:#fffbeb;border:1px solid #fcd34d;color:#92400e;font-size:12px;\"><strong>CA Validity / NIST IR 8547:</strong> ").Append(Encode(scorecard.ValidityAdvisory)).Append("</p>");
        html.Append("<div class=\"lab-pillars\">");
        foreach (var pillar in scorecard.Pillars)
        {
            var cls = pillar.Percent >= 80 ? "strong" : pillar.Percent >= 45 ? "partial" : "gap";
            html.Append("<div class=\"lab-pillar-row\">")
                .Append("<div class=\"lab-pillar-head\"><span>").Append(Encode(pillar.Name)).Append("</span><span>")
                .Append(pillar.Earned).Append(" / ").Append(pillar.Max).Append(" (").Append(pillar.Percent).Append("%)</span></div>")
                .Append("<div class=\"lab-bar\"><div class=\"lab-bar-fill ").Append(cls).Append("\" style=\"width:").Append(pillar.Percent).Append("%\"></div></div>")
                .Append("</div>");
        }

        html.Append("</div></div></div>");
    }

    private static void Suggestions(StringBuilder html, string heading, IReadOnlyList<ScoreItem> items, bool open)
    {
        if (items.Count == 0)
            return;
        html.Append(open ? "<details open><summary><strong>" : "<details><summary><strong>").Append(Encode(heading)).Append("</strong> · ").Append(items.Count).Append("</summary>");
        foreach (var rec in items)
            html.Append("<div class=\"lab-card rec-card\">")
                .Append("<div style=\"display:flex;justify-content:space-between;gap:8px;align-items:center;margin-bottom:4px;\">")
                .Append("<strong>").Append(Encode(rec.Title)).Append("</strong>")
                .Append("<span class=\"lab-pill-warn\">+").Append(rec.Max - rec.Earned).Append(" points · ").Append(Encode(rec.Category)).Append("</span>")
                .Append("</div>")
                .Append("<div style=\"font-size:13px;color:#334155;\">").Append(Encode(rec.NextTime)).Append("</div>")
                .Append("</div>");
        html.Append("</details>");
    }

    private static string Scorecard(LabScorecardResult scorecard)
    {
        var html = new StringBuilder();
        html.Append("<div class=\"lab-boundary\"><strong>Scoring model:</strong> ")
            .Append(Encode(scorecard.Summary))
            .Append(" Scores evaluate configured PKI architecture, cryptography, private key protection (distinguishing Online Issuing CAs from air-gapped Offline Root CAs), revocation, disaster resiliency, Tier 0 hardening, ceremony governance, and verified completion. Software KSP labs never receive HSM hardware credit.</div>");

        if (scorecard.PenaltyPoints > 0 && !string.IsNullOrWhiteSpace(scorecard.PenaltyReason))
        {
            html.Append("<div class=\"lab-boundary\" style=\"background:#FEF2F2;border-color:#FECACA;color:#991B1B;margin-top:10px\"><strong>Online CA Software Key Exfiltration Deduction (-")
                .Append(scorecard.PenaltyPoints)
                .Append(" pts &middot; base ").Append(scorecard.BaseScore).Append(" &rarr; ").Append(scorecard.Score)
                .Append("):</strong> ").Append(Encode(scorecard.PenaltyReason)).Append("</div>");
        }

        html.Append("<div class=\"lab-boundary\" style=\"margin-top:10px\"><strong>Note · ")
            .Append(Encode(LabKeyStorage.AuthorCommentaryTitle))
            .Append(".</strong> ")
            .Append(Encode(LabKeyStorage.OnHostTitle)).Append(": ").Append(Encode(LabKeyStorage.OnHostBody)).Append(" ")
            .Append(Encode(LabKeyStorage.OffHostTitle)).Append(": ").Append(Encode(LabKeyStorage.OffHostBody)).Append(" ")
            .Append(Encode(LabKeyStorage.OnlineTitle)).Append(": ").Append(Encode(LabKeyStorage.OnlineBody)).Append(" ")
            .Append(Encode(LabKeyStorage.OfflineTitle)).Append(": ").Append(Encode(LabKeyStorage.OfflineBody))
            .Append("</div>");

        foreach (var pillar in scorecard.Pillars)
        {
            html.Append("<h3>").Append(Encode(pillar.Name)).Append(" · ").Append(pillar.Earned).Append(" / ").Append(pillar.Max)
                .Append(" pts (").Append(pillar.Percent).Append("%)</h3>");
            html.Append("<table class=\"lab-table\"><thead><tr><th style=\"width:24%\">Control</th><th style=\"width:11%\">Status</th><th style=\"width:9%\">Points</th><th style=\"width:28%\">Current Lab State</th><th style=\"width:28%\">What to Consider Next Time</th></tr></thead><tbody>");
            foreach (var item in pillar.Items)
            {
                var (pillCls, label) = item.Status switch
                {
                    ScoreStatus.Strong => ("lab-pill-ok", "Strong"),
                    ScoreStatus.Partial => ("lab-pill-warn", "Partial"),
                    _ => ("lab-pill-gap", "Gap")
                };
                html.Append("<tr><td><strong>").Append(Encode(item.Title)).Append("</strong></td>")
                    .Append("<td><span class=\"").Append(pillCls).Append("\">").Append(label).Append("</span></td>")
                    .Append("<td>").Append(item.Earned).Append(" / ").Append(item.Max).Append("</td>")
                    .Append("<td>").Append(Encode(item.CurrentState)).Append("</td>")
                    .Append("<td>").Append(item.NextTime is null ? "<span class=\"lab-k\">Met</span>" : Encode(item.NextTime)).Append("</td></tr>");
            }

            html.Append("</tbody></table>");
        }

        return html.ToString();
    }

    private static string Runbook(LabRunbookDocument runbook)
    {
        var html = new StringBuilder();
        string? lastGroup = null;
        foreach (var step in runbook.Steps)
        {
            if (!string.Equals(lastGroup, step.GroupTitle, StringComparison.Ordinal))
            {
                lastGroup = step.GroupTitle;
                html.Append("<h3>").Append(Encode(step.GroupTitle)).Append("</h3>");
            }

            var (statusCls, statusText) = step.Availability switch
            {
                ModuleAvailability.Recorded => ("lab-pill-ok", "✓ Recorded" + (step.RecordedAt is { } at ? " · " + LabJournal.Stamp(at) + " UTC" : "")),
                ModuleAvailability.InPlace => ("lab-pill-warn", LabInPlace.Label),
                ModuleAvailability.Active => ("lab-pill-warn", "Active"),
                _ => ("lab-pill-muted", "Pending")
            };

            html.Append("<article class=\"lab-step-card\">");
            html.Append("<div class=\"lab-step-head\"><div class=\"lab-step-title\">")
                .Append(step.Number).Append(". ").Append(Encode(step.Title))
                .Append("</div><span class=\"").Append(statusCls).Append("\">").Append(Encode(statusText)).Append("</span></div>");

            html.Append("<div class=\"lab-meta\">");
            html.Append("<span class=\"lab-pill-muted\">").Append(Encode(step.Phase)).Append("</span>");
            foreach (var t in step.Targets)
                html.Append("<span class=\"lab-pill\">").Append(Encode(t)).Append("</span>");
            if (!string.IsNullOrWhiteSpace(step.ScriptBundlePath))
                html.Append("<span class=\"lab-pill-muted\"><code>").Append(Encode(step.ScriptBundlePath)).Append("</code></span>");
            html.Append("</div>");

            if (!string.IsNullOrWhiteSpace(step.Concept))
                html.Append("<p class=\"lab-note\">").Append(Encode(step.Concept)).Append("</p>");
            else if (!string.IsNullOrWhiteSpace(step.Summary))
                html.Append("<p class=\"lab-note\">").Append(Encode(step.Summary)).Append("</p>");

            if (!string.IsNullOrWhiteSpace(step.RatificationText))
                html.Append("<div class=\"lab-boundary\"><strong>Witness ratification:</strong> ").Append(Encode(step.RatificationText)).Append("</div>");
            if (!string.IsNullOrWhiteSpace(step.OperatorNote))
                html.Append("<p style=\"font-size:12.5px;margin:4px 0 8px;\"><strong>Operator note:</strong> ").Append(Encode(step.OperatorNote)).Append("</p>");
            if (!string.IsNullOrWhiteSpace(step.ScriptSha256))
                html.Append("<p style=\"font-size:11.5px;color:#5C6570;margin:2px 0 8px;\">Script SHA-256: <code>").Append(Encode(step.ScriptSha256)).Append("</code></p>");

            foreach (var cmd in step.Commands)
            {
                html.Append("<div class=\"lab-cmd\"><div class=\"lab-cmd-bar\"><span>")
                    .Append(Encode(cmd.Label))
                    .Append("</span><button type=\"button\" class=\"lab-copy-btn\">Copy</button></div><pre><code>")
                    .Append(Encode(cmd.Command))
                    .Append("</code></pre>");
                if (!string.IsNullOrWhiteSpace(cmd.Note))
                    html.Append("<div class=\"lab-cmd-note\">").Append(Encode(cmd.Note)).Append("</div>");
                html.Append("</div>");
            }

            html.Append("</article>");
        }

        return html.ToString();
    }

    private static void Tile(StringBuilder html, string label, string value)
    {
        html.Append("<div class=\"lab-tile\"><div class=\"lab-k\">").Append(Encode(label)).Append("</div><div class=\"lab-v\">").Append(Encode(value)).Append("</div></div>");
    }

    private static string Design(LabProject project, IReadOnlyDictionary<string, string> design, IReadOnlyList<Citation> citations, IReadOnlyList<PlannedModule> journey)
    {
        var html = new StringBuilder();
        var plan = LabInventory.Plan(project);
        if (LabSetup.Existing(design) && design.ContainsKey(LabSetup.ExistingDns)) html.Append("<p>").Append(Encode(LabSetup.ManualNetworkNote)).Append("</p>");
        if (design.ContainsKey(LabSetup.Intent)) html.Append("<p>").Append(Encode(LabSetup.Purpose(design))).Append("</p>");
        if (LabStops.Parts(journey, design) is { Count: > 0 } stops)
            html.Append("<p>Stopping points: ").Append(Encode(LabStops.Describe(stops))).Append("</p>");
        if (LabTimes.Worked(project) is { } worked)
            html.Append("<p>Time recorded: ").Append(Encode(LabRootCeremony.Duration(worked))).Append(", without breaks over an hour.</p>");
        if (LabScenarios.Of(design) is { } scenario)
            html.Append("<p>Started from ").Append(Encode(scenario.Title)).Append(", a ready-made lab.</p>");
        if (LabAdvisor.Chosen(design) is { Count: > 0 } useCases)
        {
            html.Append("<p>Use cases: ").Append(Encode(LabAdvisor.Titles(useCases))).Append("</p>");
            foreach (var deviation in LabAdvisor.Deviations(design))
                html.Append("<p>Changed from the recommendation: ").Append(Encode(deviation.Text)).Append("</p>");
        }

        if (plan.Machines.Count > 0)
        {
            html.Append("<h3>Machine Inventory</h3>");
            html.Append("<table class=\"lab-table\"><thead><tr><th>Hostname</th><th>Role</th><th>Operating System</th><th>Fixed IP</th><th>Network / TPM</th></tr></thead><tbody>");
            foreach (var m in plan.Machines)
            {
                var net = (m.Offline ? "Offline (air-gapped)" : m.DomainJoined ? "Domain-joined" : "Workgroup")
                    + (m.NeedsTpm ? " · vTPM" : "");
                html.Append("<tr><td><code>").Append(Encode(m.Name)).Append("</code></td><td>")
                    .Append(Encode(m.Title)).Append("</td><td>")
                    .Append(Encode(m.Os)).Append("</td><td><code>")
                    .Append(Encode(m.KnownAddress ?? "—")).Append("</code></td><td>")
                    .Append(Encode(net)).Append("</td></tr>");
            }

            html.Append("</tbody></table>");
        }

        var matrix = LabTemplates.Plan(project, plan);
        if (matrix.Count > 0)
        {
            html.Append("<h3>Certificate Template Publishing Matrix</h3>");
            html.Append("<table class=\"lab-table\"><thead><tr><th>Template Name</th><th>Published On CA</th><th>CA Chain</th><th>Subject Key &amp; Provider</th><th>Purpose</th></tr></thead><tbody>");
            foreach (var r in matrix)
            {
                html.Append("<tr><td><strong>").Append(Encode(r.TemplateName)).Append("</strong></td><td><code>")
                    .Append(Encode(r.TargetCa)).Append("</code></td><td>")
                    .Append(Encode(r.CaChain)).Append("</td><td>")
                    .Append(Encode(r.SubjectKey + " · " + r.Provider)).Append("</td><td>")
                    .Append(Encode(r.Purpose)).Append("</td></tr>");
            }

            html.Append("</tbody></table>");
        }

        var envHost = LabEnvironment.HostingInfo(LabEnvironment.Hosting(design));
        var envConn = LabEnvironment.ConnectivityInfo(LabEnvironment.Connectivity(design));
        html.Append("<h3>Environment &amp; Preparation</h3>");
        html.Append("<p>Hosting: <strong>").Append(Encode(envHost.Title)).Append("</strong> · Connectivity posture: <strong>").Append(Encode(envConn.Title))
            .Append("</strong> · Working directory: <code>").Append(Encode(LabWorkspace.Folder(project))).Append("</code>")
            .Append(LabWorkspace.UseDataDisk(project) ? " (with " + LabWorkspace.DataDiskGb(project.HyperVHost) + " GB D:\\ data disk)" : "")
            .Append(".</p>");
        html.Append("<p class=\"lab-note\">").Append(Encode(envConn.OperationalBoundary)).Append(' ').Append(Encode(LabEnvironment.RootCaIsolationReminder)).Append("</p>");
        if (plan.ToBuild.Any(machine => machine.Offline))
        {
            html.Append("<p class=\"lab-note\"><strong>Offline activation (optional in short labs):</strong> ")
                .Append(Encode(LabEnvironment.OfflineActivationSummary)).Append(' ')
                .Append(Encode(LabEnvironment.MemberActivationNote)).Append("</p>");
        }
        if (project.EnvironmentPrep is { Media.Count: > 0 } prep)
        {
            html.Append("<h4>Media &amp; Template Provenance (operator-attested)</h4>");
            html.Append("<table class=\"lab-table\"><thead><tr><th>Kind</th><th>Label</th><th>Source</th><th>Path / File</th><th>SHA-256</th><th>Build</th><th>Notes</th></tr></thead><tbody>");
            foreach (var item in prep.Media)
            {
                html.Append("<tr><td>").Append(Encode(LabEnvironment.MediaKindLabel(item.Kind))).Append("</td><td>")
                    .Append(Encode(item.Label)).Append("</td><td>")
                    .Append(Encode(item.Source ?? "")).Append("</td><td><code>")
                    .Append(Encode(item.PathOrFile ?? "")).Append("</code></td><td><code>")
                    .Append(Encode(item.Sha256 ?? "")).Append("</code></td><td>")
                    .Append(Encode(item.BuildVersion ?? "")).Append("</td><td>")
                    .Append(Encode(item.Notes ?? "")).Append("</td></tr>");
            }

            html.Append("</tbody></table>");
        }

        if (project.StepRatifications.Count > 0 || LabRatification.IsRequired(project))
        {
            html.Append("<h3>Witnessed Build-Step Ratifications</h3>");
            html.Append("<p class=\"lab-note\">Mode: <strong>")
                .Append(LabRatification.IsRequired(project) ? "Required per build/test step" : "Optional")
                .Append("</strong>. Operator and independent witness names are operator-recorded; Foundry does not verify human identities.</p>");
            if (project.StepRatifications.Count == 0)
            {
                html.Append("<p>No build or test steps have been ratified yet.</p>");
            }
            else
            {
                html.Append("<table class=\"lab-table\"><thead><tr><th>Step</th><th>Operator</th><th>Witness</th><th>Role</th><th>Ratified (UTC)</th><th>Note</th></tr></thead><tbody>");
                foreach (var r in project.StepRatifications)
                {
                    var title = journey.FirstOrDefault(s => s.Module.Id == r.ModuleId)?.Module.Title ?? r.ModuleId;
                    html.Append("<tr><td>").Append(Encode(title)).Append("</td><td>")
                        .Append(Encode(r.OperatorName)).Append("</td><td>")
                        .Append(Encode(r.WitnessName)).Append("</td><td>")
                        .Append(Encode(LabCeremony.RoleLabel(r.WitnessRole))).Append("</td><td>")
                        .Append(Encode(r.RatifiedAt.ToUniversalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture))).Append("</td><td>")
                        .Append(Encode(r.Note ?? "")).Append("</td></tr>");
                }
                html.Append("</tbody></table>");
            }
        }

        if (LabSeals.ReportLines(project, journey) is { Count: > 0 } sealLines)
        {
            html.Append("<h3>Ceremony seals</h3>");
            html.Append("<p class=\"lab-note\"><strong>").Append(Encode(sealLines[0])).Append("</strong> ")
                .Append(Encode(sealLines[1])).Append("</p><ul>");
            foreach (var line in sealLines.Skip(2))
                html.Append("<li>").Append(Encode(line)).Append("</li>");
            html.Append("</ul>");
        }

        html.Append("<h3>Design answer history</h3><p>Includes inherited defaults and superseded values.</p><ul>");
        var answers = project.Answers.Where(answer => !answer.QuestionId.StartsWith("checklist-", StringComparison.Ordinal)).ToList();
        if (answers.Count == 0)
            html.Append("<li>None yet.</li>");
        foreach (var answer in answers)
            html.Append("<li><code>").Append(Encode(answer.QuestionId)).Append("</code> ").Append(Encode(answer.Value)).Append(" <span class=\"lab-k\">").Append(Encode(answer.Provenance)).Append("</span></li>");
        html.Append("</ul>");

        if (Assurance.Evaluate(project) is { } checklist)
        {
            html.Append("<h3>Preset Checklist</h3><p>").Append(Encode(Assurance.Title(checklist.Profile) + ". " + checklist.Summary + ".")).Append("</p><ul>");
            foreach (var item in checklist.Asked)
            {
                html.Append("<li><strong>").Append(Encode(item.Control.Title)).Append("</strong>");
                html.Append("<div>Recommended: ").Append(Encode(item.Recommendation)).Append("</div>");
                html.Append("<div>Design: ").Append(Encode(Assurance.Label(item.Configured) + ". " + item.ConfiguredText)).Append("</div>");
                html.Append("<div>Verified: ").Append(Encode(Assurance.Label(item.Verified) + (item.VerifiedText.Length > 0 ? ". " + item.VerifiedText : "."))).Append("</div>");
                html.Append("</li>");
            }

            html.Append("</ul>");
            var used = checklist.Asked.SelectMany(item => item.Control.CitationIds).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            if (used.Count > 0)
            {
                html.Append("<h3>Citations</h3><ul>");
                foreach (var id in used)
                {
                    var citation = citations.FirstOrDefault(item => item.Id == id);
                    html.Append("<li>").Append(citation is null
                        ? Encode(id)
                        : Encode(citation.Title + " (" + citation.Id + "): " + citation.GuideId + " " + citation.GuideVersion)).Append("</li>");
                }

                html.Append("</ul>");
            }
        }

        if (LabScenarios.Of(design) is { } started && LabScenarios.Progress(project, journey) is { Count: > 0 } lessons)
        {
            html.Append("<h3>What this lab teaches</h3><ul>");
            foreach (var lesson in lessons)
                html.Append("<li>").Append(lesson.State == LessonState.Learned ? "Learned. " : "Open. ").Append(Encode(lesson.Lesson.Text)).Append("</li>");
            html.Append("</ul>");
        }

        return html.ToString();
    }

    private static string Notes(LabProject project, IReadOnlyList<PlannedModule> journey, bool includeNotes)
    {
        if (LabNotes.Count(project) == 0 && project.Notes.Count == 0)
            return "";
        var html = new StringBuilder("<h3>Notes and issues</h3>");
        if (!includeNotes)
            return html.Append("<p>").Append(Encode(LabNotes.LeftOut(project))).Append("</p><h3>Journal</h3>").ToString();
        html.Append("<p>Written by people during the lab. Names are not verified, and notes are not evidence.</p>");
        foreach (var (heading, notes) in LabNotes.Sections(project))
        {
            html.Append("<h4>").Append(Encode(heading)).Append("</h4><ul>");
            foreach (var note in notes)
            {
                var title = note.ModuleId.Length == 0 ? "The lab" : journey.FirstOrDefault(step => step.Module.Id == note.ModuleId)?.Module.Title ?? note.ModuleId;
                var where = LabNotes.Where(note);
                html.Append("<li><strong>").Append(Encode(title)).Append("</strong> <span class=\"lab-k\">")
                    .Append(Encode((where.Length > 0 ? where + " · " : "") + LabJournal.Stamp(note.At) + " UTC" + LabNotes.By(note.Author)
                        + (LabNotes.IsAfterCloseout(project, note) ? " · added after closeout" : ""))).Append("</span>");
                if (note.Text is { } text)
                    html.Append("<div style=\"white-space:pre-wrap\">").Append(Encode(text)).Append("</div>");
                if (LabNotes.State(note) is { Length: > 0 } state && !note.IsOpenIssue)
                    html.Append("<div style=\"white-space:pre-wrap\"><em>").Append(Encode(state)).Append("</em></div>");
                html.Append("</li>");
            }

            html.Append("</ul>");
        }

        return html.Append("<h3>Journal</h3>").ToString();
    }

    private static string Journal(LabProject project, IReadOnlyList<PlannedModule> journey, bool includeNotes)
    {
        var entries = LabJournal.Build(project, journey, includeNotes);
        if (entries.Count == 0)
            return "<p>Nothing has been copied, recorded, or imported yet.</p>";
        var html = new StringBuilder();
        html.Append("<ol class=\"lab-journal\">");
        foreach (var entry in entries)
        {
            html.Append("<li><span class=\"lab-pill\">").Append(Encode(entry.Label)).Append("</span> ");
            html.Append("<span class=\"lab-k\">").Append(Encode(LabJournal.Stamp(entry.At))).Append(" UTC</span> ");
            html.Append(Encode(entry.Text)).Append("</li>");
        }

        html.Append("</ol>");
        return html.ToString();
    }

    private static string Scripts(LabProject project, LabRunbookDocument runbook)
    {
        var html = new StringBuilder();
        html.Append("<p>Exporting the report bundles <strong>every applicable script for this design</strong> under <code>scripts/</code> (even if not manually downloaded during individual steps), together with <code>scripts/SHA256SUMS.txt</code>. Compare each SHA-256 with <code>Get-FileHash</code> on the server before running it.</p>");

        if (runbook.Scripts.Count > 0)
        {
            html.Append("<h3>Complete Lab Script Bundle (" + runbook.Scripts.Count + " scripts)</h3>");
            html.Append("<table class=\"lab-table\"><thead><tr><th>Bundled File</th><th>Used By</th><th>SHA-256</th><th>Status</th></tr></thead><tbody>");
            foreach (var s in runbook.Scripts)
            {
                html.Append("<tr><td><code>").Append(Encode(s.BundlePath)).Append("</code></td><td>")
                    .Append(Encode(string.Join(", ", s.StepTitles))).Append("</td><td><code>")
                    .Append(Encode(s.Sha256 ?? "Computed on export")).Append("</code></td><td>")
                    .Append(s.WasCopiedInLab ? "<span class=\"lab-pill-ok\">Copied during lab</span>" : "<span class=\"lab-pill-muted\">Bundled on export</span>")
                    .Append("</td></tr>");
            }

            html.Append("</tbody></table>");
        }

        if (project.ScriptArtifacts.Count > 0)
        {
            html.Append("<h3>In-Lab Artifact History</h3><ul>");
            foreach (var artifact in project.ScriptArtifacts)
            {
                var replaced = artifact.SupersededAt is { } at ? " Replaced " + LabJournal.Stamp(at) + " UTC." : " Current.";
                html.Append("<li><code>").Append(Encode(artifact.RelativePath)).Append("</code> SHA-256 ")
                    .Append(Encode(artifact.Sha256 ?? "not recorded")).Append(Encode(replaced)).Append("</li>");
            }

            html.Append("</ul>");
        }

        if (project.HostPrepared?.ScriptSha256 is { Length: > 0 } hostHash)
            html.Append("<p>The VM script saved on the " + (LabEnvironment.Hosting(project) == LabEnvironment.HostingVmware ? "VMware Workstation" : "Hyper-V") + " host is SHA-256 <code>").Append(Encode(hostHash)).Append("</code>.</p>");
        return html.ToString();
    }

    private static string Evidence(LabProject project)
    {
        if (project.Observations.Count == 0)
            return "<p>No readiness or directory check file has been imported.</p>";
        var html = new StringBuilder();
        html.Append("<p>These are files the operator imported. Blockers and notes are Foundry's reading of the file. They are not decisions.</p><ul>");
        foreach (var observation in project.Observations)
        {
            var replaced = observation.SupersededAt is { } at ? " Replaced " + LabJournal.Stamp(at) + " UTC." : "";
            html.Append("<li>").Append(Encode(ObservationStore.Describe(observation) + replaced)).Append("<ul>");
            foreach (var blocker in observation.Blockers)
                html.Append("<li>Blocker: ").Append(Encode(blocker)).Append("</li>");
            foreach (var note in observation.Notes)
                html.Append("<li>Note: ").Append(Encode(note)).Append("</li>");
            html.Append("</ul></li>");
        }

        html.Append("</ul>");
        return html.ToString();
    }

    private static string Ceremonies(LabProject project, IReadOnlyDictionary<string, string> design, IReadOnlyList<Ceremony> ceremonies, IReadOnlyList<PlannedModule> journey)
    {
        var html = new StringBuilder();
        html.Append("<p>Each sheet is what the operator typed. Foundry did not watch the ceremony and did not fetch the transcript.</p>");
        html.Append("<div class=\"lab-boundary\"><strong>No secret material:</strong> ").Append(Encode(LabCeremony.NoSecretsNotice)).Append("</div>");
        foreach (var ceremony in ceremonies)
        {
            var title = journey.FirstOrDefault(step => step.Module.Id == ceremony.ModuleId)?.Module.Title ?? ceremony.ModuleId;
            var mode = LabCeremony.EffectiveMode(ceremony);
            var modeInfo = LabCeremony.ModeInfo(mode);
            var mechanism = LabCeremony.EffectiveMechanism(ceremony);
            var mechInfo = LabCeremony.MechanismInfo(mechanism);
            var caName = LabCa.IsCaStep(ceremony.ModuleId) || LabCa.IsPublishing(ceremony.ModuleId)
                ? LabCa.CaName(project, ceremony.ModuleId)
                : LabCaNames.Root(project);

            html.Append("<article class=\"lab-card\"><h3>").Append(Encode(LabCeremony.Title(ceremony.Kind))).Append(" · ").Append(Encode(title)).Append("</h3>");
            html.Append("<div class=\"lab-meta\">");
            html.Append("<span class=\"lab-pill\">").Append(Encode(LabCeremony.DescribeMode(ceremony))).Append("</span>");
            html.Append("<span class=\"lab-pill-muted\">").Append(Encode(mechInfo.Title)).Append("</span>");
            if (ceremony.PhysicalSecurity is { StorageArrangement: { Length: > 0 } stArr })
                html.Append("<span class=\"lab-pill-muted\">").Append(Encode(LabCeremony.StorageArrangementInfoOf(stArr).ShortTitle)).Append("</span>");

            if (ceremony.Envelopes.Count > 0)
                html.Append("<span class=\"lab-pill-muted\">").Append(Encode(ceremony.Envelopes.Count + (ceremony.Envelopes.Count == 1 ? " sealed envelope" : " sealed envelopes"))).Append("</span>");
            if (ceremony.Recovery?.ExerciseStatus is { Length: > 0 } exStatus && exStatus != LabCeremony.ExerciseNotRun)
                html.Append("<span class=\"lab-pill-muted\">Recovery exercise: ").Append(Encode(LabCeremony.ExerciseStatusLabel(exStatus))).Append("</span>");
            html.Append("</div>");

            html.Append("<p class=\"lab-note\">").Append(Encode(modeInfo.TechnicalReality)).Append("</p>");
            foreach (var advisory in LabCeremony.Advisories(ceremony, design, project))
                html.Append("<div class=\"lab-warn\">").Append(Encode(advisory)).Append("</div>");

            if (ceremony.People.Count > 0)
            {
                html.Append("<h4>Participants &amp; Witness Attestations</h4>");
                if (ceremony.People.Any(person => !string.IsNullOrWhiteSpace(person.Affiliation) || !string.IsNullOrWhiteSpace(person.Attestation)))
                {
                    html.Append("<table class=\"lab-table\"><thead><tr><th>Name</th><th>Role</th><th>Affiliation</th><th>Attestation</th></tr></thead><tbody>");
                    foreach (var person in ceremony.People)
                    {
                        html.Append("<tr><td>").Append(Encode(person.Name)).Append("</td><td>")
                            .Append(Encode(LabCeremony.RoleLabel(person.Role))).Append("</td><td>")
                            .Append(Encode(person.Affiliation ?? "")).Append("</td><td>")
                            .Append(Encode(person.Attestation ?? "")).Append("</td></tr>");
                    }

                    html.Append("</tbody></table>");
                }
                else
                {
                    html.Append("<ul>");
                    foreach (var person in ceremony.People)
                        html.Append("<li>").Append(Encode(person.Name)).Append(" · ").Append(Encode(LabCeremony.RoleLabel(person.Role))).Append("</li>");
                    html.Append("</ul>");
                }
            }

            if (ceremony.Started is { Length: > 0 } started)
                html.Append("<p>Started ").Append(Encode(started)).Append(ceremony.Ended is { Length: > 0 } ended ? ", ended " + Encode(ended) : "").Append(".</p>");
            if (ceremony.Checks.Count > 0)
            {
                html.Append("<h4>Checklist</h4><ul>");
                foreach (var check in ceremony.Checks)
                    html.Append("<li>").Append(check.Done ? "Done. " : "Open. ").Append(Encode(check.Text)).Append("</li>");
                html.Append("</ul>");
            }

            if (ceremony.PhysicalSecurity is { } phys)
            {
                var sInfo = LabCeremony.StorageArrangementInfoOf(phys.StorageArrangement);
                html.Append("<h4>Physical Security &amp; Custody Controls</h4>");
                html.Append("<div class=\"lab-boundary\"><strong>").Append(Encode(sInfo.Title)).Append(":</strong> ")
                    .Append(Encode(sInfo.ProceduralVsEnforcedNote)).Append("</div>");
                html.Append("<ul>");
                if (phys.PrimaryLocation is { Length: > 0 } loc)
                    html.Append("<li><strong>Primary location / safe:</strong> ").Append(Encode(loc)).Append("</li>");
                if (phys.AccessRestrictions is { Length: > 0 } access)
                    html.Append("<li><strong>Access restrictions:</strong> ").Append(Encode(access)).Append("</li>");
                if (phys.FacilityControls.Count > 0)
                    html.Append("<li><strong>Facility controls:</strong> ").Append(Encode(string.Join(", ", phys.FacilityControls.Select(LabCeremony.FacilityControlLabel)))).Append("</li>");
                if (phys.Notes is { Length: > 0 } pNotes)
                    html.Append("<li><strong>Notes:</strong> ").Append(Encode(pNotes)).Append("</li>");
                html.Append("</ul>");
            }

            if (ceremony.Envelopes.Count > 0)
            {
                html.Append("<h4>Sealed Envelopes &amp; Distinct Storage Locations</h4>");
                html.Append("<table class=\"lab-table\"><thead><tr><th>Envelope ID</th><th>Component / Share</th><th>Custodian</th><th>Seal ID</th><th>Media</th><th>Storage Location</th><th>Sealed At</th><th>Witness</th></tr></thead><tbody>");
                foreach (var env in ceremony.Envelopes)
                {
                    html.Append("<tr><td><code>").Append(Encode(env.EnvelopeId)).Append("</code></td><td>")
                        .Append(Encode(env.ComponentLabel)).Append("</td><td>")
                        .Append(Encode(env.Custodian)).Append("</td><td><code>")
                        .Append(Encode(env.SealId ?? "")).Append("</code></td><td>")
                        .Append(Encode(env.MediaType ?? "")).Append("</td><td>")
                        .Append(Encode(env.StorageLocation ?? "")).Append("</td><td>")
                        .Append(Encode(env.SealedAt ?? "")).Append("</td><td>")
                        .Append(Encode(env.Witness ?? "")).Append("</td></tr>");
                }

                html.Append("</tbody></table>");
                html.Append("<details class=\"lab-details\"><summary>Printable sealed-envelope labels</summary><div class=\"lab-env-grid\">");
                foreach (var env in ceremony.Envelopes)
                {
                    html.Append("<div class=\"lab-env\"><div class=\"lab-env-head\"><span><code>").Append(Encode(env.EnvelopeId)).Append("</code></span><span>")
                        .Append(Encode(env.ComponentLabel)).Append("</span></div>");
                    html.Append("<div><strong>CA:</strong> ").Append(Encode(caName)).Append(" · ").Append(Encode(LabCeremony.DescribeMode(ceremony))).Append("</div>");
                    html.Append("<div><strong>Custodian:</strong> ").Append(Encode(env.Custodian)).Append("</div>");
                    html.Append("<div><strong>Seal ID:</strong> <code>").Append(Encode(env.SealId ?? "—")).Append("</code></div>");
                    html.Append("<div><strong>Location:</strong> ").Append(Encode(env.StorageLocation ?? "—")).Append("</div>");
                    if (env.SealedAt is { Length: > 0 } sealedAt)
                        html.Append("<div><strong>Sealed:</strong> ").Append(Encode(sealedAt)).Append(env.Witness is { Length: > 0 } w ? " (witness: " + Encode(w) + ")" : "").Append("</div>");
                    html.Append("<div class=\"lab-env-warn\">Do not write password, secret component, share, or key on exterior</div></div>");
                }

                html.Append("</div></details>");
            }

            if (ceremony.CustodyTransfers.Count > 0)
            {
                html.Append("<h4>Chain-of-Custody Transfers</h4>");
                html.Append("<table class=\"lab-table\"><thead><tr><th>When</th><th>Item / Envelope</th><th>From</th><th>To</th><th>Witness</th><th>Seal Verification</th><th>Location &amp; Purpose</th></tr></thead><tbody>");
                foreach (var transfer in ceremony.CustodyTransfers)
                {
                    var lp = string.Join(" — ", new[] { transfer.Location, transfer.Purpose }.Where(part => !string.IsNullOrWhiteSpace(part)));
                    html.Append("<tr><td>").Append(Encode(transfer.At)).Append("</td><td><code>")
                        .Append(Encode(transfer.ItemId)).Append("</code></td><td>")
                        .Append(Encode(transfer.FromPerson)).Append("</td><td>")
                        .Append(Encode(transfer.ToPerson)).Append("</td><td>")
                        .Append(Encode(transfer.Witness ?? "")).Append("</td><td>")
                        .Append(Encode(transfer.SealChecked ?? "")).Append("</td><td>")
                        .Append(Encode(lp)).Append("</td></tr>");
                }

                html.Append("</tbody></table>");
            }

            if (ceremony.Recovery is { } recovery)
            {
                html.Append("<h4>Recovery Procedure &amp; Recovery Exercise</h4>");
                if (recovery.Procedure is { Length: > 0 } proc)
                    html.Append("<div class=\"lab-pre\">").Append(Encode(proc)).Append("</div>");
                html.Append("<ul>");
                html.Append("<li>Exercise status: <strong>").Append(Encode(LabCeremony.ExerciseStatusLabel(recovery.ExerciseStatus))).Append("</strong>");
                if (recovery.ExerciseDate is { Length: > 0 } exDate)
                    html.Append(" (").Append(Encode(exDate)).Append(")");
                html.Append("</li>");
                if (recovery.ExerciseParticipants is { Length: > 0 } exPeople)
                    html.Append("<li>Exercise participants: ").Append(Encode(exPeople)).Append("</li>");
                if (recovery.SealsReplaced is { Length: > 0 } seals)
                    html.Append("<li>Seals verified / replaced: ").Append(Encode(seals)).Append("</li>");
                if (recovery.Outcome is { Length: > 0 } outcome)
                    html.Append("<li>Outcome: ").Append(Encode(outcome)).Append("</li>");
                html.Append("</ul>");
            }

            if (ceremony.Exceptions is { Length: > 0 } exceptions)
                html.Append("<p>Exceptions: ").Append(Encode(exceptions)).Append("</p>");
            if (ceremony.TranscriptHash is { Length: > 0 } hash)
                html.Append("<p>Transcript hash the operator entered: <code>").Append(Encode(hash)).Append("</code></p>");
            if (ceremony.EvidenceSha256 is { Length: > 0 } evidence)
                html.Append("<p>Imported file SHA-256 <code>").Append(Encode(evidence)).Append("</code>.</p>");
            html.Append("</article>");
        }

        html.Append("<details class=\"lab-details\"><summary>Key protection concepts &amp; Windows/AD CS technical boundaries</summary>");
        html.Append("<table class=\"lab-table\"><thead><tr><th>Concept</th><th>What it means</th><th>Windows / Software AD CS reality</th><th>Typical enforcement</th></tr></thead><tbody>");
        foreach (var row in LabCeremony.ConceptComparisons)
        {
            html.Append("<tr><td><strong>").Append(Encode(row.Concept)).Append("</strong></td><td>")
                .Append(Encode(row.WhatItMeans)).Append("</td><td>")
                .Append(Encode(row.SoftwareAdcsReality)).Append("</td><td>")
                .Append(Encode(row.TypicalEnforcement)).Append("</td></tr>");
        }

        html.Append("</tbody></table></details>");
        return html.ToString();
    }
}
