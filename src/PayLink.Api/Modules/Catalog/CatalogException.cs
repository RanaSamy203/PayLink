namespace PayLink.Api.Modules.Catalog;

public enum CatalogErrorKind
{
    Validation,
    NotFound,
    Conflict,
}

public sealed class CatalogException(CatalogErrorKind kind, string message, IReadOnlyList<string>? errors = null) : Exception(message)
{
    public CatalogErrorKind Kind { get; } = kind;

    public IReadOnlyList<string> Errors { get; } = errors ?? [];
}
