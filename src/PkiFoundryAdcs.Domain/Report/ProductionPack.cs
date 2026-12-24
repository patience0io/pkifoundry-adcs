using System.Globalization;
using System.Text;

namespace PkiFoundryAdcs.Domain;

/// <summary>
/// The production preparation pack (ADR 037): the intended design beside what the lab rehearsed, drafts to review, a
/// ceremony kit, and what is still open. It is written to the lab folder. It holds no deployment scripts and approves
/// nothing. Every user string is HTML-encoded and nothing loads from the network.
/// </summary>
public static class ProductionPack
{
    public const string PackFile = "production-pack.html";
    public const string KitFile = "ceremony-kit.html";

    /// <summary>One thing left to do before production, and why it is on the list.</summary>
    public sealed record OpenItem(string Kind, string Text);

    /// <summary>The files of the pack, by name.</summary>
    public static IReadOnlyList<(string Name, string Text)> Files(JourneyCatalog catalog, LabProject project, DateTimeOffset now)
    {
        var plan = project.Production ?? throw new InvalidOperationException("The lab has no production plan.");
        var files = new List<(string, string)> { (PackFile, Pack(catalog, project, plan, now)), (KitFile, Kit(catalog, project, plan, now)) };
        for (var chain = 1; chain <= ProductionPlans.ChainCount(plan); chain++)
        {
            foreach (var tier in ProductionPlans.Tiers(plan))
                files.Add((PolicyName(tier, chain), Policy(plan, tier, chain)));
        }

        return files;
    }

    /// <summary>
    /// Writes the pack into a new folder under the lab's, so an earlier pack that someone marked up is never replaced.
    /// Returns the folder.
    /// </summary>
    public static string Write(string projectPath, JourneyCatalog catalog, LabProject project, DateTimeOffset now)
    {
        var files = Files(catalog, project, now);
        var directory = Path.GetDirectoryName(Path.GetFullPath(projectPath))!;
        var home = Path.Combine(directory, ProjectArtifacts.OwnsFolder(projectPath) ? "production" : "production-" + project.Id);
        var stamp = now.ToString("yyyy-MM-dd-HHmmss", CultureInfo.InvariantCulture);
        var folder = Path.Combine(home, stamp);
        for (var number = 2; Directory.Exists(folder); number++)
            folder = Path.Combine(home, stamp + "-" + number.ToString(CultureInfo.InvariantCulture));
        Directory.CreateDirectory(folder);
        foreach (var (name, text) in files)
            File.WriteAllText(Path.Combine(folder, name), text, new UTF8Encoding(false));
        return folder;
    }

    /// <summary>What is still open, most basic first: undecided, conflicting, not rehearsed, then issues.</summary>
    public static IReadOnlyList<OpenItem> OpenItems(JourneyCatalog catalog, LabProject project, ProductionPlan plan)
    {
        var results = ProductionPlans.Compare(catalog, project, plan);
        var items = new List<OpenItem>();
        items.AddRange(results.Where(item => !item.Decided).Select(item => new OpenItem("Not decided", Name(item))));
        items.AddRange(ProductionPlans.Conflicts(plan).Select(text => new OpenItem("Conflict", text)));
        items.AddRange(results.Where(item => item is { Decided: true, State: Rehearsal.NotRehearsed })
            .Select(item => new OpenItem("Not rehearsed", Name(item) + ": " + item.Question.Label(item.Value) + ". " + item.Detail)));
        var titles = Titles(catalog);
        items.AddRange(LabNotes.OpenIssues(project).Select(note => new OpenItem("Open issue", titles(note.ModuleId) + ": " + note.Text)));
        items.AddRange(project.Notes.Where(note => note is { Issue: true, Accepted: true, IsRemoved: false })
            .Select(note => new OpenItem("Accepted, not fixed", titles(note.ModuleId) + ": " + note.Text + (note.Resolution is { Length: > 0 } why ? " (" + why + ")" : ""))));
        return items;
    }

