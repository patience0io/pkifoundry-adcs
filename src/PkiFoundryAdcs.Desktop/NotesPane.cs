using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

/// <summary>What the notes panes share: the lab they write to, how to save it, and text typed but not added yet.</summary>
public sealed class NotesSource
{
    public required Func<LabProject> Lab { get; init; }

    /// <summary>Saves the lab and updates the counts in the main window.</summary>
    public required Action Changed { get; init; }

    public required Func<string, string> StepTitle { get; init; }

    /// <summary>False in the designer, before there is a lab file to save to.</summary>
    public required Func<bool> Saved { get; init; }

    /// <summary>Text not added yet, by step. It stays while the person moves between steps and guides.</summary>
    public Dictionary<string, string> Drafts { get; init; } = new(StringComparer.Ordinal);

    public bool HasDraft => Drafts.Values.Any(text => !string.IsNullOrWhiteSpace(text));
}

/// <summary>The notes thread for one step, one guide or the whole lab (ADR 034). It opens beside the page.</summary>
public sealed class NotesPane : Border
{
    private enum Filter
    {
        Step,
        Lab,
        Issues
    }

    private static readonly Brush Teal = Paint("#347A78");
    private static readonly Brush TealInk = Paint("#0F5C5A");
    private static readonly Brush Slate = Paint("#64748B");
    private static readonly Brush Edge = Paint("#E2E8F0");
    private static readonly Brush Amber = Paint("#92400E");
    private static readonly Brush AmberFill = Paint("#FFFBEB");
    private static readonly Brush AmberEdge = Paint("#FCD34D");

