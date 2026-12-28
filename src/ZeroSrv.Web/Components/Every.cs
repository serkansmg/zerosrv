using Microsoft.AspNetCore.Components;

namespace ZeroSrv.Web.Components;

/// <summary>Repeats an action while the page is open, without overlapping. Renders nothing.</summary>
public sealed class Every : ComponentBase, IDisposable
{
    private PeriodicTimer? _timer;

    [Parameter, EditorRequired] public int Seconds { get; set; }
    [Parameter, EditorRequired] public EventCallback Do { get; set; }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender) return;
        _timer = new PeriodicTimer(TimeSpan.FromSeconds(Seconds));
        // Disposing the timer ends the loop.
        while (await _timer.WaitForNextTickAsync()) await Do.InvokeAsync();
    }

    public void Dispose() => _timer?.Dispose();
}
