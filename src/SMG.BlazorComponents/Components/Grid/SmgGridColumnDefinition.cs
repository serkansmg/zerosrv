using Microsoft.AspNetCore.Components;

namespace SMG.BlazorComponents.Grid;

public class SmgGridColumnDefinition<TItem>
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string? Field { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Width { get; set; }
    public bool Sortable { get; set; }
    public bool Filterable { get; set; }
    public bool Visible { get; set; } = true;
    public bool Frozen { get; set; }
    public string? CssClass { get; set; }
    public RenderFragment<TItem>? Template { get; set; }
    public Func<TItem, object?>? ValueGetter { get; set; }
    public string? Format { get; set; }
    public SmgTextAlignment Alignment { get; set; } = SmgTextAlignment.Left;
    public SmgFilterType FilterType { get; set; } = SmgFilterType.Text;
    public IEnumerable<SmgFilterOption>? FilterOptions { get; set; }
}

public enum SmgTextAlignment { Left, Center, Right }

public enum SmgFilterType { Text, Select, MultiSelect, Date, DateRange, Number, Boolean }

public class SmgFilterOption
{
    public string Text { get; set; } = string.Empty;
    public object? Value { get; set; }
}
