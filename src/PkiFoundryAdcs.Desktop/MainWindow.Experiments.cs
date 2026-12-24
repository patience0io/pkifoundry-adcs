using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

public partial class MainWindow
{
    private void ChooseExperimentHsm(Dictionary<string, string> design)
    {
        var preview = HardenedDesigner.Preview(null, design, null);
        var ca = HardenedLab.Preview(preview).Single();
        var machine = LabCa.Machine(LabInventory.Plan(preview), LabCa.Root)!;
        var facts = new CapabilityResult(null, LabKeyStorage.TpmSupport(ca.Algorithm, null), null, null, []);
        Dictionary<string, string>? edited = null;
        EditDevice(new(new(), []), new(ca.Target), ca, facts, LabEnvironment.Hosting(design) == LabEnvironment.HostingHyperV,
            false, false, device => LabCaChoices.DeviceProblem(preview, machine, device),
            next => edited = LabCaChoices.Apply(design, next.Overrides), requireHsm: true);
        if (edited == null) return;
        _startingKeys = null;
        _startDesign = edited;
        _customizeOpen = false;
        ShowLabs();
    }

    private void InspectCertificate()
    {
        CaPopup("Inspect a public certificate", "Local inspection only · No lab, trust changes or network checks", KeyIcon, body =>
        {
            body.Children.Add(Muted("Choose one DER or PEM certificate (.cer, .crt or .pem). You can use pqc-test.cer from the standalone experiment. Keep private keys on their original machine.", 13));
            var open = new Button { Content = "Open a certificate…", Style = Chip("ChipButtonPrimary"),
                HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 10) };
            AutomationProperties.SetAutomationId(open, "InspectOpen");
            body.Children.Add(open);
            var result = new StackPanel();
            body.Children.Add(result);
            open.Click += (_, _) =>
            {
                var picker = new OpenFileDialog { Filter = "Public certificate|*.cer;*.crt;*.pem", CheckFileExists = true };
                if (picker.ShowDialog(Window.GetWindow(open)) != true) return;
                result.Children.Clear();
                try
                {
                    using var file = File.OpenRead(picker.FileName);
                    if (file.Length > CertificateInspection.MaxBytes) throw new InvalidDataException("Choose a file up to 1 MB.");
                    var bytes = new byte[(int)file.Length];
                    file.ReadExactly(bytes);
                    var cert = CertificateInspection.Read(bytes);
                    void Row(string name, string value)
                    {
                        result.Children.Add(ScenarioHeading(name));
                        result.Children.Add(new TextBox { IsReadOnly = true, Text = value, TextWrapping = TextWrapping.Wrap });
                    }
                    Row("Subject", cert.Subject);
                    Row("Public key · belongs to the subject", cert.PublicKey);
                    Row("Issuer", cert.Issuer);
                    Row("Signature · made by the issuer", cert.Signature);
                    Row("Certificate SHA-256", cert.Sha256);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException
                    or InvalidDataException or ArgumentException or FormatException)
                {
                    result.Children.Add(Muted("Could not read a single public certificate. Check the file format and permissions.", 13));
                }
            };
            body.Children.Add(ScenarioHeading("Can my client use it?"));
            body.Children.Add(Muted("Recognizing an algorithm only identifies the certificate fields. On a representative test client, compare the SHA-256 fingerprint, inspect the chain with the intended trust anchors and test the actual operation, such as TLS or signature verification. Record the application, OS build and result separately. A readable file does not prove trust, hardware custody or compatibility.", 12.5));
            return () => null;
        }, "Close", showCancel: false);
    }
}
