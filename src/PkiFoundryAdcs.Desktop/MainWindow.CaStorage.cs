using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

public partial class MainWindow
{
    private ComboBoxItem HsmProviderRow(HsmProviderOption option, string algorithm)
    {
        var p = option.Provider;
        var row = new StackPanel { MaxWidth = 514 };
        row.Children.Add(new TextBlock { Text = p.Name, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold });
        var detail = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
        row.Children.Add(detail);
        var description = $"{p.Vendor} · {p.Type} · {p.Category}";
        var meta = Muted(description, 11.5);
        meta.VerticalAlignment = VerticalAlignment.Center;
        detail.Children.Add(meta);
        void Tag(string text) => detail.Children.Add(Pill(text, (Brush)FindResource("Banner"), (Brush)FindResource("BannerInk")));
        if (!p.IsCurrent) Tag(p.Status);
        if (option.Problem != null) Tag(option.Problem);
        else if (option.OtherAlgorithm is { } other) Tag($"{other} · Verify {algorithm}");

        var item = new ComboBoxItem { Content = row, IsEnabled = option.Selectable };
        // Keep the registered name separate from all visible labels and warnings.
        TextSearch.SetText(item, p.Name);
        AutomationProperties.SetName(item, p.Name);
        var note = option.Problem ?? (option.OtherAlgorithm is { } label ? $"Name mentions {label}. " : "")
            + $"Verify {algorithm} support on the target device.";
        var help = $"{description} · {p.Status} · {note}";
        AutomationProperties.SetHelpText(item, help);
        item.ToolTip = help;
        ToolTipService.SetShowOnDisabled(item, true);
        return item;
    }

