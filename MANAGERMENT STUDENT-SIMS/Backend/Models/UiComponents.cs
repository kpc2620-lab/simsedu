namespace MANAGERMENT_STUDENT_SIMS.Models;

public sealed class HeaderViewModel
{
    public string Eyebrow { get; init; } = "SIMS UNIVERSITY PORTAL";
    public string Title { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public string BreadcrumbRoot { get; init; } = "Home";
    public bool ShowSearch { get; init; }
}

public sealed class ButtonViewModel
{
    public string Text { get; init; } = string.Empty;
    public string Type { get; init; } = "button";
    public string Variant { get; init; } = "primary";
    public string CssClass { get; init; } = string.Empty;
    public string? Icon { get; init; }
}

public sealed class InputViewModel
{
    public string Name { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string Type { get; init; } = "text";
    public string Value { get; init; } = string.Empty;
    public string Placeholder { get; init; } = string.Empty;
    public string Autocomplete { get; init; } = string.Empty;
    public string Icon { get; init; } = "user";
    public string? Error { get; init; }
}

public sealed record BadgeViewModel(string Text, string Variant = "neutral");

public sealed class TableViewModel
{
    public IReadOnlyList<string> Headers { get; init; } = [];
    public IReadOnlyList<IReadOnlyList<string>> Rows { get; init; } = [];
    public string EmptyText { get; init; } = "No data";
}

public sealed class PaginationViewModel
{
    public int CurrentPage { get; init; } = 1;
    public int TotalPages { get; init; } = 1;
    public string Action { get; init; } = "Index";
}
