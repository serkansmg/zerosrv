namespace SMG.BlazorComponents.Icons;

/// <summary>
/// Reads SVG icon files from embedded resources and caches their inner content.
/// Icons are stored as individual .svg files in the Icons/ folder (EmbeddedResource).
/// To add/change an icon: replace or add the .svg file → rebuild.
/// </summary>
public static class IconStore
{
    private static readonly Dictionary<string, string> _icons = new(StringComparer.OrdinalIgnoreCase);
    private static bool _loaded;
    private static readonly object _lock = new();

    /// <summary>
    /// Returns the inner SVG content (paths, circles, etc.) for the given icon name.
    /// The outer &lt;svg&gt; wrapper is stripped — SmgIcon.razor provides its own wrapper.
    /// </summary>
    public static string GetContent(string name)
    {
        EnsureLoaded();
        return _icons.TryGetValue(name, out var content) ? content : "";
    }

    /// <summary>
    /// Returns all available icon names.
    /// </summary>
    public static IReadOnlyCollection<string> GetAllNames()
    {
        EnsureLoaded();
        return _icons.Keys;
    }

    private static void EnsureLoaded()
    {
        if (_loaded) return;
        lock (_lock)
        {
            if (_loaded) return;
            LoadFromEmbeddedResources();
            _loaded = true;
        }
    }

    private static void LoadFromEmbeddedResources()
    {
        var assembly = typeof(IconStore).Assembly;
        var prefix = "SMG.BlazorComponents.Icons.";

        foreach (var resourceName in assembly.GetManifestResourceNames())
        {
            if (!resourceName.StartsWith(prefix) || !resourceName.EndsWith(".svg"))
                continue;

            // Extract icon name: "SMG.BlazorComponents.Icons.chevron-down.svg" → "chevron-down"
            var iconName = resourceName[prefix.Length..^4]; // Remove prefix and ".svg"

            using var stream = assembly.GetManifestResourceStream(resourceName);
            if (stream is null) continue;

            using var reader = new StreamReader(stream);
            var svg = reader.ReadToEnd();

            var innerContent = ExtractInnerContent(svg);
            if (!string.IsNullOrWhiteSpace(innerContent))
            {
                _icons[iconName] = innerContent;
            }
        }
    }

    /// <summary>
    /// Strips the outer &lt;svg ...&gt;...&lt;/svg&gt; wrapper and returns only the inner elements.
    /// </summary>
    private static string ExtractInnerContent(string svg)
    {
        // Find end of opening <svg ...> tag
        var svgStart = svg.IndexOf("<svg", StringComparison.Ordinal);
        if (svgStart < 0) return svg.Trim();

        var openEnd = svg.IndexOf('>', svgStart) + 1;

        // Find start of closing </svg> tag
        var closeStart = svg.LastIndexOf("</svg>", StringComparison.Ordinal);

        if (openEnd > 0 && closeStart > openEnd)
            return svg[openEnd..closeStart].Trim();

        return svg.Trim();
    }
}
