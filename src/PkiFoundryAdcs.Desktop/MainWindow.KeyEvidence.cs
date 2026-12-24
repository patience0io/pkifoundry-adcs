using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

public partial class MainWindow
{
    private static Button EvidenceAction(Panel parent, string label, string id, Action run)
    {
        var button = new Button { Content = label, Margin = new Thickness(0, 4, 6, 4) };
        AutomationProperties.SetAutomationId(button, id);
        button.Click += (_, _) => run();
        parent.Children.Add(button);
        return button;
    }

    private void InstalledKeyPanel(Panel parent, LabProject project, string module, HardenedAssessment report, Action refresh)
    {
        if (LabCa.Installed(project, module) is not { InstallationId: not null } mark ||
            HardenedLab.Configuration(project, module) is not { } config) return;
        var ca = config.Identity;
        var panel = new StackPanel { Margin = new Thickness(8) };
        var root = LabCa.IsRoot(module);
        var latest = project.Hardened!.Evidence.LastOrDefault(e => e.KeyFacts != null && e.Configuration == config);
        var previous = latest != null;
        if (root && latest?.KeyFacts is { } result)
        {
            var origin = result.Chain == null ? "No installation record" : result.Chain.WitnessedBy == null
                ? "New key requested" : "New key requested · witnessed";
            var policy = result.ExportPolicy is not uint mask ? "Export policy unknown" : (mask & 10) != 0
                ? "Plaintext export or archival allowed" : mask == 0 ? "Export flags clear" : "Review export flags";
            parent.Children.Add(Muted($"Last root check · {latest.CollectedAt:u}\nCertificate and key · {result.Association}   /   {latest.ReportedProvider ?? "Provider unknown"}\n{policy}   /   {origin}", 13));
        }
        var section = new Expander { Header = $"{(root ? "Check installed root" : "Installed key evidence")} · {ca.Host} · {ca.Algorithm}",
            Content = panel, IsExpanded = root && !previous };
        AutomationProperties.SetAutomationId(section, "InstalledKey-" + module);
        parent.Children.Add(section);
        panel.Children.Add(Muted($"Run the read-only collector locally on {ca.Host} in 64-bit Windows PowerShell 5.1. Keep the original JSON files in controlled storage. Use a fresh filename after restart or cold boot.", 13));
        panel.Children.Add(new TextBox { Text = @".\Get-LabCaKeyEvidence.ps1 -OutputPath .\ca-key-01.json",
            IsReadOnly = true, TextWrapping = TextWrapping.Wrap });
        var actions = new WrapPanel();
        panel.Children.Add(actions);
        EvidenceAction(actions, "Save collector", "SaveKeyCollector-" + module, SaveKeyCollector);
        if (root)
            EvidenceAction(actions, "Check installed root", "CheckRoot-" + module, () =>
                CheckInstalledRoot(project, module, config, previous, refresh));
        var identified = mark.CertificateId?.Length == 40 && mark.PublicKeyId?.Length == 64;
        if (!identified)
            EvidenceAction(actions, root ? "Manual identification" : "Identify certificate and key", "IdentifyKey-" + module, () =>
                KeyDialog("Installed public identifiers", body =>
                {
                    body.Children.Add(Muted("Check the thumbprint and SPKI against independently retained installation records before importing an observation.", 13));
                    var cert = KeyField(body, "Certificate thumbprint (40 hex characters)", mark.CertificateId?.Length == 40 ? mark.CertificateId : "");
                    var key = KeyField(body, "SHA-256 of DER SubjectPublicKeyInfo (64 hex characters)", mark.PublicKeyId);
                    cert.IsReadOnly = cert.Text.Length == 40;
                    key.IsReadOnly = key.Text.Length == 64;
                    return () =>
                    {
                        var thumb = cert.Text.Trim().ToUpperInvariant();
                        var spki = key.Text.Trim().ToUpperInvariant();
                        if (thumb.Length != 40 || spki.Length != 64 || !thumb.All(char.IsAsciiHexDigit)
                            || !spki.All(char.IsAsciiHexDigit) || mark != LabCa.Installed(project, module))
                            return "Check both public identifiers and the current installation.";
                        var prior = (mark.CertificateId, mark.PublicKeyId);
                        (mark.CertificateId, mark.PublicKeyId) = (thumb, spki);
                        return SaveKeyChange(() => (mark.CertificateId, mark.PublicKeyId) = prior, refresh);
                    };
                }, "Associate identifiers"));
        if (!identified && root)
        {
            panel.Children.Add(Muted("Select the completed installation event and fresh key check together. Foundry matches the public identifiers for you.", 12));
            return;
        }
        var import = EvidenceAction(actions, root ? "Advanced import" : "Import key evidence", "ImportKey-" + module,
            () => ImportKeyFiles(project, module, config, refresh));
        if (!identified)
        {
            Explain(import, "Identify the installed certificate and public key first.");
            panel.Children.Add(Muted("Identify the installed certificate and public key first.", 12));
            return;
        }
        foreach (var row in report.Rows.Where(r => r.Result.Control is HardenedControl.Custody or HardenedControl.Generation or HardenedControl.Export
            && r.Targets.Length == 1 && r.Targets[0] == config).OrderBy(r => r.Result.Control))
        {
            var status = Muted($"{row.Result.Control} · {row.Result.State}", 14);
            AutomationProperties.SetAutomationId(status, $"KeyStatus-{module}-{row.Result.Control}");
            panel.Children.Add(status);
            panel.Children.Add(new Expander { Header = "Evidence details", Content = Muted(row.Evidence, 12) });
            var (evidence, choices) = CaKeyEvidence.ReviewOptions(project, module, row.Result.Control, DateTimeOffset.UtcNow);
            if (evidence != null)
                EvidenceAction(panel, choices.Length == 1 ? "Record contrary evidence" : $"Review {row.Result.Control.ToString().ToLowerInvariant()}",
                    $"ReviewKey-{module}-{row.Result.Control}", () => ReviewInstalledKey(project, evidence, choices, row, refresh));
        }
    }

