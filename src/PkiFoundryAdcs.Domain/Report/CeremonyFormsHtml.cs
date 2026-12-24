using System.Text;

namespace PkiFoundryAdcs.Domain;

/// <summary>
/// Generates a self-contained, offline, print-ready HTML ceremony custody packet:
/// 1) Ceremony &amp; witness attestation form
/// 2) Cut-out sealed-envelope labels (never containing secret values)
/// 3) Chain-of-custody transfer log
/// 4) Recovery procedure &amp; recovery exercise worksheet, with a concise technical-boundaries reference
/// Nothing is loaded from the network, and every user string is HTML-encoded.
/// </summary>
public static class CeremonyFormsHtml
{
    public static string Write(
        LabProject project,
        Ceremony ceremony,
        IReadOnlyList<PlannedModule> journey,
        DateTimeOffset generatedAt)
    {
        var design = DesignAnswers.Latest(project.Answers);
        var mode = LabCeremony.EffectiveMode(ceremony);
        var modeInfo = LabCeremony.ModeInfo(mode);
        var mechanism = LabCeremony.EffectiveMechanism(ceremony);
        var mechInfo = LabCeremony.MechanismInfo(mechanism);
        var stepTitle = journey.FirstOrDefault(step => step.Module.Id == ceremony.ModuleId)?.Module.Title ?? ceremony.ModuleId;
        var caName = LabCa.IsCaStep(ceremony.ModuleId) || LabCa.IsPublishing(ceremony.ModuleId)
            ? LabCa.CaName(project, ceremony.ModuleId)
            : LabCaNames.Root(project);
        var advisories = LabCeremony.Advisories(ceremony, design, project);

        var html = new StringBuilder();
        html.AppendLine("<!DOCTYPE html>");
        html.AppendLine("<html lang=\"en\">");
        html.AppendLine("<head>");
        html.AppendLine("<meta charset=\"utf-8\">");
        html.AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        html.AppendLine("<meta name=\"referrer\" content=\"no-referrer\">");
        html.Append("<title>").Append(Enc(LabCeremony.Title(ceremony.Kind) + ": custody forms · " + project.Name)).AppendLine("</title>");
        html.AppendLine("<style>");
        html.AppendLine(Styles);
        html.AppendLine("</style>");
        html.AppendLine("</head>");
        html.AppendLine("<body>");
        html.AppendLine("<header class=\"sheet-bar\">");
        html.Append("  <div><h1>").Append(Enc(LabCeremony.Title(ceremony.Kind))).Append(" · Printable Custody Packet</h1>");
        html.Append("<p>").Append(Enc(project.Name + " · " + stepTitle + " · Generated " + LabJournal.Stamp(generatedAt) + " UTC by " + ReportWriter.ProductName + " " + ProjectOverviews.AppVersion)).AppendLine("</p></div>");
        html.AppendLine("  <button type=\"button\" onclick=\"window.print()\">Print forms</button>");
        html.AppendLine("</header>");
        html.AppendLine("<div class=\"sheet-wrap\">");

        // Page 1: Ceremony & Witness Attestation Form
        html.AppendLine("<section class=\"form-page\">");
        html.AppendLine("<h2>1. Ceremony &amp; Witness Attestation Sheet</h2>");
        Solo(html, project);
        html.Append("<div class=\"notice\"><strong>No secrets in this document:</strong> ").Append(Enc(LabCeremony.NoSecretsNotice)).AppendLine("</div>");
        html.AppendLine("<div class=\"meta-grid\">");
        Meta(html, "Lab & Organization", project.Name + (project.Organization.Length > 0 ? " (" + project.Organization + ")" : ""));
        Meta(html, "CA / Step", caName + " · " + stepTitle);
        Meta(html, "Protection Mode", LabCeremony.DescribeMode(ceremony) + " (" + modeInfo.Title + ")");
        Meta(html, "Enforcement Mechanism", mechInfo.Title);
        Meta(html, "Started (operator-attested)", ceremony.Started ?? "________________________");
        Meta(html, "Ended (operator-attested)", ceremony.Ended ?? "________________________");
        html.AppendLine("</div>");

        html.Append("<div class=\"boundary\"><strong>Technical reality:</strong> ")
            .Append(Enc(modeInfo.TechnicalReality)).Append(' ')
            .Append(Enc(mechInfo.WindowsAdcsReality)).AppendLine("</div>");

        foreach (var advisory in advisories)
            html.Append("<div class=\"notice\">").Append(Enc(advisory)).AppendLine("</div>");

        html.AppendLine("<h3>Participants, Roles &amp; Witness Attestations</h3>");
        html.AppendLine("<table><thead><tr><th>Name</th><th>Role</th><th>Affiliation</th><th>Attestation / Initials &amp; Time</th><th>Signature</th></tr></thead><tbody>");
        if (ceremony.People.Count > 0)
        {
            foreach (var person in ceremony.People)
            {
                html.Append("<tr class=\"sig-row\"><td>").Append(Enc(person.Name)).Append("</td><td>")
                    .Append(Enc(LabCeremony.RoleLabel(person.Role))).Append("</td><td>")
                    .Append(Enc(person.Affiliation ?? "")).Append("</td><td>")
                    .Append(Enc(person.Attestation ?? "")).Append("</td><td></td></tr>");
            }
        }

        var extraRows = Math.Max(2, 4 - ceremony.People.Count);
        for (var i = 0; i < extraRows; i++)
            html.AppendLine("<tr class=\"sig-row\"><td></td><td></td><td></td><td></td><td></td></tr>");
        html.AppendLine("</tbody></table>");

        html.AppendLine("<h3>Ceremony Checklist (operator-attested)</h3>");
        html.AppendLine("<ul class=\"checklist\">");
        var checks = ceremony.Checks.Count > 0
            ? ceremony.Checks
            : LabCeremony.Checklist(ceremony.Kind, mode, mechanism)
                .Select(item => new CeremonyCheck { Id = item.Id, Text = item.Text, Done = false })
                .ToList();
        foreach (var check in checks)
        {
            html.Append("<li><span class=\"box\">").Append(check.Done ? "✓" : "&nbsp;").Append("</span>")
                .Append(Enc(check.Text)).AppendLine("</li>");
        }

        html.AppendLine("</ul>");

        html.AppendLine("<h3>Transcript SHA-256 Hash (copied from CA)</h3>");
        html.Append("<div class=\"write-box\"><code>").Append(Enc(ceremony.TranscriptHash ?? "")).AppendLine("</code></div>");
        if (ceremony.PhysicalSecurity is { } phys)
        {
            var sInfo = LabCeremony.StorageArrangementInfoOf(phys.StorageArrangement);
            html.AppendLine("<h3>Physical Security &amp; Storage Custody</h3>");
            html.AppendLine("<div class=\"meta-grid\">");
            Meta(html, "Storage Arrangement", sInfo.Title);
            Meta(html, "Primary Location / Safe", phys.PrimaryLocation ?? "________________________");
            Meta(html, "Access Restrictions / Keyholders", phys.AccessRestrictions ?? "________________________");
            Meta(html, "Facility Controls", phys.FacilityControls.Count > 0
                ? string.Join("; ", phys.FacilityControls.Select(LabCeremony.FacilityControlLabel))
                : "None selected (home / virtual lab)");
            html.AppendLine("</div>");
            html.Append("<div class=\"boundary\"><strong>Procedural vs. enforced custody:</strong> ").Append(Enc(sInfo.ProceduralVsEnforcedNote)).AppendLine("</div>");
            if (phys.Notes is { Length: > 0 } pNotes)
                html.Append("<div class=\"write-box\">").Append(Enc(pNotes)).AppendLine("</div>");
        }
        html.AppendLine("<h3>Exceptions &amp; Deviations</h3>");
        html.Append("<div class=\"write-box\">").Append(Enc(ceremony.Exceptions ?? "")).AppendLine("</div>");
        html.AppendLine("<p class=\"muted\">Foundry did not watch this ceremony, did not fetch the transcript, and does not verify signatures.</p>");
        html.AppendLine("</section>");

        // Page 2: Cut-out Sealed-Envelope Labels
        html.AppendLine("<section class=\"form-page\">");
        html.AppendLine("<h2>2. Sealed-Envelope Labels (Cut &amp; Affix to Tamper-Evident Envelopes)</h2>");
        Solo(html, project);
        html.AppendLine("<p class=\"muted\">Place each custodian's secret component, share, or token inside its own tamper-evident envelope before affixing the label. Store each envelope in a distinct secure location.</p>");
        html.AppendLine("<div class=\"label-grid\">");
        var labels = BuildLabelList(ceremony, mode);
        foreach (var env in labels)
        {
            html.AppendLine("<div class=\"env-label\">");
            html.Append("<div class=\"env-head\"><span class=\"env-id\">").Append(Enc(env.EnvelopeId)).Append("</span>")
                .Append("<span class=\"env-comp\">").Append(Enc(env.ComponentLabel)).AppendLine("</span></div>");
            EnvRow(html, "Lab / CA", project.Name + " · " + caName);
            EnvRow(html, "Ceremony", LabCeremony.Title(ceremony.Kind) + " (" + LabCeremony.DescribeMode(ceremony) + ")");
            EnvRow(html, "Custodian", env.Custodian == "(unassigned)" ? "________________________" : env.Custodian);
            EnvRow(html, "Tamper Seal ID", env.SealId ?? "________________________");
            EnvRow(html, "Media Type", env.MediaType ?? "Tamper-evident sealed envelope");
            EnvRow(html, "Storage Location", env.StorageLocation ?? "________________________");
            EnvRow(html, "Date / Time Sealed", env.SealedAt ?? "________________________");
            EnvRow(html, "Sealing Witness", env.Witness ?? "________________________");
            html.AppendLine("<div class=\"env-sign\"><div>Custodian Signature</div><div>Witness Signature</div></div>");
            html.AppendLine("<div class=\"env-warn\">Do not write password, secret component, share, or key on exterior</div>");
            html.AppendLine("</div>");
        }

        html.AppendLine("</div>");
        html.AppendLine("</section>");

        // Page 3: Physical Chain-of-Custody Log
        html.AppendLine("<section class=\"form-page\">");
        html.AppendLine("<h2>3. Physical Chain-of-Custody Log</h2>");
        Solo(html, project);
        html.AppendLine("<p class=\"muted\">Record every custody handoff for sealed envelopes, transfer disks (for example PKITRANSFER), backup media, or HSM tokens. Verify seal identifiers before and after every transfer.</p>");
        html.AppendLine("<table><thead><tr><th>Date / Time</th><th>Item / Envelope ID</th><th>Released By (Name &amp; Init.)</th><th>Received By (Name &amp; Init.)</th><th>Witness</th><th>Seal Verification / New Seal ID</th><th>Location &amp; Purpose</th></tr></thead><tbody>");
        foreach (var transfer in ceremony.CustodyTransfers)
        {
            var locPurpose = string.Join(" — ", new[] { transfer.Location, transfer.Purpose }.Where(part => !string.IsNullOrWhiteSpace(part)));
            html.Append("<tr class=\"sig-row\"><td>").Append(Enc(transfer.At)).Append("</td><td><code>")
                .Append(Enc(transfer.ItemId)).Append("</code></td><td>")
                .Append(Enc(transfer.FromPerson)).Append("</td><td>")
                .Append(Enc(transfer.ToPerson)).Append("</td><td>")
                .Append(Enc(transfer.Witness ?? "")).Append("</td><td>")
                .Append(Enc(transfer.SealChecked ?? "")).Append("</td><td>")
                .Append(Enc(locPurpose)).AppendLine("</td></tr>");
        }

        var blankTransferRows = Math.Max(6, 8 - ceremony.CustodyTransfers.Count);
        for (var i = 0; i < blankTransferRows; i++)
            html.AppendLine("<tr class=\"sig-row\"><td></td><td></td><td></td><td></td><td></td><td></td><td></td></tr>");
        html.AppendLine("</tbody></table>");
        html.AppendLine("</section>");

        // Page 4: Recovery Procedure, Recovery Exercise Worksheet & Boundaries Reference
        html.AppendLine("<section class=\"form-page\">");
        html.AppendLine("<h2>4. Recovery Procedure &amp; Recovery Exercise Worksheet</h2>");
        Solo(html, project);
        var recovery = ceremony.Recovery;
        var procedureText = !string.IsNullOrWhiteSpace(recovery?.Procedure)
            ? recovery.Procedure
            : LabCeremony.DefaultRecoveryTemplate(mode, mechanism, ceremony.QuorumRequired, ceremony.QuorumTotal);
        html.AppendLine("<h3>Documented Recovery Procedure</h3>");
        html.Append("<div class=\"write-box\">").Append(Enc(procedureText)).AppendLine("</div>");

        html.AppendLine("<h3>Recovery Exercise Record</h3>");
        html.AppendLine("<div class=\"meta-grid\">");
        Meta(html, "Exercise Status", LabCeremony.ExerciseStatusLabel(recovery?.ExerciseStatus));
        Meta(html, "Exercise Date / Time", recovery?.ExerciseDate ?? "________________________");
        Meta(html, "Participating Custodians & Witness", recovery?.ExerciseParticipants ?? "________________________");
        Meta(html, "Seals Broken & Replacement Seal IDs", recovery?.SealsReplaced ?? "________________________");
        html.AppendLine("</div>");
        html.AppendLine("<h3>Recovery Exercise Outcome &amp; Lessons</h3>");
        html.Append("<div class=\"write-box\">").Append(Enc(recovery?.Outcome ?? "")).AppendLine("</div>");
        html.AppendLine("<table><thead><tr><th>Role</th><th>Name</th><th>Attestation</th><th>Signature &amp; Date</th></tr></thead><tbody>");
        html.AppendLine("<tr class=\"sig-row\"><td>Recovery Lead</td><td></td><td>Recovery steps completed without storing secrets</td><td></td></tr>");
        html.AppendLine("<tr class=\"sig-row\"><td>Independent Witness</td><td></td><td>Seals verified before opening and re-sealed after</td><td></td></tr>");
        html.AppendLine("</tbody></table>");

        html.AppendLine("<h3>Technical Boundaries Reference</h3>");
        html.AppendLine("<table><thead><tr><th>Concept</th><th>What It Means</th><th>Windows / Software AD CS Reality</th></tr></thead><tbody>");
        foreach (var row in LabCeremony.ConceptComparisons)
        {
            html.Append("<tr><td><strong>").Append(Enc(row.Concept)).Append("</strong></td><td>")
                .Append(Enc(row.WhatItMeans)).Append("</td><td>")
                .Append(Enc(row.SoftwareAdcsReality)).AppendLine("</td></tr>");
        }

        html.AppendLine("</tbody></table>");
        html.AppendLine("</section>");

        if (CaPreflight.Applies(project)) html.AppendLine(HardenedAssessment.Evaluate(project, generatedAt).Html);
        html.AppendLine("<h2>Current CA configuration at export</h2>");
        foreach (var ca in CaState.All(project, generatedAt)) html.Append("<p>").Append(Enc(ca.Summary)).AppendLine("</p>");
        html.AppendLine("</div>");
        html.AppendLine("</body>");
        html.AppendLine("</html>");
        return html.ToString();
    }