    public static string Name(PlanResult item) => item.Question.Group is ProductionPlans.GroupDesign or ProductionPlans.GroupPublishing or ProductionPlans.GroupCeremony or ProductionPlans.GroupOperations
        ? item.Question.Title
        : item.Question.Group + ", " + LowerFirst(item.Question.Title);

    public static string State(Rehearsal state) => state switch
    {
        Rehearsal.AsIntended => "Rehearsed as intended",
        Rehearsal.Differently => "Rehearsed differently",
        _ => "Not rehearsed"
    };

    private static string LowerFirst(string text) => text.StartsWith("CRL", StringComparison.Ordinal) ? text : char.ToLowerInvariant(text[0]) + text[1..];

    private static Func<string, string> Titles(JourneyCatalog catalog) =>
        id => catalog.Modules.FirstOrDefault(module => module.Id == id)?.Title ?? "The whole lab";

    private static string Pack(JourneyCatalog catalog, LabProject project, ProductionPlan plan, DateTimeOffset now)
    {
        var journey = JourneyPlanner.Plan(catalog, project);
        var results = ProductionPlans.Compare(catalog, project, plan);
        var open = OpenItems(catalog, project, plan);
        var titles = Titles(catalog);
        var html = Start("Production preparation pack", project, now);

        Section(html, "Open items");
        html.Append("<p>").Append(Enc(open.Count == 0
            ? "Nothing is open here. That is not an approval: your own review still decides."
            : open.Count + (open.Count == 1 ? " item is" : " items are") + " open. Give each one an owner and a date.")).AppendLine("</p>");
        if (open.Count > 0)
            Table(html, ["Why", "Item", "Owner", "Date"], open.Select(item => new[] { item.Kind, item.Text, "", "" }));
        End(html);

        Section(html, "Intended design");
        html.Append("<p>").Append(Enc(plan.Source == ProductionPlan.FromAssess
            ? "This plan started from an assessment of an existing PKI."
            : "This plan started as a copy of the lab.")).Append(' ');
        html.Append(Enc(string.Join(", ", new[] { Rehearsal.AsIntended, Rehearsal.Differently, Rehearsal.NotRehearsed }
            .Select(state => results.Count(item => item.State == state) + " " + State(state).ToLowerInvariant())) + ".")).AppendLine("</p>");
        html.AppendLine("<p class=\"muted\">Rehearsed means the lab step that does it is recorded. A step that was only planned, or stated as already in place, was not rehearsed.</p>");
        foreach (var group in results.GroupBy(item => item.Question.Group))
        {
            html.Append("<h3>").Append(Enc(group.Key)).AppendLine("</h3>");
            Table(html, ["Decision", "Intended", "Reason", "In the lab"], group.Select(item => new[]
            {
                item.Question.Title,
                item.Question.Label(item.Value),
                item.Reason ?? (item.Decided ? "No reason given" : ""),
                State(item.State) + ". " + item.Detail
            }));
        }

        End(html);

        Section(html, "Recovery results");
        var recovery = new[] { "lab-ca-backup", "lab-auto-backup", "lab-disaster-resiliency" }.Where(id => journey.Any(step => step.Module.Id == id)).ToList();
        if (recovery.Count == 0)
            html.AppendLine("<p>This lab has no backup or recovery step, so nothing was restored.</p>");
        else
            Table(html, ["Step", "Result", "Time", "What happened"], recovery.Select(id =>
            {
                var done = JourneyPlanner.RecordedIds(project).Contains(id);
                var exercise = project.Ceremonies.LastOrDefault(item => item.ModuleId == id && item.Recovery is not null)?.Recovery;
                var status = LabCeremony.ExerciseStatuses.FirstOrDefault(item => item.Id == exercise?.ExerciseStatus).Label;
                var issues = project.Notes.Where(note => note.ModuleId == id && note is { Issue: true, IsRemoved: false }).Select(note => "Issue: " + note.Text);
                return new[]
                {
                    titles(id),
                    (done ? "Recorded" : "Not rehearsed") + (status is null ? "" : ". Restore exercise: " + LowerFirst(status)),
                    done && Took(project, id) is { } took ? LabRootCeremony.Duration(took) : "Not measured",
                    string.Join("\n", new[] { exercise?.Outcome }.Concat(issues).Where(text => !string.IsNullOrWhiteSpace(text)))
                };
            }));
        End(html);

        Section(html, "What we learned");
        var learned = project.Notes.Where(note => note is { Issue: true, Accepted: false, IsRemoved: false, ClosedAt: not null }).ToList();
        if (learned.Count == 0)
            html.AppendLine("<p>No issue was reported and resolved in this lab.</p>");
        else
            Table(html, ["Step", "What went wrong", "What fixed it"], learned.Select(note => new[] { titles(note.ModuleId), note.Text ?? "", note.Resolution ?? "" }));
        End(html);

        Section(html, "In this folder");
        html.Append("<ul><li>").Append(KitFile).AppendLine(": the charter, run sheet, custody log and reset checklist for the real ceremony.</li>");
        html.AppendLine("<li>CAPolicy-*.draft.inf: one draft for each CA. Review it, then rename it to CAPolicy.inf. Windows reads it when the CA is installed and when its certificate is renewed.</li></ul>");
        End(html);
        return Finish(html);
    }

