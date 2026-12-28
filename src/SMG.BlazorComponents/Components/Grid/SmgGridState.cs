namespace SMG.BlazorComponents.Grid;

public class SmgGridState
{
    public int CurrentPage { get; set; } = 1;
    public int PageSize { get; set; } = 25;
    public int TotalCount { get; set; }
    public int TotalPages => (int)Math.Ceiling((double)TotalCount / PageSize);

    public string? SortField { get; set; }
    public SmgSortDirection SortDirection { get; set; } = SmgSortDirection.None;

    public List<SmgFilterDescriptor> Filters { get; set; } = new();
    public string? SearchTerm { get; set; }
}

public enum SmgSortDirection { None, Ascending, Descending }

public class SmgFilterDescriptor
{
    public string Field { get; set; } = string.Empty;
    public SmgFilterOperator Operator { get; set; } = SmgFilterOperator.Contains;
    public object? Value { get; set; }
    public object? ValueTo { get; set; }
}

public enum SmgFilterOperator
{
    Equals, NotEquals, Contains, StartsWith, EndsWith,
    GreaterThan, GreaterThanOrEqual, LessThan, LessThanOrEqual,
    Between, In, IsNull, IsNotNull
}

public class SmgPageChangedEventArgs
{
    public int Page { get; set; }
    public int PageSize { get; set; }
}

public class SmgSortChangedEventArgs
{
    public string? Field { get; set; }
    public SmgSortDirection Direction { get; set; }
}

public class SmgSearchChangedEventArgs
{
    public string SearchTerm { get; set; } = string.Empty;
    public List<string> FilterableFields { get; set; } = new();
}

public class SmgFilterChangedEventArgs
{
    public List<SmgFilterDescriptor> Filters { get; set; } = new();
    public string? SearchTerm { get; set; }
}