    private void EditDevice(HardenedDesign design, CaOverride local, CaIdentity ca, CapabilityResult facts,
        bool hyperV, bool hardened, bool twoTier, Func<KeyDevice, string?> targetProblem, Action<HardenedDesign> update, bool requireHsm = false)
    {
        var target = ca.Target;
        var policy = design.Policy.Effective(target.Tier);
        var current = ca.Provider;
        var setup = current?.Setup ?? new DeviceSetup();
        string? Disabled(KeyDevice device)
        {
            if (requireHsm && device is not (KeyDevice.PhysicalHsm or KeyDevice.CloudHsm))
                return "This experiment requires a physical or cloud HSM.";
            if (!hardened && (device == KeyDevice.Software || !twoTier && device == KeyDevice.CloudHsm)) return null;
            return targetProblem(device) ?? HardenedDesigner.DeviceReason(policy, target, device, facts);
        }
        KeyDevice[] devices = [KeyDevice.VirtualTpm, KeyDevice.PhysicalTpm, KeyDevice.PhysicalHsm, KeyDevice.CloudHsm];
        var previous = current?.Device == KeyDevice.Unknown && current.Name == LabKeyStorage.TpmName
            ? KeyDevice.VirtualTpm : current?.Device;
        var selected = previous is { } device && Disabled(device) == null ? device
            : current == null && !hardened ? KeyDevice.Software : KeyDevice.PhysicalHsm;
        bool Software() => selected == KeyDevice.Software;
        bool Tpm() => selected is KeyDevice.VirtualTpm or KeyDevice.PhysicalTpm;
        var csp = current?.Api == LabKeyStorage.CspApi && target.Family == "rsa";
        var root = target.Tier == CaTier.Root;
        CaPopup(root ? "Root CA key storage" : "Issuing CA key storage", ca.Host + "    /    " + ca.Algorithm, DeviceIcon, body =>
        {
            var kinds = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, -10, 4) };
            body.Children.Add(kinds);
            Button Kind(string glyph, string name, string hint, bool on)
            {
                var content = new StackPanel();
                var title = new DockPanel();
                var mark = SelectionMark(on);
                DockPanel.SetDock(mark, Dock.Right);
                title.Children.Add(mark);
                title.Children.Add(CaIcon(glyph));
                title.Children.Add(new TextBlock { Text = name, FontSize = 15, FontWeight = FontWeights.SemiBold });
                content.Children.Add(title);
                content.Children.Add(Muted(hint, 12));
                var card = SelectionCard(content, on, "Storage_" + name, "Storage-" + name, name, hint, hint);
                kinds.Children.Add(card);
                return card;
            }
            if (requireHsm)
                body.Children.Add(Muted("Experimental · Check the vendor’s Windows KSP for ML-DSA generation and signing under CertSvc. A catalog entry or PKCS#11 simulator alone cannot prove support. Cloud use needs an approved network path and may incur charges. Keep credentials outside Foundry.", 12.5));
            var rule = !hardened ? "Choose where to generate the key."
                : policy.Custody == CustodyRequirement.DedicatedHsm ? "A dedicated physical HSM is required."
                : policy.MinimumLevel > 0 ? "Check the module and approved mode before installation."
                : "Hardened requires hardware generation.";
            var heading = SectionHeading("Device", rule, null, false);
            body.Children.Add(heading);
            var choices = new WrapPanel();
            body.Children.Add(choices);

            var platform = new StackPanel();
            body.Children.Add(platform);
            platform.Children.Add(SectionHeading("Windows provider", "KSP", null, false));
            platform.Children.Add(Muted(LabKeyStorage.TpmName, 13));
            var hsm = new StackPanel();
            body.Children.Add(hsm);
            var apis = new WrapPanel();
            var entries = Muted("", 12);
            entries.VerticalAlignment = VerticalAlignment.Center;
            entries.Margin = new Thickness(0, 0, 10, 5);
            hsm.Children.Add(SectionHeading("Provider catalog", "", apis, false));
            var provider = new ComboBox { IsEditable = true, IsTextSearchEnabled = true, MinHeight = 34, MaxDropDownHeight = 304 };
            AutomationProperties.SetAutomationId(provider, "ProviderCatalog");
            AutomationProperties.SetName(provider, "Windows provider");
            hsm.Children.Add(provider);
            var hint = Muted("", 12);
            hint.Margin = new Thickness(0, 4, 0, 0);
            AutomationProperties.SetAutomationId(hint, "ProviderHint");
            hsm.Children.Add(hint);
            IReadOnlyList<HsmProviderOption> options = [];
            void ProviderHint(string text)
            {
                if (Software())
                {
                    hint.Text = "Built into Windows Server. No additional device required.";
                    return;
                }
                var name = text.Trim();
                if (name.Length == 0)
                {
                    hint.Text = $"Pick a provider or type its registered name. Verify {ca.Algorithm} support on your HSM.";
                    return;
                }
                var option = options.FirstOrDefault(o => o.Provider.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                var issue = LabCaChoices.Problem(target, new(csp ? "csp" : "ksp", name, selected), hardened);
                var status = option == null ? "Custom name" : option.OtherAlgorithm is { } other
                    ? $"The name specifies {other}" : option.Provider.IsCurrent ? option.Provider.Vendor : "Legacy provider";
                hint.Text = issue ?? $"{status} · Confirm registration and {ca.Algorithm} support on your HSM.";
            }
            provider.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, e) =>
            {
                if (e.OriginalSource is TextBox box) ProviderHint(box.Text);
            }), handledEventsToo: true);
            var setupPanel = new StackPanel();
            if (hardened) body.Children.Add(setupPanel);

            var id = KeyField(setupPanel, "Device ID or VM reference · required before installation", selected == current?.Device ? current.DeviceId : null);
            var details = new StackPanel { Margin = new Thickness(4, 5, 12, 0) };
            var advanced = new Expander { Header = "Recovery, access and machine settings", Content = details,
                Margin = new Thickness(0, 6, 0, 0) };
            setupPanel.Children.Add(advanced);
            var recovery = Pick(details, "Recovery", setup.Recovery,
                r => policy.RequireRestore && r == RecoveryMethod.Rebuild ? "Restoration required by policy." : null);
            var restore = new CheckBox { Content = "Restoration supported (indeterminate if unknown)", IsThreeState = true,
                IsChecked = setup.RestoreSupported };
            details.Children.Add(restore);
            var auth = Pick(details, "Authentication mechanism · configure credentials outside Foundry", setup.Authentication, a => a switch
            {
                ProviderAuthentication.VendorPlaintext when design.Policy.Profile == HardenedProfile.HighAssurance => "High Assurance prohibits plaintext.",
                ProviderAuthentication.FactoryDefault or ProviderAuthentication.SharedAdmin => "Use a dedicated identity.",
                _ => null
            });
            var host = KeyField(details, "Assigned host (optional)", setup.Host);
            var instance = KeyField(details, "Guest instance ID", local.MachineInstance ?? facts.Guest?.MachineInstance);
            var usb = new CheckBox { Content = "Direct USB attachment", IsChecked = setup.DirectUsb };
            details.Children.Add(usb);
            if (!setup.DirectUsb && (hyperV || facts.Host?.UsbPassthrough == UsbCapability.Unsupported
                || facts.Guest is { Platform: LabPlatform.HyperV, Confidence: PlatformConfidence.Service }))
                Explain(usb, "Direct USB attachment is unavailable on Hyper-V.");
            var online = new StackPanel();
            details.Children.Add(online);
            var connector = KeyField(online, "Online connector · private IPv4 address and port", setup.Connector);
            var discovery = new StackPanel();
            setupPanel.Children.Add(new Expander { Header = facts.ObservedAt == null ? "Discovery pending" : $"Discovery · {facts.ObservedAt:dd MMM yyyy}",
                Content = discovery, Margin = new Thickness(0, 6, 0, 0) });
            if (facts.Host != null) discovery.Children.Add(Muted(facts.Host.HostSummary(), 12));
            if (facts.Tpm != null) discovery.Children.Add(Muted(LabKeyStorage.TpmLimits(facts.Tpm), 12));
            if (current != null) discovery.Children.Add(Muted(HardenedDesigner.Guidance(current), 12));
            discovery.Children.Add(Muted(string.Join(" ", facts.Issues), 12));

            void Catalog(bool useCsp)
            {
                csp = useCsp;
                apis.Children.Clear();
                if (!Software()) apis.Children.Add(entries);
                CaChoice(apis, "Api-ksp", "KSP", !csp, null, () => { if (csp) Catalog(false); });
                CaChoice(apis, "Api-csp", "CSP", csp, target.Family == "rsa" ? null : "Only RSA supports a legacy CSP.",
                    () => { if (!csp) Catalog(true); });
                provider.ItemsSource = null;
                provider.Text = "";
                if (Tpm()) return;
                if (Software())
                {
                    provider.IsEditable = false;
                    provider.ItemsSource = csp ? new[] { LabKeyStorage.DefaultRsaCsp, LabKeyStorage.StrongRsaCsp }
                        : new[] { LabKeyStorage.SoftwareName };
                    provider.SelectedItem = current?.Device == KeyDevice.Software && (current.Api == "csp") == csp
                        ? current.Name : provider.Items[0];
                    ProviderHint("");
                    return;
                }
                provider.IsEditable = true;
                options = LabCaChoices.HsmProviders(target, csp ? "csp" : "ksp", hardened);
                entries.Text = $"{options.Count(o => o.Selectable)} selectable · {options.Count} total";
                provider.ItemsSource = options.Select(o => HsmProviderRow(o, ca.Algorithm)).ToArray();
                provider.Text = current is { Device: KeyDevice.PhysicalHsm or KeyDevice.CloudHsm or KeyDevice.Unknown } && current.Name != LabKeyStorage.TpmName
                    && (current.Api == "csp") == csp ? current.Name : "";
                ProviderHint(provider.Text);
            }

            void Render()
            {
                kinds.Children.Clear();
                var software = Kind(TemplateGlyph, "Software", hardened ? "Available in standard labs" : "Use a Windows provider", Software());
                if (hardened || requireHsm)
                {
                    Explain(software, Disabled(KeyDevice.Software)!);
                    software.Opacity = 0.52;
                }
                else if (!Software())
                    software.Click += (_, _) => { selected = KeyDevice.Software; Catalog(false); Render(); };
                var hardware = Kind(DeviceIcon, "Hardware", "Generate inside the device", !Software());
                if (Software())
                    hardware.Click += (_, _) =>
                    {
                        selected = devices.First(d => Disabled(d) == null);
                        Catalog(false);
                        Render();
                    };
                heading.Visibility = choices.Visibility = Software() ? Visibility.Collapsed : Visibility.Visible;
                choices.Children.Clear();
                foreach (var device in devices)
                    CaChoice(choices, "KeyDevice-" + device, StorageLabel(device), selected == device, Disabled(device), () =>
                    {
                        if (device == selected) return;
                        selected = device;
                        if (!Tpm() && provider.ItemsSource == null) Catalog(csp);
                        id.Text = selected == current?.Device ? current.DeviceId ?? "" : "";
                        Render();
                    });
                platform.Visibility = Tpm() ? Visibility.Visible : Visibility.Collapsed;
                hsm.Visibility = Tpm() ? Visibility.Collapsed : Visibility.Visible;
                usb.Visibility = selected == KeyDevice.PhysicalHsm ? Visibility.Visible : Visibility.Collapsed;
                online.Visibility = !Tpm() && !root ? Visibility.Visible : Visibility.Collapsed;
            }
            Catalog(csp);
            Render();
            static string? Value(TextBox box) => box.Text.Trim() is { Length: > 0 } value ? value : null;
            return () =>
            {
                if (Disabled(selected) is { } reason) return reason;
                var name = Tpm() ? LabKeyStorage.TpmName : Software() ? provider.SelectedItem as string ?? "" : provider.Text.Trim();
                var api = !Tpm() && csp ? "csp" : "ksp";
                var choice = new CaProvider(api, name, selected);
                if (LabCaChoices.Problem(target, choice, hardened) is { } error) return error;
                if (!hardened)
                {
                    update(design with { Overrides = [local with { Provider = choice }] });
                    return null;
                }
                var direct = selected == KeyDevice.PhysicalHsm && usb.IsChecked == true;
                var address = !Tpm() && !root ? Value(connector) : null;
                if (direct && !usb.IsEnabled || address != null && (direct || HardenedDesigner.Endpoint(address) == null))
                {
                    advanced.IsExpanded = true;
                    return "Check USB support or use a private IPv4 address and port for the connector.";
                }
                if (policy.RequireRestore && Picked<RecoveryMethod>(recovery) == RecoveryMethod.Rebuild
                    || design.Policy.Profile == HardenedProfile.HighAssurance && Picked<ProviderAuthentication>(auth) == ProviderAuthentication.VendorPlaintext)
                {
                    advanced.IsExpanded = true;
                    return "Review recovery and authentication for this profile.";
                }
                var authentication = Picked<ProviderAuthentication>(auth);
                if (Tpm() && authentication == ProviderAuthentication.Unknown) authentication = ProviderAuthentication.Device;
                var selectedProvider = new CaProvider(api, name, selected, Value(id))
                {
                    Setup = new(direct, address, Picked<RecoveryMethod>(recovery), authentication, restore.IsChecked, Value(host))
                };
                var entry = local with { Provider = selectedProvider, MachineInstance = Value(instance) };
                var next = design with { Overrides = design.Overrides.Where(o => o.Target != target).Append(entry).ToArray() };
                var conflicts = HardenedDesigner.Conflicts(next, target, selectedProvider, ca.Algorithm, hyperV,
                    DateOnly.FromDateTime(DateTime.UtcNow), facts);
                var blocking = conflicts.Where(c => !facts.HostBlockers.Contains(c) && c != "Provider supports the algorithm"
                    && !c.StartsWith("At least ", StringComparison.Ordinal)).ToList();
                if (blocking.Count > 0)
                {
                    advanced.IsExpanded = true;
                    return string.Join(" · ", blocking);
                }
                update(next);
                return null;
            };
        });
    }
}
