using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace PayLink.Infrastructure.Persistence;

/// <summary>
/// Stores an enum in the database as UPPER_SNAKE_CASE text, as written in the ER diagram.
/// Example: DifferenceType.MissingAtPaylink is stored as "MISSING_AT_PAYLINK".
/// </summary>
public sealed class UpperSnakeEnumConverter<TEnum> : ValueConverter<TEnum, string>
    where TEnum : struct, Enum
{
    public UpperSnakeEnumConverter()
        : base(value => ToDatabase(value), text => FromDatabase(text))
    {
    }

    private static string ToDatabase(TEnum value) =>
        Regex.Replace(value.ToString(), "(?<!^)([A-Z])", "_$1").ToUpperInvariant();

    private static TEnum FromDatabase(string text) =>
        Enum.Parse<TEnum>(text.Replace("_", string.Empty), true);
}
