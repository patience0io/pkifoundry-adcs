using System.Text.Json.Serialization;

namespace PkiFoundryAdcs.Domain;

public enum QuestionType
{
    Text,
    Single,

    /// <summary>A checkbox. Checked saves "yes"; unchecked saves nothing.</summary>
    Confirm
}

public enum Sensitivity
{
    Low,
    Moderate,
    Hardened
}

public sealed class QuestionOption
{
    public required string Value { get; init; }

    public required string Label { get; init; }

    /// <summary>A short note shown under the question only while this option is selected, such as a platform requirement.</summary>
    public string Note { get; init; } = "";

    /// <summary>
    /// When another answer rules this option out, such as Windows Server 2022 with an ML-DSA CA. The option stays in
    /// the list, turned off, with the reason beside it.
    /// </summary>
    public OptionRule? UnavailableWhen { get; init; }

    /// <summary>An older choice that is no longer offered. It is listed only while it is the saved answer.</summary>
    public bool Retired { get; init; }

    /// <summary>
    /// For a preset, the answers choosing it puts on the page, by question, such as hierarchy-intent: ad-1. The person
    /// can change each one afterwards. Empty for an ordinary option.
    /// </summary>
    public IReadOnlyDictionary<string, string> Sets { get; init; } = new Dictionary<string, string>();
}

public sealed class OptionRule
{
    public required string Question { get; init; }

    [JsonPropertyName("equals")]
    public string? EqualsValue { get; init; }

    /// <summary>Any of these answers, such as a VM build that is not Hyper-V. Used instead of equals.</summary>
    public IReadOnlyList<string> In { get; init; } = [];

    public bool Matches(string? value) =>
        value is not null && (string.Equals(value, EqualsValue, StringComparison.Ordinal) || In.Contains(value, StringComparer.Ordinal));

    /// <summary>Why the option is off, shown beside it, such as "ML-DSA needs Windows Server 2025".</summary>
    public required string Reason { get; init; }
}

public sealed class QuestionCondition
{
    public required string Question { get; init; }

    [JsonPropertyName("equals")]
    public string? EqualsValue { get; init; }

    /// <summary>Any of these answers, such as crl or crl-ocsp. Used instead of equals.</summary>
    public IReadOnlyList<string> In { get; init; } = [];

    public bool Matches(string? value) =>
        value is not null && (string.Equals(value, EqualsValue, StringComparison.Ordinal) || In.Contains(value, StringComparer.Ordinal));
}

public sealed class Question
{
    public required string Id { get; init; }

    public required string Prompt { get; init; }

    /// <summary>Older single-paragraph help, shown as it is when a question has no hint or details.</summary>
    public string Help { get; init; } = "";

    /// <summary>One visible line: what a person needs before choosing, such as a consequence of the choice.</summary>
    public string Hint { get; init; } = "";

    /// <summary>Reference text behind the info button. Nothing a choice depends on belongs only here.</summary>
    public string Details { get; init; } = "";

    public required QuestionType Type { get; init; }

    public bool Required { get; init; }

    public Sensitivity Sensitivity { get; init; } = Sensitivity.Low;

    public IReadOnlyList<QuestionOption> Options { get; init; } = [];

    /// <summary>The design page section this question belongs to, such as ca or directory. Empty means the page is not split.</summary>
    public string Section { get; init; } = "";

    /// <summary>
    /// Asked under More options in its section, because the lab default or suggestion suits most labs, such as a CA's
    /// common name or an RPC port. It still has an answer, and More options opens when that answer is not the lab's own.
    /// </summary>
    public bool Advanced { get; init; }

    public QuestionCondition? When { get; init; }

    /// <summary>
    /// The answer a new lab starts with, such as 2025. The design page shows it selected and marked as the lab default
    /// instead of "Not answered". The person can change it.
    /// </summary>
    public string? Default { get; init; }

