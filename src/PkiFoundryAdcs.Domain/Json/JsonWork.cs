using System.Text.Json;
using System.Text.Json.Serialization;

namespace PkiFoundryAdcs.Domain;

public static class JsonSettings
{
    public static JsonSerializerOptions Strict { get; } = Create();

    public static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DictionaryKeyPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = false,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            ReadCommentHandling = JsonCommentHandling.Disallow,
            AllowTrailingCommas = false,
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return options;
    }
}

public sealed class ParseResult<T>
{
    private ParseResult(T? value, IReadOnlyList<string> errors)
    {
        Value = value;
        Errors = errors;
    }

    public T? Value { get; }

    public IReadOnlyList<string> Errors { get; }

    public bool IsSuccess => Value is not null && Errors.Count == 0;

    public static ParseResult<T> Ok(T value) => new(value, []);

    public static ParseResult<T> Fail(IReadOnlyList<string> errors)
    {
        if (errors.Count == 0)
            throw new ArgumentException("A failed result needs at least one error.", nameof(errors));
        return new(default, errors);
    }

    public static ParseResult<T> Fail(params string[] errors) => Fail((IReadOnlyList<string>)errors);
}

public static class ForbiddenKeys
{
    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        "privateKey",
        "private_key",
        "private-key",
        "password",
        "secret",
        "pin",
        "passphrase"
    };

    public static IReadOnlyList<string> Find(JsonElement element)
    {
        var found = new List<string>();
        Walk(element, "$", found);
        return found;
    }

    private static void Walk(JsonElement element, string path, List<string> found)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    var next = path + "." + property.Name;
                    if (Names.Contains(property.Name))
                        found.Add(next);
                    Walk(property.Value, next, found);
                }
                break;
            case JsonValueKind.Array:
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    Walk(item, path + "[" + index + "]", found);
                    index++;
                }
                break;
        }
    }
}

public static class DocumentReader
{
    public static ParseResult<T> Read<T>(string json, string expectedVersion)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Disallow,
                AllowTrailingCommas = false
            });
        }
        catch (JsonException ex)
        {
            return ParseResult<T>.Fail("The file is not valid JSON. " + ex.Message);
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return ParseResult<T>.Fail("The file must be a JSON object.");

            var forbidden = ForbiddenKeys.Find(document.RootElement);
            if (forbidden.Count > 0)
            {
                var messages = forbidden.Select(path => "Forbidden field " + path + ".").ToArray();
                return ParseResult<T>.Fail(messages);
            }

            if (!document.RootElement.TryGetProperty("schemaVersion", out var versionProperty)
                || versionProperty.ValueKind != JsonValueKind.String)
            {
                return ParseResult<T>.Fail("schemaVersion is missing.");
            }

            var version = versionProperty.GetString();
            if (!string.Equals(version, expectedVersion, StringComparison.Ordinal))
            {
                return ParseResult<T>.Fail(
                    "This file uses schema version '" + version + "'. This version of PKI Foundry for AD CS reads " + expectedVersion + " only.");
            }

            try
            {
                var value = JsonSerializer.Deserialize<T>(json, JsonSettings.Strict);
                if (value is null)
                    return ParseResult<T>.Fail("The file was empty.");
                return ParseResult<T>.Ok(value);
            }
            catch (JsonException ex)
            {
                return ParseResult<T>.Fail(ex.Message);
            }
        }
    }
}

public static class Fence
{
    public static string Unwrap(string text)
    {
        var trimmed = text.Trim();
        if (!trimmed.StartsWith("```", StringComparison.Ordinal))
            return trimmed;

        var firstNewline = trimmed.IndexOf('\n');
        if (firstNewline < 0)
            return trimmed;

        var body = trimmed[(firstNewline + 1)..];
        var end = body.LastIndexOf("```", StringComparison.Ordinal);
        if (end >= 0)
            body = body[..end];
        return body.Trim();
    }
}
