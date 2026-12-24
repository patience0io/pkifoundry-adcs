using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

public partial class MainWindow
{
    private Expander PolicyPanel(HardenedAssessment report, LabProject? editable = null)
    {
        var body = new StackPanel();
        var summary = Muted(report.Heading, 13);
        AutomationProperties.SetAutomationId(summary, "HardenedAssessment");
        body.Children.Add(summary);
        if (editable?.Hardened != null)
            foreach (var target in report.Rows.Where(r => r.Result.Control == HardenedControl.Custody).Select(r => r.Targets[0]))
                if (HardenedLab.ModuleFor(editable, target.Identity.Target) is { } module)
                    InstalledKeyPanel(body, editable, module, report, RefreshReport);
        foreach (var group in report.Rows.GroupBy(r => r.Result.Control == HardenedControl.Compatibility))
        {
            body.Children.Add(Muted(group.Key ? "Compatibility" : "CA and device requirements", 15));
            foreach (var row in group)
            {
                var details = new StackPanel();
                details.Children.Add(Muted(row.Details, 12));
                if (editable != null && row.Ready && row.Required.Length > 0)
                {
                    var button = new Button { Content = "Review external evidence" };
                    button.Click += (_, _) => ReviewRequirement(editable, row);
                    details.Children.Add(button);
                }
                body.Children.Add(new Expander { Header = Muted(row.Label, 13), Content = details });
            }
        }
        var panel = new Expander { Header = "Saved Hardened lab · " + report.Summary.Verified + "/" +
            report.Summary.Applicable + " verified · " + report.Summary.Outcome, Content = body };
        AutomationProperties.SetAutomationId(panel, "HardenedPolicyPanel");
        return panel;
    }

    private enum Finding { Unreviewed, Passed, Failed }

    private void ReviewRequirement(LabProject project, RequirementRow row)
    {
        KeyDialog(row.Label, body =>
        {
            body.Children.Add(Muted("Review the external document against this installation and every listed requirement. Keep logs and credentials outside Foundry.", 13));
            foreach (var c in row.Targets)
                body.Children.Add(Muted($"{c.Identity.Host} · {c.CertificateId} · {c.PublicKeyId}", 12));
            var module = HardenedLab.ModuleFor(project, row.Targets[0].Identity.Target);
            var sheets = project.Ceremonies.Where(c => c.ModuleId == module).OrderByDescending(c => c.RecordedAt).ToList();
            var ceremony = new ComboBox { MinWidth = 180 };
            ceremony.Items.Add("External evidence only");
            foreach (var sheet in sheets) ceremony.Items.Add($"{sheet.Kind} · {sheet.RecordedAt:u} · {sheet.Id}");
            ceremony.SelectedIndex = 0;
            if (sheets.Count > 0)
            {
                body.Children.Add(new Label { Content = "Related ceremony", Target = ceremony });
                body.Children.Add(ceremony);
            }
            var collected = KeyField(body, row.Result.Control == HardenedControl.Recovery
                ? "Exercise time UTC (yyyy-MM-dd HH:mm:ss)" : "Evidence collected UTC (yyyy-MM-dd HH:mm:ss)",
                DateTimeOffset.UtcNow.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture));
            var strength = row.Result.Control == HardenedControl.Strength;
            var start = strength ? KeyField(body, "Certificate NotBefore UTC (yyyy-MM-dd)", "") : null;
            var end = strength ? KeyField(body, "Certificate NotAfter UTC (yyyy-MM-dd)", "") : null;
            var reviewer = KeyField(body, "Reviewer", "");
            var artifact = KeyField(body, "Approved document ID only (letters, digits, hyphens, underscores)", "");
            var witness = row.Result.ExceptionOnly && row.Targets[0].CeremonyMode != LabCeremony.ModeSingleOperator
                ? KeyField(body, "Independent witness", "") : null;
            var client = row.Result.Control == HardenedControl.Compatibility
                ? KeyField(body, "Client version and endpoint (include tested path in the document)", "") : null;
            var checks = row.Required.Select(check => Pick(body, check.Requirement, Finding.Unreviewed)).ToList();
            return () =>
            {
                var outcomes = checks.Select(Picked<Finding>).ToArray();
                if (outcomes.Contains(Finding.Unreviewed)) return "Review each finding.";
                if (!DateTimeOffset.TryParseExact(collected.Text.Trim(), "yyyy-MM-dd HH:mm:ss",
                    System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var at))
                    return "Enter the evidence time in UTC.";
                CertificateDates? validity = null;
                if (strength)
                {
                    var culture = System.Globalization.CultureInfo.InvariantCulture;
                    if (!DateOnly.TryParseExact(start!.Text.Trim(), "yyyy-MM-dd", culture, System.Globalization.DateTimeStyles.None, out var from)
                        || !DateOnly.TryParseExact(end!.Text.Trim(), "yyyy-MM-dd", culture, System.Globalization.DateTimeStyles.None, out var to))
                        return "Enter both certificate dates in yyyy-MM-dd format.";
                    validity = new(from, to);
                }
                var error = HardenedAssessment.Record(project, row, DateTimeOffset.UtcNow,
                    artifact.Text.Trim(), reviewer.Text.Trim(), string.Concat(outcomes.Select(v => v == Finding.Passed ? "Y" : "N")),
                    witness?.Text.Trim(), client?.Text.Trim(), at, ceremony.SelectedIndex > 0 ? sheets[ceremony.SelectedIndex - 1].Id : null, validity);
                if (error != null) return error;
                SaveProject();
                RefreshReport();
                return null;
            };
        }, "Record document review");
    }
}