    /// <summary>
    /// Defaults that hold while another answer matches, checked in order before <see cref="Default"/>, such as the
    /// domain the servers join once the lab has a child domain.
    /// </summary>
    public IReadOnlyList<ConditionalDefault> Defaults { get; init; } = [];
}

/// <summary>A question's default while another answer matches.</summary>
public sealed class ConditionalDefault
{
    public required QuestionCondition When { get; init; }

    public required string Value { get; init; }
}

public sealed class Catalog
{
    public required string Id { get; init; }

    public required string Version { get; init; }

    public required IReadOnlyList<Question> Questions { get; init; }

    /// <summary>One catalog that asks every part's questions in order. A duplicate question id is an error.</summary>
    public static Catalog Combine(string id, params Catalog[] parts)
    {
        var questions = parts.SelectMany(part => part.Questions).ToList();
        var duplicate = questions.GroupBy(question => question.Id, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
            throw new InvalidDataException("Question '" + duplicate.Key + "' appears in more than one catalog part.");
        return new Catalog
        {
            Id = id,
            Version = string.Join("+", parts.Select(part => part.Id + "@" + part.Version)),
            Questions = questions
        };
    }
}

public static class CatalogInterpreter
{
    public static IReadOnlyList<Question> Visible(Catalog catalog, IReadOnlyDictionary<string, string> answers)
    {
        return catalog.Questions.Where(question => IsVisible(question, answers)).ToList();
    }

    /// <summary>The visible line under a question's prompt: the hint, or the older help when there is no hint or details.</summary>
    public static string VisibleHint(Question question) =>
        question.Hint.Length > 0 || question.Details.Length > 0 ? question.Hint : question.Help;

    /// <summary>The note for the selected option, or an empty string.</summary>
    public static string SelectedNote(Question question, IReadOnlyDictionary<string, string> answers) =>
        answers.TryGetValue(question.Id, out var value)
            ? question.Options.FirstOrDefault(option => option.Value == value)?.Note ?? ""
            : "";

    /// <summary>The answer a new lab starts with, or null.</summary>
    public static string? Default(Question question) => question.Default;

    /// <summary>The default for these answers: the first conditional default whose answer matches, or the plain default.</summary>
    public static string? Default(Question question, IReadOnlyDictionary<string, string> answers) =>
        question.Defaults.FirstOrDefault(item => answers.TryGetValue(item.When.Question, out var value) && item.When.Matches(value))?.Value
        ?? question.Default;

    /// <summary>True when a value is one of the question's defaults under any answers: one the person did not choose.</summary>
    public static bool IsAnyDefault(Question question, string? value) =>
        value is not null && (value == question.Default || question.Defaults.Any(item => item.Value == value));

    /// <summary>Why another answer rules this option out, or null when it is available.</summary>
    public static string? Unavailable(QuestionOption option, IReadOnlyDictionary<string, string> answers)
    {
        if (option.Value == "2022" && LabHierarchies.AnyMlDsa(answers))
            return "the CA design uses ML-DSA, which needs 2025";
        return option.UnavailableWhen is { } rule
            && answers.TryGetValue(rule.Question, out var value)
            && rule.Matches(value)
                ? rule.Reason
                : null;
    }

    /// <summary>The reason each visible answer is ruled out by another answer, such as Windows Server 2022 with ML-DSA.</summary>
    public static IReadOnlyList<string> Conflicts(Catalog catalog, IReadOnlyDictionary<string, string> answers) =>
        Visible(catalog, answers)
            .Select(question => answers.TryGetValue(question.Id, out var value)
                ? question.Options.FirstOrDefault(option => option.Value == value) is { } option ? Unavailable(option, answers) : null
                : null)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();

    public static bool IsVisible(Question question, IReadOnlyDictionary<string, string> answers)
    {
        if (question.When is null)
            return true;

        return answers.TryGetValue(question.When.Question, out var value) && question.When.Matches(value);
    }
}