    /// <summary>The part of a real ceremony each rehearsed step stands for.</summary>
    private static readonly (string Title, string[] Steps, string Check)[] RunSheet =
    [
        ("Open the ceremony and agree the charter", [LabSeals.Charter], "Everyone is present. The machine and media are the ones on the inventory."),
        ("Create the root key and certificate", [LabCa.Root, LabCa.EnterpriseRoot], "Read the name, key, validity and hash aloud. Write down the certificate's SHA-256 fingerprint."),
        ("Sign the CA request below the root", [LabRootCeremony.SignStep, LabCa.Enterprise], "Compare the request's name and public key with the paper copy before signing."),
        ("Sign the first CRL", [LabRootCeremony.CrlStep, LabCa.Publishing], "Check the next update date."),
        ("Back up the key and prove the backup", ["lab-ca-backup"], "Restore it, or follow the vendor's check, before the backup is put away."),
        ("Close the ceremony", [LabSeals.Closeout], "Media and tokens are sealed and logged. The machine is off.")
    ];

    private static string Kit(JourneyCatalog catalog, LabProject project, ProductionPlan plan, DateTimeOffset now)
    {
        const string blank = "________________________";
        var times = LabRootCeremony.Times(project, JourneyPlanner.Plan(catalog, project));
        var html = Start("Ceremony kit", project, now);

        Section(html, "1. Charter");
        html.AppendLine("<div class=\"meta-grid\">");
        for (var chain = 1; chain <= ProductionPlans.ChainCount(plan); chain++)
        {
            var id = (string field) => ProductionPlans.CaId(ProductionPlans.Root, chain, field);
            Meta(html, ProductionPlans.CaTitle(ProductionPlans.Root, chain, ProductionPlans.ChainCount(plan)), ProductionPlans.Value(plan, id("name")) ?? blank);
            Meta(html, "Key and validity", (ProductionPlans.Value(plan, id("key")) ?? blank) + (ProductionPlans.Value(plan, id("years")) is { } years ? ", " + years + " years" : ""));
        }

        Meta(html, "Purpose", blank);
        Meta(html, "Location", blank);
        Meta(html, "Date and start time", blank);
        Meta(html, "Approved by", blank);
        html.AppendLine("</div>");
        html.AppendLine("<h3>Roles</h3>");
        Table(html, ["Role", "Name", "Agreed to the charter (signature)"], ProductionPlans.Questions(plan)
            .Where(question => question.Id.StartsWith("role-", StringComparison.Ordinal) && ProductionPlans.Value(plan, question.Id) != ProductionPlans.None)
            .SelectMany(question => (ProductionPlans.Value(plan, question.Id) ?? "").Split([',', ';'], StringSplitOptions.TrimEntries)
                .Select(name => new[] { question.Title, name, "" })), "sig-row");
        End(html);

        Section(html, "2. Run sheet");
        html.Append("<p>").Append(Enc(times.Any(time => time.Took is not null)
            ? "Rehearsed times come from this lab and include breaks." + (project.AllowSoloRatificationDrill ? " One person did a dry run, so allow more time for a team." : " Allow more time: the real one is read aloud and checked.")
            : "This lab measured no ceremony times. Rehearse the ceremony to fill them in.")).AppendLine("</p>");
        Table(html, ["#", "Step", "Rehearsed", "Check", "Start", "End", "Initials"], RunSheet.Select((step, index) => new[]
        {
            (index + 1).ToString(CultureInfo.InvariantCulture),
            step.Title,
            step.Steps.Select(id => times.FirstOrDefault(time => time.ModuleId == id)?.Took).FirstOrDefault(took => took is not null) is { } took ? LabRootCeremony.Duration(took) : "Not measured",
            step.Check,
            "", "", ""
        }));
        html.AppendLine("<h3>Anything that did not go to plan</h3><div class=\"write-box\"></div>");
        End(html);

        Section(html, "3. Custody log");
        html.Append("<div class=\"notice\">").Append(Enc(LabCeremony.NoSecretsNotice)).AppendLine("</div>");
        Table(html, ["Item and serial number", "Seal or envelope number", "From", "To", "Date and time", "Signatures"], Enumerable.Range(0, 8).Select(_ => new[] { "", "", "", "", "", "" }), "sig-row");
        End(html);

        Section(html, "4. Reset checklist");
        html.AppendLine("<p>Use this before the real ceremony if you rehearsed on the laptop, token or HSM you will use for it. A rehearsal key must never become a production key.</p>");
        html.AppendLine("<ul class=\"checklist\">");
        foreach (var line in Reset(plan))
            html.Append("<li><span class=\"box\"></span>").Append(Enc(line)).AppendLine("</li>");
        html.AppendLine("</ul>");
        html.AppendLine("<div class=\"meta-grid\">");
        Meta(html, "Done by, and date", blank);
        Meta(html, "Checked by a second person", blank);
        html.AppendLine("</div>");
        End(html);
        return Finish(html);
    }

