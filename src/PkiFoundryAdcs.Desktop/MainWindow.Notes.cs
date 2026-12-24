using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

/// <summary>The notes button and pane in the main window, and the source every guide's pane shares with it (ADR 034).</summary>
public partial class MainWindow
{
    private NotesSource? _notesSource;
    private NotesPane? _notesPane;

    /// <summary>Holds notes written in the designer until the lab is created.</summary>
    private LabProject? _designNotes;

    private LabProject NotesLab => _project ?? (_designNotes ??= ProjectStore.Create("New lab", DateTimeOffset.Now));

    private NotesSource Notes => _notesSource ??= new NotesSource
    {
        Lab = () => NotesLab,
        Saved = () => _project is not null,
        StepTitle = StepTitle,
        Changed = () =>
        {
            SaveProject();
            if (_steps.Count > 0)
                RenderStepper();
            ShowNoteCounts();
            if (ReportPanel.Visibility == Visibility.Visible)
                RefreshReport();
        }
    };

    private bool ReportHasNotes => ReportNotesBox.IsChecked == true;

    private void ReportNotes_Changed(object sender, RoutedEventArgs e) => RefreshReport();

    /// <summary>The report archive is made to be shared, so it asks before it takes the notes. Null when the person cancels.</summary>
    private bool? AskExportNotes()
    {
        if (LabNotes.Count(NotesLab) == 0 || !ReportHasNotes)
            return false;
        return ChoiceDialog.Ask(
            this,
            "Include the notes?",
            "This lab has notes. They can hold real names, addresses and error messages.",
            "Leave them out if you share the archive. Your lab file keeps them either way.",
            "Leave notes out",
            "Include notes",
            "Cancel") switch
        {
            Choice.Primary => false,
            Choice.Secondary => true,
            _ => null
        };
    }

    /// <summary>The step that is open. Empty for the report page and in the designer.</summary>
    private NotePlace CurrentNotePlace() =>
        new(_project is not null && _steps.Count > 0 ? _steps[_stepIndex].ModuleId ?? "" : "");

    private bool _switchingNotes;

    private void NotesToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (!_switchingNotes)
            ShowNotes(((ToggleButton)sender).IsChecked == true);
    }

    private void ShowNotes(bool open)
    {
        if (open && _notesPane is null)
        {
            _notesPane = new NotesPane(Notes, CurrentNotePlace);
            _notesPane.CloseRequested += () => ShowNotes(false);
            NotesDock.Child = _notesPane;
        }

        NotesDock.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        _switchingNotes = true;
        NotesButton.IsChecked = DesignNotesButton.IsChecked = open;
        _switchingNotes = false;
        FitNotes();
        FitPlan();
        if (open)
            _notesPane!.Refresh();
    }

    /// <summary>Call after the open step or page changes.</summary>
    private void RefreshNotes()
    {
        ShowNoteCounts();
        if (NotesDock.Visibility == Visibility.Visible)
            _notesPane?.Refresh();
    }

    private void ShowNoteCounts()
    {
        NotesPane.ShowCount(NotesButton, NotesLab, CurrentNotePlace().ModuleId is { Length: > 0 } step ? step : null);
        NotesPane.ShowCount(DesignNotesButton, NotesLab, null);
    }

    /// <summary>Beside the page when there is room. On a narrow window it goes over the inventory, or over the page.</summary>
    private void FitNotes()
    {
        if (Content is not FrameworkElement root)
            return;
        var beside = root.ActualWidth >= (_project is null ? 1500 : 1700);
        Grid.SetColumn(NotesDock, beside ? 3 : 1);
        Grid.SetColumnSpan(NotesDock, beside ? 1 : 2);
        NotesDock.Effect = beside ? null : new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 1, Opacity = 0.2, Color = Colors.Black };
    }

    /// <summary>Gives a guide window its own button and pane on the same thread.</summary>
    internal void AttachNotes(ImportObservationWindow guide) => guide.UseNotes(Notes, CurrentNotePlace().ModuleId);

    /// <summary>After a guide stops partway: opens the notes and asks what went wrong, unless it was reported in the guide.</summary>
    private void OfferIssue(ImportObservationWindow guide, DateTimeOffset opened)
    {
        if (guide.Ending != GuideEnding.Stopped || NotesLab.Notes.Any(note => note.Issue && note.At >= opened))
            return;
        ShowNotes(true);
        var place = guide.NotePlace;
        _notesPane!.Offer(place, "The guide stopped at \"" + place.GuidePage + "\". Report what went wrong?");
    }

    /// <summary>Moves notes written in the designer into the new lab.</summary>
    private void TakeDesignNotes(LabProject project)
    {
        if (_designNotes is null)
            return;
        project.Notes.AddRange(_designNotes.Notes);
        project.NotesAuthor = _designNotes.NotesAuthor;
        _designNotes = null;
    }

    /// <summary>Asks before text that was typed but not added is lost.</summary>
    private bool ConfirmDropDraft(string leaving)
    {
        if (!Notes.HasDraft)
            return true;
        var choice = ChoiceDialog.Ask(
            this,
            "A note is not added yet",
            "You typed a note and did not add it. It is lost if you " + leaving + ".",
            null,
            "Go back to it",
            "Leave without it",
            "Cancel");
        if (choice == Choice.Secondary)
        {
            Notes.Drafts.Clear();
            return true;
        }

        if (choice == Choice.Primary)
        {
            var step = Notes.Drafts.First(draft => !string.IsNullOrWhiteSpace(draft.Value)).Key;
            var index = _steps.FindIndex(item => (item.ModuleId ?? "") == step);
            if (index >= 0 && index != _stepIndex)
                ShowStep(index);
            ShowNotes(true);
        }

        return false;
    }
}
