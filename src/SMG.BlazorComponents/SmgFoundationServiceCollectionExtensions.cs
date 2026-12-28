using Microsoft.Extensions.DependencyInjection;

namespace SMG.BlazorComponents;

/// <summary>DI helpers for the SMG.BlazorComponents foundation.</summary>
public static class SmgFoundationServiceCollectionExtensions
{
    /// <summary>
    /// Registers foundation services that need a host: <see cref="SmgToastService"/> and
    /// <see cref="SmgMsgService"/>. Mount <c>&lt;SmgToastHost/&gt;</c> and <c>&lt;SmgMsgHost/&gt;</c>
    /// once at the app root (an interactive layout) so the circuit shares one instance.
    /// </summary>
    public static IServiceCollection AddSmgFoundation(this IServiceCollection services)
    {
        services.AddScoped<SmgToastService>();
        services.AddScoped<SmgMsgService>();
        return services;
    }
}
