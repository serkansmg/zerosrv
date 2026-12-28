namespace SMG.BlazorComponents;

/// <summary>Visual tone of a modal message.</summary>
public enum SmgMsgVariant { Info, Success, Warning, Danger, Question }

/// <summary>A pending modal request rendered by <see cref="SmgMsgHost"/>.</summary>
public sealed class SmgMsgRequest
{
    public string? Title { get; init; }
    public string Message { get; init; } = "";
    public SmgMsgVariant Variant { get; init; } = SmgMsgVariant.Question;
    public string ConfirmText { get; init; } = SmgTexts.Ok;
    public string CancelText { get; init; } = SmgTexts.Cancel;
    public bool ShowCancel { get; init; } = true;

    /// <summary>Render the confirm button in the danger style (destructive actions).</summary>
    public bool DangerConfirm { get; init; }
}

/// <summary>
/// Scoped modal service. Inject it and <c>await</c> <see cref="Confirm"/> / <see cref="Alert"/>;
/// a single <c>&lt;SmgMsgHost/&gt;</c> mounted at the app root renders the dialog and resolves the task.
/// </summary>
public sealed class SmgMsgService
{
    /// <summary>The request currently on screen, or null when nothing is open.</summary>
    public SmgMsgRequest? Current { get; private set; }

    private TaskCompletionSource<bool>? _tcs;

    /// <summary>Raised when a dialog opens or closes; the host subscribes to re-render.</summary>
    public event Action? OnChange;

    /// <summary>Show a confirm dialog. Resolves true on confirm, false on cancel / backdrop click.</summary>
    public Task<bool> Confirm(string message, string? title = null,
        SmgMsgVariant variant = SmgMsgVariant.Question,
        string? confirmText = null, string? cancelText = null, bool dangerConfirm = false)
        => Open(new SmgMsgRequest
        {
            Message = message,
            Title = title,
            Variant = variant,
            ConfirmText = confirmText ?? SmgTexts.Ok,
            CancelText = cancelText ?? SmgTexts.Cancel,
            ShowCancel = true,
            DangerConfirm = dangerConfirm,
        });

    /// <summary>Show a single-button alert. Resolves once dismissed.</summary>
    public Task Alert(string message, string? title = null,
        SmgMsgVariant variant = SmgMsgVariant.Info, string? okText = null)
        => Open(new SmgMsgRequest
        {
            Message = message,
            Title = title,
            Variant = variant,
            ConfirmText = okText ?? SmgTexts.Ok,
            ShowCancel = false,
        });

    private Task<bool> Open(SmgMsgRequest request)
    {
        Current = request;
        _tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        OnChange?.Invoke();
        return _tcs.Task;
    }

    /// <summary>Close the dialog and resolve the awaiting task (true = confirmed).</summary>
    public void Resolve(bool result)
    {
        if (Current is null) return;
        Current = null;
        OnChange?.Invoke();
        _tcs?.TrySetResult(result);
        _tcs = null;
    }
}
