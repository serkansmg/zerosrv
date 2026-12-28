using Microsoft.Extensions.DependencyInjection;

namespace ZeroSrv.Controller;

public static class ControllerServiceExtensions
{
    /// <param name="tokenFile">The controller's authtoken.secret. Read for every request, so it may appear or change later.</param>
    public static void AddZeroTierController(this IServiceCollection services, Uri url, string tokenFile) =>
        services.AddHttpClient<ZeroTierControllerClient>(http =>
            {
                http.BaseAddress = url;
                http.Timeout = TimeSpan.FromSeconds(10);
            })
            .AddHttpMessageHandler(() => new TokenHandler(tokenFile))
            // The client factory logs request headers at Trace level; keep the token out of them.
            .RedactLoggedHeaders([ZeroTierControllerClient.AuthHeader]);

    private sealed class TokenHandler(string tokenFile) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string token;
            try
            {
                token = (await File.ReadAllTextAsync(tokenFile, ct)).Trim();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new ControllerException(ControllerError.Unauthorized, ex);
            }

            request.Headers.Add(ZeroTierControllerClient.AuthHeader, token);
            return await base.SendAsync(request, ct);
        }
    }
}
