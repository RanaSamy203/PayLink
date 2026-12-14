using System.Text.RegularExpressions;

namespace PayLink.Notifications.Domain;

public static class TemplateRenderer
{
    /// <summary>Replaces {name} placeholders. A placeholder without a value becomes an empty text.</summary>
    public static string Render(string template, IReadOnlyDictionary<string, string> values) =>
        Regex.Replace(template, @"\{(\w+)\}", match =>
            values.TryGetValue(match.Groups[1].Value, out var value) ? value : string.Empty);
}