    private void CheckInstalledRoot(LabProject project, string module, CaConfiguration config, bool previous, Action refresh)
    {
        KeyDialog("Check installed root · " + config.Identity.Host, body =>
        {
            body.Children.Add(Muted("Use the original files from the root. Foundry compares the installation, current certificate, key provider and export policy. The files are unsigned.", 13));
            var install = EvidenceFile(body, "Completed root installation event (omit .started.json)", "RootEvent");
            var observation = EvidenceFile(body, "Fresh CA key check", "RootObservation");
            var sheet = LabCeremony.For(project, module);
            var witnessed = EvidenceCheck(body, "We witnessed new key generation during this installation", "RootWitnessed");
            var people = new StackPanel { Visibility = Visibility.Collapsed };
            body.Children.Add(people);
            witnessed.Checked += (_, _) => people.Visibility = Visibility.Visible;
            witnessed.Unchecked += (_, _) => people.Visibility = Visibility.Collapsed;
            var actor = EvidenceField(people, "Operator", "RootOperator");
            var witness = EvidenceField(people, "Witness", "RootWitness");
            actor.Text = sheet?.People.FirstOrDefault(p => p.Role == LabCeremony.RoleOperator)?.Name ?? "";
            witness.Text = sheet?.People.FirstOrDefault(p => p.Role == LabCeremony.RoleWitness)?.Name ?? "";
            people.Children.Add(Muted("This records the ceremony. Independent device evidence is required to verify origin.", 12));
            var replace = previous ? EvidenceCheck(body, "Replace the current key reviews and retain their history", "RootReplace") : null;
            return () =>
            {
                if (replace?.IsChecked == false) return "Confirm replacement of the current evidence.";
                if (LabCa.Installed(project, module) is not { } mark || config != HardenedLab.Configuration(project, module))
                    return "Refresh this installation.";
                var prior = (mark.CertificateId, mark.PublicKeyId);
                var history = project.Hardened!.Evidence;
                var start = history.Count;
                try
                {
                    var error = CaKeyEvidence.VerifyRoot(project, module, ReadKeyFile(observation), ReadKeyFile(install),
                        DateTimeOffset.UtcNow, witnessed.IsChecked == true ? new(actor.Text.Trim(), witness.Text.Trim()) : null);
                    if (error != null) return error;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    return "Choose readable UTF-8 JSON files of up to 64 KiB each.";
                }
                return SaveKeyChange(() =>
                {
                    history.RemoveRange(start, history.Count - start);
                    (mark.CertificateId, mark.PublicKeyId) = prior;
                }, refresh);
            };
        }, "Match and save");
    }