    /// <summary>
    /// The printable closeout of a witnessed ceremony: the charter, the seal log with its final hash, the checks, the
    /// put-away list, and a signature line for every participant. Signing the printed page is what pins the hash chain.
    /// </summary>
    public static string Closeout(LabProject project, JourneyCatalog catalog, IReadOnlyList<PlannedModule> journey, DateTimeOffset generatedAt)
    {
        string Title(string id) => journey.FirstOrDefault(step => step.Module.Id == id)?.Module.Title ?? id;
        var verification = LabSeals.Verify(project);
        var concluded = LabSeals.Concluded(project);
        var closeout = project.Closeout;
        var html = new StringBuilder();
        html.AppendLine("<!DOCTYPE html>");
        html.AppendLine("<html lang=\"en\">");
        html.AppendLine("<head>");
        html.AppendLine("<meta charset=\"utf-8\">");
        html.AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        html.AppendLine("<meta name=\"referrer\" content=\"no-referrer\">");
        html.Append("<title>").Append(Enc("Ceremony closeout · " + project.Name)).AppendLine("</title>");
        html.AppendLine("<style>");
        html.AppendLine(Styles);
        html.AppendLine(".stamp { display: inline-block; border: 3px double #0F5C5A; color: #0F5C5A; border-radius: 6px; padding: 4px 12px; font-weight: 700; letter-spacing: 0.06em; text-transform: uppercase; }");
        html.AppendLine(".stamp.open { border-color: #C98A1B; color: #92400E; }");
        html.AppendLine(".hash { font-family: Consolas, monospace; font-size: 12px; word-break: break-all; }");
        html.AppendLine("</style>");
        html.AppendLine("</head>");
        html.AppendLine("<body>");
        html.AppendLine("<header class=\"sheet-bar\">");
        html.Append("  <div><h1>Ceremony closeout · Printable record</h1><p>")
            .Append(Enc(project.Name + " · Generated " + LabJournal.Stamp(generatedAt) + " UTC by " + ReportWriter.ProductName + " " + ProjectOverviews.AppVersion)).AppendLine("</p></div>");
        html.AppendLine("  <button type=\"button\" onclick=\"window.print()\">Print form</button>");
        html.AppendLine("</header>");
        html.AppendLine("<div class=\"sheet-wrap\">");

        html.AppendLine("<section class=\"form-page\">");
        html.AppendLine("<h2>Ceremony closeout</h2>");
        html.Append("<p>").Append(concluded
            ? "<span class=\"stamp\">Ceremony concluded</span>"
            : "<span class=\"stamp open\">Ceremony not concluded</span>").AppendLine("</p>");
        Solo(html, project);
        html.Append("<div class=\"notice\"><strong>No secrets in this document:</strong> ").Append(Enc(LabCeremony.NoSecretsNotice)).AppendLine("</div>");
        html.AppendLine("<div class=\"meta-grid\">");
        Meta(html, "Lab & Organization", project.Name + (project.Organization.Length > 0 ? " (" + project.Organization + ")" : ""));
        Meta(html, "Purpose", project.Charter?.Purpose ?? "________________________");
        Meta(html, "Location", project.Charter?.Location ?? "________________________");
        Meta(html, "Planned start", project.Charter?.PlannedStart ?? "________________________");
        Meta(html, "Ended (operator-attested)", closeout?.Ended ?? "________________________");
        if (LabQuorum.IsSet(project))
            Meta(html, "Quorum", LabQuorum.Describe(project)["Quorum: ".Length..]);
        Meta(html, "Seal log", verification.Ok ? "Verifies · " + project.Seals.Count + " entries" : "DOES NOT VERIFY: " + verification.Summary);
        html.AppendLine("</div>");
        html.Append("<p><strong>Final hash</strong> (SHA-256 of the last seal log entry):<br><span class=\"hash\">").Append(Enc(verification.HeadSha256)).AppendLine("</span></p>");
        html.Append("<div class=\"boundary\"><strong>What the hash proves:</strong> ")
            .Append(Enc(project.Seals.Any(item => item.Keys.Count > 0)
                ? "Each seal log entry hashes its own fields and the entry before it, and each seal hashes what its step recorded. Each entry is also signed with the password-protected keys the participants created for the charter, and Foundry checks every signature against the keys the charter fixed. The keys show the same person signed throughout, not who they are. Signing this printed page, with the final hash on it, ties the record to the people in the room."
                : "Each seal log entry hashes its own fields and the entry before it, and each seal hashes what its step recorded. Foundry checks the chain when it opens the lab, so an edit made outside Foundry shows. The chain is not signed: anyone with the file could write a new, consistent chain. Signing this printed page, with the final hash on it, is what pins the record."))
            .AppendLine("</div>");

        html.AppendLine("<h3>Foundry checks</h3>");
        html.AppendLine("<table><thead><tr><th>Check</th><th>Result</th><th>Detail</th></tr></thead><tbody>");
        foreach (var check in LabSeals.CloseoutChecks(catalog, project))
        {
            html.Append("<tr><td>").Append(Enc(check.Text)).Append("</td><td>").Append(check.Ok ? "OK" : "<strong>Exception</strong>")
                .Append("</td><td>").Append(Enc(check.Detail)).AppendLine("</td></tr>");
        }

        html.AppendLine("</tbody></table>");

        html.AppendLine("<h3>Put away before anyone leaves (operator-attested)</h3>");
        html.AppendLine("<ul class=\"checklist\">");
        foreach (var (id, text) in LabSeals.OperatorChecks(project))
        {
            var done = closeout?.CompletedChecks.Contains(id) == true;
            html.Append("<li><span class=\"box\">").Append(done ? "&#10003;" : "").Append("</span>").Append(Enc(text)).AppendLine("</li>");
        }

        html.AppendLine("</ul>");
        AppendTimes(html, project, journey, Title);
        html.AppendLine("<h3>Exceptions</h3>");
        html.Append("<div class=\"write-box\">").Append(Enc(closeout?.Exceptions ?? "")).AppendLine("</div>");

        html.AppendLine("<h3>Seal log</h3>");
        html.AppendLine("<table><thead><tr><th>#</th><th>Entry</th><th>Hash</th></tr></thead><tbody>");
        foreach (var entry in project.Seals)
        {
            html.Append("<tr><td>").Append(entry.Number).Append("</td><td>").Append(Enc(LabSeals.Describe(entry, Title)))
                .Append("</td><td class=\"hash\">").Append(Enc(LabSeals.Short(entry.Sha256))).AppendLine("</td></tr>");
        }

        html.AppendLine("</tbody></table>");

        html.AppendLine("<h3>Participant attestations</h3>");
        html.AppendLine("<p class=\"muted\">Each participant signs to confirm the ceremony ran as the seal log records, and the final hash above matches the one on screen.</p>");
        html.AppendLine("<table><thead><tr><th>Name</th><th>Role</th><th>Attested in Foundry</th><th>Signature &amp; Date</th></tr></thead><tbody>");
        foreach (var person in project.Participants)
        {
            var attested = closeout?.AttestedBy.Contains(person.Name, StringComparer.OrdinalIgnoreCase) == true;
            html.Append("<tr class=\"sig-row\"><td>").Append(Enc(person.Name)).Append("</td><td>").Append(Enc(LabCeremony.RoleLabel(person.Role)))
                .Append("</td><td>").Append(attested ? "Yes" : LabQuorum.IsSet(project) && closeout?.AttestedBy.Count > 0 ? "Absent" : "").AppendLine("</td><td></td></tr>");
        }

        for (var i = project.Participants.Count; i < 3; i++)
            html.AppendLine("<tr class=\"sig-row\"><td></td><td></td><td></td><td></td></tr>");
        html.AppendLine("</tbody></table>");
        html.AppendLine("</section>");
        html.AppendLine("<h2>Current CA configuration at export</h2>");
        foreach (var ca in CaState.All(project, generatedAt)) html.Append("<p>").Append(Enc(ca.Summary)).AppendLine("</p>");
        html.AppendLine("</div>");
        html.AppendLine("</body>");
        html.AppendLine("</html>");
        return html.ToString();
    }

