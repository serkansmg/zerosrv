namespace SMG.BlazorComponents.Grid;

public static class SmgPaging
{
    public static int LastPage(int totalCount, int pageSize) => Math.Max(1, (totalCount + pageSize - 1) / pageSize);

    /// <summary>The rows of a page, or of the last page when the requested one no longer exists.</summary>
    public static IEnumerable<T> Page<T>(this IReadOnlyCollection<T> rows, int page, int pageSize) =>
        rows.Skip((Math.Min(page, LastPage(rows.Count, pageSize)) - 1) * pageSize).Take(pageSize);
}