    private string? SaveKeyChange(Action undo, Action refresh)
    {
        try { SaveProject(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            undo();
            return "Could not save the project. Check the lab folder and evidence, then retry.";
        }
        refresh();
        return null;
    }

    private void SaveKeyCollector() => SaveCollectorCopy("ca-key-evidence", "Get-LabCaKeyEvidence.ps1");

    private void SaveCollectorCopy(string folder, string name)
    {
        var picker = new SaveFileDialog { Title = "Save " + name, FileName = name, Filter = "PowerShell script|*.ps1" };
        if (picker.ShowDialog(this) != true) return;
        try { File.Copy(Path.Combine(_workspace.ContentRoot, "discovery", folder, name), picker.FileName, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "Check that the collector is installed and the destination is writable.", "Collector unavailable");
        }
    }

    private static TextBox EvidenceField(Panel body, string label, string id)
    {
        var field = KeyField(body, label, "");
        AutomationProperties.SetAutomationId(field, id);
        return field;
    }

    private static TextBox EvidenceFile(Panel body, string label, string id)
    {
        var path = EvidenceField(body, label, id);
        EvidenceAction(body, "Browse…", id + "Browse", () =>
        {
            var picker = new OpenFileDialog { Title = label, Filter = "JSON evidence|*.json" };
            if (picker.ShowDialog(Window.GetWindow(body)) == true) path.Text = picker.FileName;
        });
        return path;
    }

    private static string ReadKeyFile(TextBox field)
    {
        var path = field.Text.Trim();
        if (!Path.IsPathFullyQualified(path) || !string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase))
            throw new IOException();
        using var stream = File.OpenRead(path);
        if (stream.Length is < 1 or > 65536) throw new IOException();
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return new UTF8Encoding(false, true).GetString(bytes);
    }

    private void ImportKeyFiles(LabProject project, string module, CaConfiguration config, Action refresh)
    {
        KeyDialog("Import installed key evidence · " + config.Identity.Host, body =>
        {
            body.Children.Add(Muted($"Certificate {config.CertificateId}\nSPKI SHA-256 {config.PublicKeyId}", 12));
            body.Children.Add(Muted("Use original unsigned collector output from the installed CA. Check custody and hashes independently. Only selected facts, digests and references are saved.", 13));
            var observation = EvidenceFile(body, "CA key observation", "KeyObservation");
            var reference = EvidenceField(body, "Observation ID (letters, digits, hyphens and underscores)", "KeyReference");
            body.Children.Add(Muted("Supply all completed events or leave all event fields empty. Omit .started.json files. Without events, generation requires independent device evidence.", 12));
            TextBox[] events = LabCa.IsEnterprise(module)
                ? [EvidenceFile(body, "Issuer request evidence", "KeyRequest"), EvidenceFile(body, "Offline root approval", "KeyApproval"),
                    EvidenceFile(body, "Issuer completion", "KeyCompletion")]
                : [EvidenceFile(body, "Root installation", "KeyRoot")];
            var supersede = project.Hardened!.Evidence.Any(e => e.KeyFacts != null && e.Configuration.Identity.Target == config.Identity.Target)
                ? EvidenceCheck(body, "This observation replaces the three current key reviews. Keep prior records in history.", "KeyReplace") : null;
            return () =>
            {
                if (config != HardenedLab.Configuration(project, module)) return "Reopen this CA to refresh the installation.";
                if (supersede?.IsChecked == false) return "Confirm replacement of the current evidence.";
                var selected = events.Where(f => !string.IsNullOrWhiteSpace(f.Text)).ToArray();
                if (selected.Length != 0 && selected.Length != events.Length) return "Choose the complete event set or leave all event fields empty.";
                var history = project.Hardened.Evidence;
                var start = history.Count;
                try
                {
                    var error = CaKeyEvidence.Import(project, module, ReadKeyFile(observation), reference.Text.Trim(),
                        DateTimeOffset.UtcNow, selected.Select(ReadKeyFile).ToArray());
                    if (error != null) return error;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    return "Choose readable, original UTF-8 JSON files of up to 64 KiB each.";
                }
                return SaveKeyChange(() => history.RemoveRange(start, history.Count - start), refresh);
            };
        }, "Match and import");
    }

    private static CheckBox EvidenceCheck(Panel panel, string text, string id)
    {
        var box = new CheckBox { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, Margin = new Thickness(0, 6, 0, 6) };
        AutomationProperties.SetAutomationId(box, id);
        AutomationProperties.SetName(box, text);
        panel.Children.Add(box);
        return box;
    }