    private static IEnumerable<string> Reset(ProductionPlan plan)
    {
        var storage = plan.Decisions.Where(item => item.Id.EndsWith("-storage", StringComparison.Ordinal)).Select(item => item.Value).ToHashSet(StringComparer.Ordinal);
        yield return "Remove the rehearsal root from every trust store it was added to.";
        yield return "Destroy the rehearsal key and every backup, checkpoint, export and transfer disk that holds it.";
        if (storage.Overlaps([nameof(KeyDevice.PhysicalHsm), nameof(KeyDevice.CloudHsm), nameof(KeyDevice.BoundLater)]))
        {
            yield return "Delete the rehearsal key from the HSM or token with the vendor's procedure, then list its keys to confirm that it is gone.";
            yield return "Return the HSM or token to its factory state if the vendor supports it. Set new administrator credentials, PINs and quorum cards. Reuse none from the rehearsal.";
            yield return "Record the device's serial number and firmware version, and check them against the inventory.";
        }

        if (storage.Overlaps([nameof(KeyDevice.PhysicalTpm), nameof(KeyDevice.VirtualTpm)]))
            yield return "Clear the TPM. Save any BitLocker recovery key for that machine first.";
        yield return "Wipe the ceremony machine's disk and install Windows again from media whose hash you checked. Don't restore an image made after the rehearsal.";
        yield return "Copy tools and the reviewed CAPolicy.inf from new media. Don't reuse the rehearsal's files.";
        yield return "Set the clock and time zone, and have a second person check them.";
        yield return "Use new envelopes, seals and forms.";
    }

