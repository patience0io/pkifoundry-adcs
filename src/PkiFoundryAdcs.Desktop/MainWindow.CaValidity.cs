using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

public partial class MainWindow
{
    private Button CaChoice(Panel panel, string id, string label, bool selected, string? reason, Action choose)
    {
        var button = new Button
        {
            Content = label, Padding = new Thickness(11, 6, 11, 6), Margin = new Thickness(0, 0, 5, 5),
            Style = Chip(selected && reason == null ? "ChipButtonPrimary" : "ChipButtonMuted")
        };
        AutomationProperties.SetAutomationId(button, id);
        AutomationProperties.SetName(button, label);
        AutomationProperties.SetHelpText(button, selected ? "Selected" : label);
        if (reason != null)
        {
            Explain(button, reason);
            button.Foreground = (System.Windows.Media.Brush)FindResource("Ink");
        }
        button.Click += (_, _) => choose();
        panel.Children.Add(button);
        return button;
    }

    private void EditCaTerm(HardenedDesign design, CaIdentity[] group, CaTerm original,
        IReadOnlyDictionary<CaTarget, CapabilityResult> facts, IReadOnlyDictionary<CaTier, CaState> states,
        DateOnly today, bool hardened, Action<HardenedDesign, string> apply)
    {
        var family = group[0].Target.Family;
        var initial = group.FirstOrDefault(c => c.Target.Tier == CaTier.Issuing)?.Algorithm ?? group[0].Algorithm;
        var size = initial;
        var term = original;
        var hasIssuer = original.IssuingYears.HasValue;
        var question = _workspace.Catalog.Questions.Single(q => q.Id == DesignAnswers.KeySizeQuestion(family));
        bool Existing(CaTier tier, int years) => size == initial && states[tier].Install != null && years == original.Years(tier);
        DateOnly End(CaTier tier, int years) => Existing(tier, years) ? states[tier].Expiry : today.AddYears(years);
        string? TermIssue()
        {
            if (term.IssuingYears >= term.RootYears) return "Choose an issuing lifetime shorter than the root.";
            foreach (var tier in states.Keys)
            {
                var years = term.Years(tier);
                if (CaTerm.Cutoff(size, hardened) is { } limit && End(tier, years) > limit)
                    return $"{size} must expire by {limit:dd MMM yyyy}.";
            }
            return term.IssuingYears is { } issuer
                ? CaTerm.ParentProblem(End(CaTier.Root, term.RootYears), End(CaTier.Issuing, issuer)) : null;
        }
        string? Blocked(string algorithm)
        {
            var reference = algorithm == initial && states[CaTier.Root].Install != null ? states[CaTier.Root].Start : today;
            if (CaTerm.MaxRootYears(algorithm, reference, hardened) < (hasIssuer ? 2 : 1))
                return $"No remaining {algorithm} lifetime fits this hierarchy.";
            foreach (var ca in group)
            {
                var tpm = ca.Provider?.Name == LabKeyStorage.TpmName;
                var reason = hardened ? HardenedDesigner.AlgorithmReason(design, ca.Target, algorithm, reference, facts[ca.Target], tpm)
                    : tpm && LabKeyStorage.TpmSupport(algorithm, facts[ca.Target].Tpm) == false ? "Outside the TPM limits from readiness." : null;
                if (reason != null) return ca.Host + " · " + reason;
            }
            return null;
        }

        CaPopup("Key size and validity", string.Join("    /    ", group.Select(c => c.Host)), DateIcon, body =>
        {
            var choices = new StackPanel();
            body.Children.Add(choices);
            var dates = new StackPanel();
            var schedule = new Expander { Header = "Signing and protection dates", Content = dates, Margin = new Thickness(0, 14, 0, 0) };
            if (hardened) body.Children.Add(schedule);
            dates.Children.Add(Muted("Dates are planned in UTC. Include the final CRL when setting the last signing date.", 12));
            var fields = new Dictionary<CaTarget, (TextBox Last, TextBox Through)>();
            foreach (var ca in group.Where(_ => hardened))
            {
                var tier = ca.Target.Tier;
                var local = design.Overrides.SingleOrDefault(o => o.Target == ca.Target);
                var end = End(tier, term.Years(tier));
                var row = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
                dates.Children.Add(row);
                var left = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
                var right = new StackPanel();
                row.Children.Add(left);
                row.Children.Add(right);
                fields[ca.Target] = (KeyField(left, tier + " · Last signature", Iso(local?.LastSignature ?? end.AddDays(-1))),
                    KeyField(right, tier + " · Protect through", Iso(local?.ProtectionThrough ?? end)));
            }

            void SetTerm(CaTerm next, bool reset = false)
            {
                foreach (var (target, pair) in fields)
                {
                    var previous = End(target.Tier, term.Years(target.Tier));
                    if (!reset && (next.Years(target.Tier) == term.Years(target.Tier)
                        || pair.Last.Text != Iso(previous.AddDays(-1)) || pair.Through.Text != Iso(previous))) continue;
                    var end = End(target.Tier, next.Years(target.Tier));
                    pair.Last.Text = Iso(end.AddDays(-1));
                    pair.Through.Text = Iso(end);
                }
                term = next;
                Render();
            }

            void AddYears(CaTier tier)
            {
                var root = tier == CaTier.Root;
                var years = term.Years(tier);
                var end = End(tier, years);
                var source = Existing(tier, years) && states[tier].Observed ? "Observed" : "Projected";
                choices.Children.Add(SectionHeading(root ? "Root CA" : "Issuing CA", $"{source} expiry  {end:dd MMM yyyy}", null, false));
                var row = new WrapPanel();
                choices.Children.Add(row);
                var id = root ? LabCa.QuestionRootValidity : LabCa.QuestionIssuingValidity;
                var options = _workspace.Catalog.Questions.Single(q => q.Id == id).Options.Where(o => !o.Retired)
                    .Select(o => int.Parse(o.Value, CultureInfo.InvariantCulture)).Append(years)
                    .Append(CaTerm.Suggested(size, today, hasIssuer, hardened).Years(tier))
                    .Append(!root && Existing(CaTier.Root, term.RootYears) ? 1 : years)
                    .Append(root ? Math.Min(20, CaTerm.MaxRootYears(size, today, hardened)) : Math.Min(10, term.RootYears - 1))
                    .Where(n => n >= (root && hasIssuer ? 2 : 1)).Distinct().Order();
                foreach (var n in options)
                {
                    var reason = !root && n >= term.RootYears ? "The issuer must expire before the root."
                        : CaTerm.Cutoff(size, hardened) is { } limit && End(tier, n) > limit ? $"{size} must expire by {limit:dd MMM yyyy}." : null;
                    if (!root) reason ??= CaTerm.ParentProblem(End(CaTier.Root, term.RootYears), End(tier, n));
                    CaChoice(row, $"Years-{tier}-{n}", n == 1 ? "1 year" : $"{n} years", n == years, reason, () =>
                    {
                        if (!root) SetTerm(term with { IssuingYears = n });
                        else SetTerm(new(n, term.IssuingYears >= n ? Math.Min(n - 1, (n + 1) / 2) : term.IssuingYears));
                    });
                }
            }

            void Render()
            {
                choices.Children.Clear();
                var reset = MediaCard("\uE72C", "Use suggested", "SuggestedTerms");
                reset.Click += (_, _) => SetTerm(CaTerm.Suggested(size, today, hasIssuer, hardened), reset: true);
                choices.Children.Add(SectionHeading(question.Prompt, !hasIssuer ? "Root CA" : family == "pqc" ? "The root follows the ML-DSA hierarchy." : "Shared by this hierarchy", reset, true));
                var sizes = new WrapPanel();
                choices.Children.Add(sizes);
                foreach (var option in question.Options.Where(o => !o.Retired))
                    CaChoice(sizes, "Size-" + option.Value, option.Label, option.Value == size, Blocked(option.Value), () =>
                    {
                        if (size == option.Value) return;
                        size = option.Value;
                        SetTerm(CaTerm.Suggested(size, today, hasIssuer, hardened));
                    });

                AddYears(CaTier.Root);
                if (hasIssuer) AddYears(CaTier.Issuing);
                var warning = Blocked(size) ?? TermIssue();
                var info = warning ?? (CaTerm.Cutoff(size, hardened) is { } limit
                    ? $"Plan expiry by {limit:dd MMM yyyy}." + (End(CaTier.Root, term.RootYears).Year > 2030 ? " Plan migration during the post-2030 deprecation period." : "")
                    : "Changing the key size updates suggested lifetimes.");
                if (hasIssuer && term.LimitLeafValidity && family != "pqc") info += " New workload templates are capped at 365 days.";
                var note = Muted(info, 12.5);
                if (warning != null) note.Foreground = PendingInk;
                choices.Children.Add(note);
            }
            Render();
            return () =>
            {
                if ((Blocked(size) ?? TermIssue()) is { } reason) return reason;
                if (!hardened)
                {
                    apply(design with { Overrides = group.Select(c => new CaOverride(c.Target)
                        { ValidityYears = term.Years(c.Target.Tier) }).ToArray() }, size);
                    return null;
                }
                var next = HardenedDesigner.PlanTerms(design, family, term, today);
                string DateError(string error) { schedule.IsExpanded = true; return error; }
                var overrides = next.Overrides.ToList();
                foreach (var (target, pair) in fields)
                {
                    if (!Parse(pair.Last.Text, out var last) || !Parse(pair.Through.Text, out var through))
                        return DateError("Enter dates as yyyy-MM-dd.");
                    if (last < today || last > End(target.Tier, term.Years(target.Tier)) || through < last)
                        return DateError($"Check {target.Tier} dates. Sign within the CA lifetime and protect the key through the final signature.");
                    if (size == "RSA-2048" && through > CaTerm.Rsa2048Limit)
                        return DateError("RSA-2048 protection must end by 31 Dec 2030. Review the signing and protection dates.");
                    var index = overrides.FindIndex(o => o.Target == target);
                    overrides[index] = overrides[index] with { LastSignature = last, ProtectionThrough = through };
                }
                apply(next with { Overrides = overrides }, size);
                return null;
            };
        });
        static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        static bool Parse(string value, out DateOnly date) =>
            DateOnly.TryParseExact(value.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }
}