    private void ReviewInstalledKey(LabProject project, CaEvidence evidence, KeyProofKind[] choices, RequirementRow row, Action refresh)
    {
        var config = evidence.Configuration;
        KeyDialog($"{evidence.Control} · {config.Identity.Host}", body =>
        {
            body.Children.Add(Muted(row.Evidence, 12));
            body.Children.Add(Muted($"Certificate {config.CertificateId}\nSPKI SHA-256 {config.PublicKeyId}", 12));
            body.Children.Add(Muted("Review the original technical material outside Foundry. Verify any attestation signature independently. Leave unresolved evidence pending by closing this window. A recorded finding requires a new observation to replace it.", 13));
            var kind = new ComboBox();
            AutomationProperties.SetAutomationId(kind, "KeyProofKind");
            body.Children.Add(new Label { Content = "Evidence reviewed", Target = kind });
            body.Children.Add(kind);
            foreach (var choice in choices)
                kind.Items.Add(choice switch
                {
                    KeyProofKind.Boundary => "Provider and device boundary mapping",
                    KeyProofKind.Attestation => "Externally verified key attestation",
                    KeyProofKind.DeviceAudit => "Device-native creation audit",
                    KeyProofKind.ProviderCreation => "Provider creation record and matched ceremony",
                    KeyProofKind.ExportHistory => "Provider, export and archival history",
                    _ => "Contrary evidence: fail this control"
                });
            var reviewer = EvidenceField(body, "Reviewer", "KeyReviewer");
            var reference = EvidenceField(body, "Technical evidence ID (letters, digits, hyphens and underscores)", "KeyProofReference");
            var expiry = EvidenceField(body, "Optional earlier expiry UTC (yyyy-MM-dd HH:mm)", "KeyExpires");
            var positive = new StackPanel();
            body.Children.Add(positive);
            var matched = EvidenceCheck(positive, "I matched the key and device to this installation.", "KeyMatched");
            CheckBox? creation = null, approved = null, history = null, transfer = null;
            TextBox? witness = null, solo = null, continuity = null;
            if (evidence.Control == HardenedControl.Generation)
            {
                creation = EvidenceCheck(positive, "The evidence demonstrates new generation in this device and excludes import, reuse and later binding.", "KeyCreated");
                if (config.Profile != HardenedProfile.Hardened || config.Requirements.MinimumLevel > 0)
                    approved = EvidenceCheck(positive, "The approved module configuration covers this generation operation.", "KeyApproved");
                if (config.CeremonyMode == LabCeremony.ModeSingleOperator)
                    solo = EvidenceField(positive, "Recorded solo approval ID", "KeySolo");
                else
                {
                    witness = EvidenceField(positive, "Independent witness", "KeyWitness");
                    witness.Text = evidence.KeyFacts?.Chain?.WitnessedBy?.Witness ?? "";
                }
                if (config.Identity.Target.Tier == CaTier.Issuing && evidence.KeyFacts!.Chain == null)
                    continuity = EvidenceField(positive, "External request, certificate and key continuity ID", "KeyContinuity");
            }
            if (evidence.Control == HardenedControl.Export)
            {
                history = EvidenceCheck(positive, "I checked provider and creation-time evidence for prior export and archival permissions.", "KeyHistory");
                if ((evidence.KeyFacts!.ExportPolicy & 5) != 0)
                    transfer = EvidenceCheck(positive, "I verified that protected transfers comply with the selected policy.", "KeyTransfer");
            }
            var contrary = EvidenceCheck(body, "The referenced evidence contradicts this requirement. Record a failed result.", "KeyContrary");
            kind.SelectionChanged += (_, _) =>
            {
                var failed = kind.SelectedIndex >= 0 && choices[kind.SelectedIndex] == KeyProofKind.Contrary;
                positive.Visibility = failed ? Visibility.Collapsed : Visibility.Visible;
                contrary.Visibility = failed ? Visibility.Visible : Visibility.Collapsed;
            };
            if (choices.Length <= 2) kind.SelectedIndex = 0;
            else contrary.Visibility = Visibility.Collapsed;
            return () =>
            {
                if (kind.SelectedIndex < 0) return "Choose the type of evidence you verified.";
                var proof = choices[kind.SelectedIndex];
                var fail = proof == KeyProofKind.Contrary;
                if (fail && contrary.IsChecked != true) return "Confirm the contrary finding.";
                DateTimeOffset? until = null;
                if (!string.IsNullOrWhiteSpace(expiry.Text))
                {
                    if (!DateTimeOffset.TryParseExact(expiry.Text.Trim(), "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal, out var date) || date <= DateTimeOffset.UtcNow)
                        return "Enter a future UTC expiry or leave it empty.";
                    until = date;
                }
                var record = fail ? new KeyProof(proof, reference.Text.Trim()) :
                    new KeyProof(proof, reference.Text.Trim(), matched.IsChecked == true, creation?.IsChecked == true,
                        approved?.IsChecked == true, history?.IsChecked == true, transfer?.IsChecked == true,
                        solo?.Text.Trim(), continuity?.Text.Trim());
                var error = CaKeyEvidence.Review(project, evidence.Id, DateTimeOffset.UtcNow, reviewer.Text.Trim(),
                    record, fail ? null : witness?.Text.Trim(), until);
                if (error != null) return error;
                var reviews = project.Hardened!.Reviews;
                return SaveKeyChange(() => reviews.RemoveAt(reviews.Count - 1), refresh);
            };
        }, "Record finding");
    }
}
