using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using ZeroSrv.Controller;

namespace ZeroSrv.Web.Security;

public static class RequestUser
{
    /// <summary>
    /// For endpoints that use the pages' services: pages get the user from their connection, here it comes from the request.
    /// </summary>
    public static async ValueTask<object?> Filter(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        ((IHostEnvironmentAuthenticationStateProvider)http.RequestServices.GetRequiredService<AuthenticationStateProvider>())
            .SetAuthenticationState(Task.FromResult(new AuthenticationState(http.User)));
        try { return await next(context); }
        catch (ControllerException ex)
        {
            return ex.Error switch
            {
                ControllerError.Forbidden => Results.Forbid(),
                ControllerError.NotFound => Results.NotFound(),
                _ => Results.StatusCode(StatusCodes.Status502BadGateway)
            };
        }
    }
}
