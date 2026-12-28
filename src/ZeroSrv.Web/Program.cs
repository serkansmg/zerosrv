using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Microsoft.EntityFrameworkCore;
using SMG.BlazorComponents;
using ZeroSrv.Controller;
using ZeroSrv.Web.Backup;
using ZeroSrv.Web.Components;
using ZeroSrv.Web.Data;
using ZeroSrv.Web.Development;
using ZeroSrv.Web.Rules;
using ZeroSrv.Web.Security;
using ZeroSrv.Web.Transfer;

// The image has no shell or curl, so the panel checks itself for Docker.
if (args is ["health"])
{
    using var probe = new HttpClient { Timeout = TimeSpan.FromSeconds(11) };
    var port = Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS") ?? "8080";
    try { return (await probe.GetAsync($"http://127.0.0.1:{port}/health")).IsSuccessStatusCode ? 0 : 1; }
    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return 1; }
}

var builder = WebApplication.CreateBuilder(args);
if (args is [ZtncuiImport.Command]) return await ZtncuiImport.RunAsync(builder.Configuration, Console.Out);
if (RecoveryCommands.Matches(args)) builder.Logging.ClearProviders();

builder.Services.AddRazorComponents().AddInteractiveServerComponents()
    // The rule editor sends its text in one message; the default limit of 32 KB would drop the connection.
    .AddHubOptions(o => o.MaximumReceiveMessageSize = 512 * 1024);
builder.Services.AddLocalization();
builder.Services.AddSmgFoundation();
builder.AddZeroSrvSecurity();
builder.Services.AddScoped<RuleService>();
builder.Services.AddScoped<BanService>();
builder.Services.AddScoped<BackupService>();

if (builder.Configuration["Controller:Url"] is { Length: > 0 } url)
{
    var tokenFile = builder.Configuration["Controller:TokenFile"]
        ?? throw new InvalidOperationException("Controller:TokenFile is not set.");
    builder.Services.AddZeroTierController(new Uri(url), tokenFile);
    builder.Services.AddScoped<IZeroTierController>(s =>
        new AuthorizedController(s.GetRequiredService<ZeroTierControllerClient>(), s.GetRequiredService<ICurrentUser>(),
            s.GetRequiredService<IDbContextFactory<AppDbContext>>()));
}
else if (builder.Environment.IsDevelopment())
{
    builder.Services.AddSingleton<SampleController>();
    builder.Services.AddScoped<IZeroTierController>(s =>
        new AuthorizedController(s.GetRequiredService<SampleController>(), s.GetRequiredService<ICurrentUser>(),
            s.GetRequiredService<IDbContextFactory<AppDbContext>>()));
}
else
{
    throw new InvalidOperationException("Controller:Url is not set.");
}

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
if (RecoveryCommands.Matches(args)) return await RecoveryCommands.RunAsync(app.Services, args, Console.Out);

var setup = app.Services.GetRequiredService<SetupService>();
await setup.InitializeAsync();

app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error", createScopeForErrors: true);
    app.UseHsts();
}

app.Use((context, next) =>
{
    var headers = context.Response.Headers;
    headers.ContentSecurityPolicy =
        "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; " +
        "object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";
    headers.XContentTypeOptions = "nosniff";
    headers["Referrer-Policy"] = "same-origin";
    return next();
});

string[] cultures = ["en", "tr"];
app.UseRequestLocalization(o => o
    .SetDefaultCulture("en").AddSupportedCultures(cultures).AddSupportedUICultures(cultures));

app.UseRateLimiter();
app.UseAuthentication();
app.Use((context, next) =>
{
    var path = context.Request.Path;
    var isPage = HttpMethods.IsGet(context.Request.Method)
        && context.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase)
        && !path.StartsWithSegments("/language");
    var target = !isPage ? null
        : setup.IsNeeded ? "/setup"
        : path == "/setup" ? "/login"
        : context.User.HasClaim(c => c.Type == SecurityExtensions.MustChangePasswordClaim) ? "/account/password"
        : null;
    if (target is null || path == target) return next();
    context.Response.Redirect(target);
    return Task.CompletedTask;
});
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets().AllowAnonymous();

app.MapGet("/language/{culture}", (string culture, HttpContext context) =>
{
    if (cultures.Contains(culture))
    {
        context.Response.Cookies.Append(
            CookieRequestCultureProvider.DefaultCookieName,
            CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(culture)),
            new CookieOptions
            {
                MaxAge = TimeSpan.FromDays(365),
                HttpOnly = true,
                Secure = context.Request.IsHttps,
                SameSite = SameSiteMode.Lax
            });
    }
    return Results.LocalRedirect("/");
}).AllowAnonymous();

app.MapPost("/logout", async (HttpContext context, IAntiforgery antiforgery, SignInManager<AppUser> signIn) =>
{
    if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest();
    await signIn.SignOutAsync();
    return Results.LocalRedirect("/login");
}).AllowAnonymous();

// For Docker's health check. Says nothing about the controller's address or version.
app.MapGet("/health", async (IServiceProvider services, AppDbContext db, CancellationToken ct) =>
{
    if (!await db.Database.CanConnectAsync(ct)) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    var controller = "ok";
    try
    {
        if (services.GetService<ZeroTierControllerClient>() is { } client) await client.GetStatusAsync(ct);
    }
    catch (ControllerException) { controller = "unreachable"; }
    // The panel itself works without the controller, so this stays 200.
    return Results.Ok(new { status = "ok", controller });
}).AllowAnonymous();

app.MapBackup();
app.MapNetworkExport();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

await app.RunAsync();
return 0;

/// <summary>Entry point, visible to the integration tests.</summary>
public partial class Program;
