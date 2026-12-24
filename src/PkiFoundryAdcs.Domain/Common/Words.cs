using System.Globalization;

namespace PkiFoundryAdcs.Domain;

/// <summary>Counts that read as words: "1 template", "3 templates".</summary>
public static class Words
{
    public static string Count(int number, string one, string? many = null) =>
        number.ToString(CultureInfo.InvariantCulture) + " " + Of(number, one, many);

    /// <summary>The word alone, for when the number stands elsewhere in the sentence.</summary>
    public static string Of(int number, string one, string? many = null) => number == 1 ? one : many ?? one + "s";
}