    public static string PolicyName(string tier, int chain) => "CAPolicy-" + chain.ToString(CultureInfo.InvariantCulture) + "-" + tier + ".draft.inf";

    /// <summary>
    /// A CAPolicy.inf draft from the intended values, in the form the lab's CA scripts write. An undecided value is a
    /// comment, never a guess.
    /// </summary>
    public static string Policy(ProductionPlan plan, string tier, int chain)
    {
        string? Get(string field) => ProductionPlans.Value(plan, ProductionPlans.CaId(tier, chain, field));
        var shape = ProductionPlans.Value(plan, ProductionPlans.Shape);
        var root = tier == ProductionPlans.Root;
        var alone = root && shape == ProductionPlans.OneTier;
        var lines = new List<string>
        {
            "; DRAFT for review. Not checked against your environment. Written by " + ReportWriter.ProductName + ".",
            "; " + ProductionPlans.CaTitle(tier, chain, ProductionPlans.ChainCount(plan)) + ". Rename it to CAPolicy.inf and put it in C:\\Windows before the CA role is configured.",
            "",
            "[Version]",
            "Signature=\"$Windows NT$\"",
            "",
            "[Certsrv_Server]"
        };
        var key = Get("key");
        if (key is null)
            lines.Add("; NOT DECIDED: the key. RenewalKeyLength, CNGHashAlgorithm and AlternateSignatureAlgorithm depend on it.");
        else if (key.StartsWith("ML-DSA", StringComparison.Ordinal))
            lines.Add("; " + key + " renewal keeps the parameter set from the provider, so key length and hash are left out.");
        else
        {
            var size = new string(key.Where(char.IsAsciiDigit).ToArray());
            lines.Add("RenewalKeyLength=" + size);
            lines.Add("CNGHashAlgorithm=" + (key switch { "ECDSA-P384" => "SHA384", "ECDSA-P521" => "SHA512", _ => "SHA256" }));
            lines.Add("AlternateSignatureAlgorithm=0");
        }

        if (Get("years") is { } years)
            lines.AddRange(["RenewalValidityPeriod=Years", "RenewalValidityPeriodUnits=" + years]);
        else
            lines.Add("; NOT DECIDED: RenewalValidityPeriodUnits, in years.");
        if (root && !alone)
        {
            if (Get("crl") is { } weeks)
                lines.AddRange(["CRLPeriod=Weeks", "CRLPeriodUnits=" + weeks]);
            else
                lines.Add("; NOT DECIDED: CRLPeriodUnits, in weeks.");
        }

        lines.AddRange(["CRLDeltaPeriod=Days", "CRLDeltaPeriodUnits=0"]);
        if (alone || (tier == ProductionPlans.Issuing && shape != ProductionPlans.TwoTierStandalone))
            lines.AddRange(["; An enterprise CA then issues nothing until you publish a template.", "LoadDefaultTemplates=0"]);
        if (root)
            lines.AddRange(["", "; Empty on purpose: a root certificate carries no CRL or CA certificate address.", "[CRLDistributionPoint]", "", "[AuthorityInformationAccess]"]);
        if (alone)
            lines.AddRange(["", "[BasicConstraintsExtension]", "PathLength=0", "Critical=True"]);
        else if (root)
            lines.AddRange(["", "[Extensions]", "2.5.29.19 = critical,CA=true"]);
        else
            lines.AddRange(["", "; The CA above sets this CA's path length, and its CRL and CA certificate addresses, when it signs the request.",
                "; To name a certificate policy, uncomment this and use an OID registered to your organization.",
                "; [PolicyStatementExtension]", "; Policies=CaPolicy", ";", "; [CaPolicy]", "; OID=", "; URL="]);
        return string.Join("\r\n", lines) + "\r\n";
    }