    internal const string Styles = """
body { margin: 0; font-family: Segoe UI, Arial, sans-serif; color: #1B1B1B; background: #F3F4F6; font-size: 13px; line-height: 1.4; }
.sheet-bar { background: #0F5C5A; color: #ffffff; padding: 14px 24px; display: flex; justify-content: space-between; align-items: center; gap: 12px; }
.sheet-bar h1 { margin: 0; font-size: 18px; font-weight: 600; }
.sheet-bar p { margin: 2px 0 0; font-size: 12px; opacity: 0.9; }
.sheet-bar button { border: 1px solid rgba(255,255,255,0.45); background: rgba(255,255,255,0.12); color: #ffffff; border-radius: 6px; padding: 6px 14px; font-size: 13px; cursor: pointer; }
.sheet-wrap { max-width: 960px; margin: 18px auto 40px; padding: 0 18px; }
.form-page { background: #ffffff; border: 1px solid #D8DEE6; border-radius: 10px; padding: 20px 24px; margin: 0 0 20px; }
.form-page h2 { margin: 0 0 6px; font-size: 17px; color: #0F5C5A; border-bottom: 2px solid #E6F1F0; padding-bottom: 6px; }
.form-page h3 { margin: 14px 0 6px; font-size: 14px; }
.notice { background: #FFF4D6; border-left: 4px solid #C98A1B; padding: 9px 12px; margin: 10px 0 14px; font-size: 12.5px; }
.boundary { background: #F1F5F9; border-left: 4px solid #347A78; padding: 9px 12px; margin: 10px 0 14px; font-size: 12.5px; }
.solo { border: 2px solid #92400E; color: #92400E; font-weight: 700; padding: 8px 12px; margin: 10px 0; }
.meta-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 8px 16px; margin: 10px 0 14px; }
.meta-cell { border: 1px solid #E2E8F0; border-radius: 6px; padding: 7px 10px; }
.meta-k { font-size: 11px; color: #5C6570; text-transform: uppercase; letter-spacing: 0.03em; }
.meta-v { font-size: 13px; font-weight: 600; margin-top: 2px; word-break: break-word; }
table { width: 100%; border-collapse: collapse; margin: 8px 0 14px; font-size: 12.5px; }
th, td { border: 1px solid #CBD5E1; padding: 7px 8px; text-align: left; vertical-align: top; }
th { background: #F8FAFC; font-weight: 600; color: #334155; }
.sig-row td { height: 28px; }
.checklist { list-style: none; padding: 0; margin: 8px 0 14px; }
.checklist li { padding: 4px 0; border-bottom: 1px dotted #E2E8F0; }
.box { display: inline-block; width: 13px; height: 13px; border: 1.5px solid #475569; margin-right: 8px; text-align: center; line-height: 12px; font-size: 11px; font-weight: 700; vertical-align: middle; }
.write-box { border: 1px solid #CBD5E1; border-radius: 6px; min-height: 46px; padding: 8px 10px; margin: 4px 0 12px; background: #FCFDFF; white-space: pre-wrap; }
.label-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 14px; margin: 12px 0; }
.env-label { border: 2px dashed #475569; border-radius: 8px; padding: 12px 14px; background: #ffffff; break-inside: avoid; }
.env-head { display: flex; justify-content: space-between; align-items: baseline; border-bottom: 1.5px solid #0F5C5A; padding-bottom: 5px; margin-bottom: 8px; }
.env-id { font-family: Consolas, monospace; font-size: 15px; font-weight: 700; color: #0F5C5A; }
.env-comp { font-weight: 600; font-size: 12.5px; color: #1E293B; }
.env-row { margin: 4px 0; font-size: 12px; }
.env-row strong { display: inline-block; min-width: 112px; color: #475569; }
.env-warn { margin-top: 8px; padding: 5px 8px; background: #FEF2F2; border: 1px solid #FCA5A5; color: #991B1B; font-size: 11px; font-weight: 700; text-align: center; text-transform: uppercase; letter-spacing: 0.03em; }
.env-sign { display: grid; grid-template-columns: 1fr 1fr; gap: 10px; margin-top: 10px; font-size: 11px; color: #475569; }
.env-sign div { border-top: 1px solid #94A3B8; padding-top: 3px; }
.muted { color: #5C6570; font-size: 12px; }
code { font-family: Consolas, monospace; font-size: 12px; }
@media print {
  body { background: #ffffff; }
  .sheet-bar button { display: none; }
  .sheet-bar { background: #ffffff; color: #1B1B1B; border-bottom: 2px solid #0F5C5A; padding: 0 0 10px; }
  .sheet-wrap { max-width: none; margin: 0; padding: 0; }
  .form-page { border: none; border-radius: 0; padding: 10px 0; margin: 0; page-break-after: always; }
  .form-page:last-of-type { page-break-after: auto; }
}
""";

