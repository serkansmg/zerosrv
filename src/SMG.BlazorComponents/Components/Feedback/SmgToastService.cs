namespace SMG.BlazorComponents;

/// <summary>Visual severity of a toast notification.</summary>
public enum SmgToastVariant { Info, Success, Warning, Danger }

/// <summary>A single live toast notification managed by <see cref="SmgToastService"/>.</summary>
public sealed class SmgToastMessage
{
    public Guid Id { get; } = Guid.NewGuid();
    public string Message { get; init; } = "";
    public string? Title { get; init; }
    public SmgToastVariant Variant { get; init; } = SmgToastVariant.Info;

    /// <summary>Auto-dismiss delay in ms; 0 keeps the toast until dismissed manually.</summary>
    public int DurationMs { get; init; } = 4000;

    /// <summary>True while the close animation plays, just before removal.</summary>
    public bool IsClosing { get; internal set; }
}

/// <summary>
/// Scoped toast service. Inject it anywhere and call <see cref="Show"/> / Success / Warning / Error / Info;
/// a single <c>&lt;SmgToastHost/&gt;</c> mounted at the app root renders the stack and handles dismissal.
/// </summary>
public sealed class SmgToastService
{
    private readonly List<SmgToastMessage> _toasts = new();

    /// <summary>Currently visible toasts (most recent last).</summary>
    public IReadOnlyList<SmgToastMessage> Toasts => _toasts;

    /// <summary>Stack corner: top-right | top-left | top-center | bottom-right | bottom-left | bottom-center.</summary>
    public string Position { get; set; } = "top-right";

    /// <summary>Raised whenever the toast list changes; the host subscribes to re-render.</summary>
    public event Action? OnChange;

    public SmgToastMessage Show(string message, SmgToastVariant variant = SmgToastVariant.Info,
        string? title = null, int durationMs = 4000)
    {
        var toast = new SmgToastMessage { Message = message, Title = title, Variant = variant, DurationMs = durationMs };
        _toasts.Add(toast);
        OnChange?.Invoke();
        if (durationMs > 0) Schedule(durationMs, () => Remove(toast.Id));
        return toast;
    }

    public SmgToastMessage Info(string message, string? title = null) => Show(message, SmgToastVariant.Info, title);
    public SmgToastMessage Success(string message, string? title = null) => Show(message, SmgToastVariant.Success, title);
    public SmgToastMessage Warning(string message, string? title = null) => Show(message, SmgToastVariant.Warning, title);
    public SmgToastMessage Error(string message, string? title = null) => Show(message, SmgToastVariant.Danger, title);

    /// <summary>Begin the close animation, then drop the toast once it finishes.</summary>
    public void Remove(Guid id)
    {
        var toast = _toasts.FirstOrDefault(t => t.Id == id);
        if (toast is null || toast.IsClosing) return;
        toast.IsClosing = true;
        OnChange?.Invoke();
        Schedule(180, () => { _toasts.Remove(toast); OnChange?.Invoke(); });
    }

    /// <summary>Dismiss everything immediately (no animation).</summary>
    public void Clear()
    {
        if (_toasts.Count == 0) return;
        _toasts.Clear();
        OnChange?.Invoke();
    }

    // One-shot off-thread delay; the host marshals OnChange back onto the renderer via InvokeAsync.
    private static void Schedule(int delayMs, Action action)
    {
        var timer = new System.Timers.Timer(delayMs) { AutoReset = false };
        timer.Elapsed += (_, _) => { timer.Dispose(); action(); };
        timer.Start();
    }
}