    private readonly NotesSource _source;
    private readonly Func<NotePlace> _place;
    private readonly StackPanel _filters = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 6) };
    private readonly StackPanel _items = new();
    private readonly ScrollViewer _scroller;
    private readonly TextBlock _saving = new() { FontSize = 12, Foreground = Slate, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _where = new() { FontSize = 11.5, Foreground = Slate, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
    private readonly TextBlock _error = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBox _box = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 64, MaxHeight = 150, MaxLength = LabNotes.MaxText, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(6, 4, 6, 4) };
    private readonly TextBlock _nameLabel = new() { FontSize = 12, Foreground = Slate, Margin = new Thickness(0, 6, 0, 2) };
    private readonly ContentControl _name = new() { Focusable = false };
    private readonly Border _offer = new() { Visibility = Visibility.Collapsed };
    private Filter _filter = Filter.Step;
    private NotePlace? _offered;
    private string? _shownFor;
    private bool _loadingDraft;

    /// <summary>The person closed the pane with its own button.</summary>
    public event Action? CloseRequested;

    public NotesPane(NotesSource source, Func<NotePlace> place)
    {
        _source = source;
        _place = place;
        Width = 340;
        Background = Paint("#F8FAFC");
        BorderBrush = Edge;
        BorderThickness = new Thickness(1, 0, 0, 0);
        Padding = new Thickness(12, 10, 12, 12);
        SetId(this, "NotesPane");

        var root = new DockPanel();
        var top = new StackPanel();
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        var heading = new DockPanel();
        var close = Action("NotesClose", "Hide", "ChipButtonMuted", () => CloseRequested?.Invoke());
        close.Margin = new Thickness(8, 0, 0, 0);
        close.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(close, Dock.Right);
        heading.Children.Add(close);
        var words = new StackPanel();
        words.Children.Add(new TextBlock { Text = "Notes", FontWeight = FontWeights.SemiBold, FontSize = 15 });
        words.Children.Add(_saving);
        heading.Children.Add(words);
        top.Children.Add(heading);
        top.Children.Add(_filters);

        var add = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(add, Dock.Bottom);
        root.Children.Add(add);
        SetId(_offer, "NotesOffer");
        add.Children.Add(_offer);
        SetId(_where, "NotesWhere");
        add.Children.Add(_where);
        SetId(_box, "NotesBox");
        AutomationProperties.SetName(_box, "Write a note or an issue");
        _box.TextChanged += (_, _) =>
        {
            if (!_loadingDraft && _shownFor is { } step)
            {
                _source.Drafts[step] = _box.Text;
                _error.Visibility = Visibility.Collapsed;
            }
        };
        _box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                Add(issue: _offered is not null);
            }
        };
        add.Children.Add(_box);
        add.Children.Add(_nameLabel);
        add.Children.Add(_name);
        SetId(_error, "NotesError");
        _error.Foreground = (Brush)Application.Current.FindResource("ErrorInk");
        add.Children.Add(_error);
        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(Action("NotesAdd", "Add note", "ChipButtonPrimary", () => Add(false), "Ctrl+Enter also adds it."));
        buttons.Children.Add(Action("NotesReport", "Report an issue", "ChipButtonAccent", () => Add(true), "An issue stays open until you write what fixed it. It never stops you from recording the step."));
        add.Children.Add(buttons);
        add.Children.Add(new TextBlock { Text = "Do not paste passwords or private keys.", FontSize = 11, Foreground = Slate, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), ToolTip = LabNotes.NoSecrets });

        _scroller = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _items };
        SetId(_items, "NotesThread");
        root.Children.Add(_scroller);
        Child = root;
    }

    /// <summary>Shows the thread for where the person is now, with the text they had not added there.</summary>
    public void Refresh(bool toEnd = true)
    {
        var lab = _source.Lab();
        var step = _place().ModuleId;
        if (_shownFor != step)
        {
            if (_offered?.ModuleId != step)
                DropOffer();
            _shownFor = step;
            _loadingDraft = true;
            _box.Text = _source.Drafts.GetValueOrDefault(step, "");
            _loadingDraft = false;
            _error.Visibility = Visibility.Collapsed;
        }

        _saving.Text = _source.Saved() ? "Notes save immediately" : "Kept with the lab when you create it";
        if (step.Length == 0 && _filter == Filter.Step)
            _filter = Filter.Lab;
        ShowFilters(lab, step);
        ShowWhere();
        ShowName(lab);
        ShowItems(lab, step);
        if (toEnd)
            _scroller.ScrollToEnd();
    }

    /// <summary>Keeps the line above the box current while the person moves through a guide.</summary>
    public void ShowWhere()
    {
        var place = _offered ?? _place();
        var parts = new[] { place.ModuleId.Length == 0 ? "The whole lab" : _source.StepTitle(place.ModuleId), place.Machine, place.GuidePage, place.Command };
        _where.Text = "On: " + string.Join(" · ", parts.Where(part => !string.IsNullOrEmpty(part)));
    }

    /// <summary>After a guide stops partway: asks what went wrong, and keeps the page it stopped on.</summary>
    public void Offer(NotePlace place, string prompt)
    {
        _offered = place;
        var line = new DockPanel();
        var no = Action("NotesOfferDismiss", "Not now", "ChipButtonMuted", () =>
        {
            DropOffer();
            ShowWhere();
        });
        no.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(no, Dock.Right);
        line.Children.Add(no);
        line.Children.Add(new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Foreground = Amber, VerticalAlignment = VerticalAlignment.Center });
        _offer.Child = line;
        _offer.Background = AmberFill;
        _offer.BorderBrush = AmberEdge;
        _offer.BorderThickness = new Thickness(1);
        _offer.CornerRadius = new CornerRadius(8);
        _offer.Padding = new Thickness(10, 8, 8, 8);
        _offer.Margin = new Thickness(0, 0, 0, 8);
        _offer.Visibility = Visibility.Visible;
        ShowWhere();
        _box.Focus();
    }

    private void DropOffer()
    {
        _offered = null;
        _offer.Visibility = Visibility.Collapsed;
    }

    private void Add(bool issue)
    {
        var errors = LabNotes.Add(_source.Lab(), _offered ?? _place(), _box.Text, issue, Who(), DateTimeOffset.Now);
        if (!Report(errors, _error))
            return;
        if (_shownFor is { } step)
            _source.Drafts.Remove(step);
        _loadingDraft = true;
        _box.Text = "";
        _loadingDraft = false;
        DropOffer();
        if (_filter == Filter.Issues && !issue)
            _filter = _place().ModuleId.Length == 0 ? Filter.Lab : Filter.Step;
        _source.Changed();
        Refresh();
        _box.Focus();
    }

    private string? Who() => _name.Content switch
    {
        ComboBox choice => choice.SelectedItem as string,
        TextBox typed => typed.Text,
        _ => null
    };

    private void ShowName(LabProject lab)
    {
        var roster = LabNotes.Roster(lab);
        var current = Who() is { Length: > 0 } typed ? typed : lab.NotesAuthor;
        Control field;
        if (roster.Count > 0)
        {
            field = new ComboBox { ItemsSource = roster, SelectedItem = roster.FirstOrDefault(name => string.Equals(name, current, StringComparison.OrdinalIgnoreCase)) };
            field.ToolTip = "In a ceremony, notes carry a participant's name.";
        }
        else
        {
            field = new TextBox { Text = current ?? "", MaxLength = LabNotes.MaxName, Padding = new Thickness(6, 3, 6, 3), ToolTip = "Optional. This lab remembers it. Foundry does not check it, and does not read your Windows account name." };
        }

        SetId(field, "NotesName");
        AutomationProperties.SetName(field, "Your name");
        _name.Content = field;
        _nameLabel.Text = roster.Count > 0 ? "You are" : "Your name (optional)";
    }

    private void ShowFilters(LabProject lab, string step)
    {
        _filters.Children.Clear();
        void Choice(Filter filter, string id, string text)
        {
            var on = _filter == filter;
            var button = Action(id, text, on ? "ChipButtonAccent" : "ChipButtonMuted", () =>
            {
                _filter = filter;
                Refresh();
            });
            button.Padding = new Thickness(9, 3, 9, 3);
            button.Margin = new Thickness(0, 0, 6, 0);
            AutomationProperties.SetItemStatus(button, on ? "Selected" : "");
            _filters.Children.Add(button);
        }

        if (step.Length > 0)
            Choice(Filter.Step, "NotesFilterStep", "This step");
        Choice(Filter.Lab, "NotesFilterLab", "Whole lab");
        var open = LabNotes.OpenIssues(lab).Count;
        Choice(Filter.Issues, "NotesFilterIssues", "Open issues" + (open > 0 ? " (" + open + ")" : ""));
    }

    private void ShowItems(LabProject lab, string step)
    {
        _items.Children.Clear();
        var items = _filter switch
        {
            Filter.Issues => LabNotes.Thread(lab).Where(item => item.Note?.IsOpenIssue == true).ToList(),
            Filter.Step => LabNotes.Thread(lab, step),
            _ => LabNotes.Thread(lab)
        };
        if (items.Count == 0)
        {
            _items.Children.Add(new TextBlock
            {
                Text = _filter == Filter.Issues ? "No open issues." : "Nothing yet. Write what happened, what you decided, or what went wrong. Notes go in the lab report. They are not evidence.",
                Foreground = Slate,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0)
            });
            return;
        }

        var number = 0;
        foreach (var item in items)
            _items.Children.Add(Card(item, ++number));
    }

    private Border Card(ThreadItem item, int number)
    {
        var note = item.Note;
        var system = item.FromFoundry || note?.IsRemoved == true;
        var who = item.Who.Length == 0 ? "No name" : item.Who;
        var line = new DockPanel();
        var avatar = new Border
        {
            Width = 28,
            Height = 28,
            CornerRadius = new CornerRadius(14),
            Background = system ? Slate : Teal,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 0, 8, 0),
            Child = new TextBlock { Text = system ? "PF" : LabNotes.Initials(item.Who == LabNotes.RecordedNote ? "" : item.Who), Foreground = Brushes.White, FontSize = 10.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        DockPanel.SetDock(avatar, Dock.Left);
        line.Children.Add(avatar);
        var body = new StackPanel();
        line.Children.Add(body);

        var where = string.Join(" · ", new[]
        {
            _filter == Filter.Step ? "" : item.ModuleId.Length == 0 ? "The lab" : _source.StepTitle(item.ModuleId),
            note is null ? "" : LabNotes.Where(note)
        }.Where(part => part.Length > 0));
        body.Children.Add(new TextBlock { Text = (system && note is not null ? "Removed" : who) + " · " + ProjectOverviews.When(item.At, DateTimeOffset.Now), FontSize = 11, Foreground = Slate, TextWrapping = TextWrapping.Wrap });
        if (where.Length > 0)
            body.Children.Add(new TextBlock { Text = where, FontSize = 11, Foreground = Slate, TextWrapping = TextWrapping.Wrap });
        if (item.AfterCloseout)
            body.Children.Add(new TextBlock { Text = "Added after closeout", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Slate });
        if (note is { Issue: true, IsRemoved: false })
        {
            body.Children.Add(new Border
            {
                Background = note.IsOpenIssue ? AmberFill : Paint("#E6F1F0"),
                BorderBrush = note.IsOpenIssue ? AmberEdge : Paint("#99C5C3"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(7, 1, 7, 1),
                Margin = new Thickness(0, 3, 0, 1),
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = new TextBlock { Text = note.IsOpenIssue ? "Open issue" : note.Accepted ? "Accepted" : "Resolved", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = note.IsOpenIssue ? Amber : TealInk }
            });
        }

        var text = new TextBlock { Text = note?.IsRemoved == true ? LabNotes.State(note, Local) : item.Text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0), Foreground = system ? Slate : (Brush)Application.Current.FindResource("Ink") };
        SetId(text, "NotesText-" + number);
        body.Children.Add(text);
        if (note is { ClosedAt: not null, IsRemoved: false })
            body.Children.Add(new TextBlock { Text = LabNotes.State(note, Local), FontSize = 12, FontStyle = FontStyles.Italic, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        if (note is { IsRemoved: false })
            body.Children.Add(NoteActions(note, number));

        var card = new Border
        {
            Background = system ? Brushes.Transparent : Brushes.White,
            BorderBrush = note?.IsOpenIssue == true ? AmberEdge : Edge,
            BorderThickness = new Thickness(system ? 0 : 1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, system ? 3 : 8, 8, system ? 3 : 8),
            Margin = new Thickness(0, 0, 0, 6),
            Child = line
        };
        SetId(card, "NotesItem-" + number);
        return card;
    }

    /// <summary>Close or remove, each with its own small form in the card, so nothing happens on one click.</summary>
    private StackPanel NoteActions(StepNote note, int number)
    {
        var host = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        void Buttons()
        {
            host.Children.Clear();
            var row = new WrapPanel();
            if (note.IsOpenIssue)
            {
                row.Children.Add(Small("NotesResolve-" + number, "Resolve", () => Ask("What fixed it?", "Resolve", LabNotes.MaxResolution, text => LabNotes.Close(_source.Lab(), note.Id, text, false, Who(), DateTimeOffset.Now))));
                row.Children.Add(Small("NotesAccept-" + number, "Accept as is", () => Ask("Why is this accepted?", "Accept", LabNotes.MaxResolution, text => LabNotes.Close(_source.Lab(), note.Id, text, true, Who(), DateTimeOffset.Now))));
            }

            row.Children.Add(Small("NotesRemove-" + number, "Remove", () => Ask("Remove this text? A line stays that says who removed it and when.", "Remove", null, _ => LabNotes.Remove(_source.Lab(), note.Id, Who(), DateTimeOffset.Now))));
            host.Children.Add(row);
        }

        void Ask(string question, string action, int? length, Func<string?, IReadOnlyList<string>> apply)
        {
            host.Children.Clear();
            host.Children.Add(new TextBlock { Text = question, FontSize = 12, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
            TextBox? answer = null;
            if (length is { } max)
            {
                answer = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 44, MaxHeight = 110, MaxLength = max, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                SetId(answer, "NotesAnswer");
                AutomationProperties.SetName(answer, question);
                host.Children.Add(answer);
            }

            var problem = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)Application.Current.FindResource("ErrorInk"), Visibility = Visibility.Collapsed };
            SetId(problem, "NotesAnswerError");
            if (answer is not null)
                answer.TextChanged += (_, _) => problem.Visibility = Visibility.Collapsed;
            host.Children.Add(problem);
            var row = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            row.Children.Add(Action("NotesConfirm", action, "ChipButtonPrimary", () =>
            {
                if (!Report(apply(answer?.Text), problem))
                    return;
                _source.Changed();
                Refresh(toEnd: false);
            }));
            row.Children.Add(Action("NotesKeep", "Cancel", "ChipButtonMuted", Buttons));
            host.Children.Add(row);
            answer?.Focus();
        }

        Buttons();
        return host;
    }

    private static string Local(DateTimeOffset at) => ProjectOverviews.When(at, DateTimeOffset.Now);

    private static bool Report(IReadOnlyList<string> errors, TextBlock target)
    {
        target.Text = string.Join(Environment.NewLine, errors);
        target.Visibility = errors.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        return errors.Count == 0;
    }

    private static Button Small(string id, string text, Action click)
    {
        var button = Action(id, text, "ChipButtonMuted", click);
        button.Padding = new Thickness(8, 2, 8, 2);
        button.FontSize = 11.5;
        button.Margin = new Thickness(0, 0, 6, 0);
        return button;
    }

    private static Button Action(string id, string text, string style, Action click, string? tip = null)
    {
        var button = new Button { Content = text, Style = (Style)Application.Current.FindResource(style), ToolTip = tip };
        SetId(button, id);
        button.Click += (_, _) => click();
        return button;
    }

    private static void SetId(DependencyObject element, string id) => AutomationProperties.SetAutomationId(element, id);

    private static SolidColorBrush Paint(string hex)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }

    /// <summary>The round chat button. Its badge has the number of notes, amber while an issue is open.</summary>
    public static void ShowCount(ToggleButton button, LabProject lab, string? moduleId)
    {
        var count = LabNotes.Count(lab, moduleId);
        var open = LabNotes.OpenIssues(lab, moduleId).Count;
        button.Tag = count == 0 ? null : count > 9 ? "9+" : count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        button.BorderThickness = new Thickness(open > 0 ? 2 : 1);
        var name = "Notes" + (count > 0 ? ", " + count : "") + (open > 0 ? ", " + open + (open == 1 ? " open issue" : " open issues") : "");
        AutomationProperties.SetName(button, name);
        button.ToolTip = name + ". Write a note or report an issue here.";
    }

    /// <summary>The small count beside a step in the list. Null when nobody wrote anything there.</summary>
    public static Border? RailBadge(LabProject lab, string moduleId)
    {
        var count = LabNotes.Count(lab, moduleId);
        if (count == 0)
            return null;
        var open = LabNotes.OpenIssues(lab, moduleId).Count > 0;
        var badge = new Border
        {
            MinWidth = 16,
            Height = 16,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(4, 0, 4, 0),
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = open ? Paint("#F59E0B") : Paint("#DCEEEA"),
            ToolTip = count + (count == 1 ? " note" : " notes") + (open ? ", with an open issue" : ""),
            Child = new TextBlock { Text = count > 9 ? "9+" : count.ToString(System.Globalization.CultureInfo.InvariantCulture), FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = open ? Brushes.White : TealInk, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        SetId(((TextBlock)badge.Child), "StepNotes-" + moduleId);
        return badge;
    }
}