    private static IReadOnlyList<CeremonyEnvelope> BuildLabelList(Ceremony ceremony, string mode)
    {
        if (ceremony.Envelopes.Count > 0)
            return ceremony.Envelopes;

        var count = mode switch
        {
            LabCeremony.ModeQuorum => ceremony.QuorumTotal ?? 3,
            LabCeremony.ModeSplitKnowledge => ceremony.QuorumTotal ?? 2,
            LabCeremony.ModeDualControl => 2,
            _ => ceremony.Kind == LabCeremony.KeyBackup ? 2 : 1
        };
        var labels = new List<CeremonyEnvelope>();
        for (var i = 1; i <= count; i++)
        {
            var comp = mode == LabCeremony.ModeQuorum
                ? "Share " + i + " of " + count + " (" + (ceremony.QuorumRequired ?? 2) + "-of-" + count + " quorum)"
                : mode == LabCeremony.ModeSplitKnowledge
                    ? "Component " + i + " of " + count + " (split knowledge)"
                    : "Sealed media / backup envelope " + i + " of " + count;
            labels.Add(new CeremonyEnvelope
            {
                EnvelopeId = "ENV-" + ceremony.Kind.ToUpperInvariant() + "-" + i.ToString("D2", System.Globalization.CultureInfo.InvariantCulture),
                ComponentLabel = comp,
                Custodian = "(unassigned)"
            });
        }

        return labels;
    }