    /// <summary>From opening the step's guide to recording it, breaks included.</summary>
    private static TimeSpan? Took(LabProject project, string moduleId)
    {
        var record = JourneyPlanner.LatestProgress(project, moduleId);
        if (record is not { Mark: ModuleMark.Satisfied })
            return null;
        var reopened = project.ModuleProgress.LastOrDefault(entry => entry.ModuleId == moduleId && entry.Mark == ModuleMark.Open)?.At;
        var opened = project.Activity.FirstOrDefault(entry => entry.ModuleId == moduleId && entry.Outcome == "opened" && entry.At <= record.At && (reopened is null || entry.At >= reopened));
        return opened is null ? null : record.At - opened.At;
    }

    private static StringBuilder Start(string title, LabProject project, DateTimeOffset now)
    {
        var html = new StringBuilder();
        html.AppendLine("<!DOCTYPE html>").AppendLine("<html lang=\"en\">").AppendLine("<head>").AppendLine("<meta charset=\"utf-8\">")
            .AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">").AppendLine("<meta name=\"referrer\" content=\"no-referrer\">");
        html.Append("<title>").Append(Enc(title + " · " + project.Name)).AppendLine("</title>");
        html.AppendLine("<style>").AppendLine(CeremonyFormsHtml.Styles).AppendLine("td { white-space: pre-wrap; overflow-wrap: anywhere; }").AppendLine("</style>").AppendLine("</head>").AppendLine("<body>");
        html.Append("<header class=\"sheet-bar\"><div><h1>").Append(Enc(title)).Append("</h1><p>CONFIDENTIAL · ")
            .Append(Enc(project.Name + " · Generated " + LabJournal.Stamp(now) + " UTC by " + ReportWriter.ProductName + " " + ProjectOverviews.AppVersion))
            .AppendLine("</p></div><button type=\"button\" onclick=\"window.print()\">Print</button></header>");
        html.AppendLine("<div class=\"sheet-wrap\">");
        html.Append("<div class=\"notice\"><strong>Confidential.</strong> ").Append(Enc(ProductionPlans.NotApproval)).AppendLine("</div>");
        if (project.Observations.Any(item => item.Synthetic))
            html.AppendLine("<div class=\"solo\">This lab includes labeled sample data. A step recorded on it was not done on a real server.</div>");
        if (project.AllowSoloRatificationDrill)
            html.Append("<div class=\"solo\">").Append(Enc(LabSeals.SoloNotice)).AppendLine("</div>");
        return html;
    }

    private static void Section(StringBuilder html, string title) => html.Append("<section class=\"form-page\"><h2>").Append(Enc(title)).AppendLine("</h2>");

    private static void End(StringBuilder html) => html.AppendLine("</section>");

    private static string Finish(StringBuilder html) => html.AppendLine("</div>").AppendLine("</body>").AppendLine("</html>").ToString();

    private static void Meta(StringBuilder html, string label, string value) =>
        html.Append("<div class=\"meta-cell\"><div class=\"meta-k\">").Append(Enc(label)).Append("</div><div class=\"meta-v\">").Append(Enc(value)).AppendLine("</div></div>");

    private static void Table(StringBuilder html, string[] heads, IEnumerable<string[]> rows, string? rowClass = null)
    {
        html.Append("<table><thead><tr>");
        foreach (var head in heads)
            html.Append(head is "Owner" or "Date" or "Start" or "End" or "From" or "To" ? "<th style=\"min-width:" + (head is "Start" or "End" ? "56" : "104") + "px\">" : "<th>").Append(Enc(head)).Append("</th>");
        html.AppendLine("</tr></thead><tbody>");
        foreach (var row in rows)
        {
            html.Append(rowClass is null ? "<tr>" : "<tr class=\"" + rowClass + "\">");
            foreach (var cell in row)
                html.Append("<td>").Append(Enc(cell)).Append("</td>");
            html.AppendLine("</tr>");
        }

        html.AppendLine("</tbody></table>");
    }

    private static string Enc(string? text) => LabRecordHtml.Encode(text);
}
