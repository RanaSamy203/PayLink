using System.Text.RegularExpressions;
using PayLink.Contracts;

namespace PayLink.Api.Modules.Catalog;

/// <summary>Business validation for catalog changes. Returns a list of readable errors (empty = valid).</summary>
public static class CatalogValidator
{
    private static readonly Regex CodePattern = new("^[A-Z0-9_]{2,50}$", RegexOptions.Compiled);
    private static readonly Regex FieldNamePattern = new("^[a-z][a-z0-9_]{0,49}$", RegexOptions.Compiled);

    public static List<string> ValidateBiller(BillerRequest request)
    {
        var errors = ValidateBillerFields(request.Name, request.BaseUrl, request.TimeoutSeconds);
        if (string.IsNullOrWhiteSpace(request.Code) || !CodePattern.IsMatch(request.Code))
        {
            errors.Add("Code must be 2 to 50 characters: capital letters, digits or underscore.");
        }

        return errors;
    }

    public static List<string> ValidateBillerUpdate(BillerUpdateRequest request) =>
        ValidateBillerFields(request.Name, request.BaseUrl, request.TimeoutSeconds);

    public static List<string> ValidateService(ServiceRequest request, BillerProtocol protocol)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > 200)
        {
            errors.Add("Service name is required (200 characters at most).");
        }

        if (request.MinAmount <= 0)
        {
            errors.Add("MinAmount must be greater than zero.");
        }

        if (request.MaxAmount < request.MinAmount)
        {
            errors.Add("MaxAmount must not be less than MinAmount.");
        }

        if (decimal.Round(request.MinAmount, 2) != request.MinAmount || decimal.Round(request.MaxAmount, 2) != request.MaxAmount)
        {
            errors.Add("Amounts can have at most 2 decimal places.");
        }

        if (protocol == BillerProtocol.BatchCsv && request.SupportsInquiry)
        {
            errors.Add("A batch (CSV) biller has no live bill inquiry, so SupportsInquiry must be false.");
        }

        var fields = request.InputFields ?? [];
        if (fields.Count == 0)
        {
            errors.Add("At least one input field is required (for example meter_number or phone_number).");
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in fields)
        {
            if (string.IsNullOrWhiteSpace(field.Name) || !FieldNamePattern.IsMatch(field.Name))
            {
                errors.Add($"Input field name '{field.Name}' must be lower case letters, digits or underscore, starting with a letter.");
            }
            else if (!seen.Add(field.Name))
            {
                errors.Add($"Input field '{field.Name}' is listed more than once.");
            }

            if (string.IsNullOrWhiteSpace(field.Label))
            {
                errors.Add($"Input field '{field.Name}' needs a label.");
            }

            if (!string.IsNullOrWhiteSpace(field.ValidationRegex) && !IsValidRegex(field.ValidationRegex))
            {
                errors.Add($"Input field '{field.Name}' has an invalid validation pattern.");
            }
        }

        return errors;
    }

    private static List<string> ValidateBillerFields(string name, string baseUrl, int timeoutSeconds)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(name) || name.Length > 200)
        {
            errors.Add("Name is required (200 characters at most).");
        }

        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            errors.Add("BaseUrl must be an absolute http or https address.");
        }

        if (timeoutSeconds is < 1 or > 120)
        {
            errors.Add("TimeoutSeconds must be between 1 and 120.");
        }

        return errors;
    }

    private static bool IsValidRegex(string pattern)
    {
        try
        {
            _ = new Regex(pattern, RegexOptions.None, TimeSpan.FromMilliseconds(100));
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