    private static void Solo(StringBuilder html, LabProject project)
    {
        if (project.AllowSoloRatificationDrill)
            html.Append("<div class=\"solo\">").Append(Enc(LabSeals.SoloNotice)).AppendLine("</div>");
    }

    /// <summary>How long each key step took, for the run sheet of the real ceremony.</summary>
    private static void AppendTimes(StringBuilder html, LabProject project, IReadOnlyList<PlannedModule> journey, Func<string, string> title)
    {
        static string At(DateTimeOffset? at) => at is { } value ? LabJournal.Stamp(value) : "\u2014";
        html.AppendLine("<h3>Measured times (UTC)</h3>");
        html.AppendLine("<p class=\"muted\">A step starts when its guide is first opened and ends when it is recorded, so breaks count.</p>");
        html.AppendLine("<table><thead><tr><th>Step</th><th>Guide opened</th><th>Recorded</th><th>Took</th></tr></thead><tbody>");
        foreach (var time in LabRootCeremony.Times(project, journey))
        {
            html.Append("<tr><td>").Append(Enc(title(time.ModuleId))).Append("</td><td>").Append(At(time.Started)).Append("</td><td>").Append(At(time.Ended))
                .Append("</td><td>").Append(time.Took is { } took ? LabRootCeremony.Duration(took) : "Not measured").AppendLine("</td></tr>");
        }

        html.AppendLine("</tbody></table>");
        if (LabRootCeremony.Elapsed(project) is { } elapsed)
            html.Append("<p><strong>From sealing the charter to the close:</strong> ").Append(LabRootCeremony.Duration(elapsed)).AppendLine("</p>");
    }

    private static void Meta(StringBuilder html, string label, string value)
    {
        html.Append("<div class=\"meta-cell\"><div class=\"meta-k\">").Append(Enc(label))
            .Append("</div><div class=\"meta-v\">").Append(Enc(value)).AppendLine("</div></div>");
    }

    private static void EnvRow(StringBuilder html, string label, string value)
    {
        html.Append("<div class=\"env-row\"><strong>").Append(Enc(label)).Append(":</strong> ")
            .Append(Enc(value)).AppendLine("</div>");
    }

    private static string Enc(string? text) => LabRecordHtml.Encode(text);
}
