using System.Net;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ZeroSrv.Web.Data;
using ZeroSrv.Web.Security;

namespace ZeroSrv.Tests;

/// <summary>The whole panel with sample networks and an empty, temporary database.</summary>
public sealed partial class PanelFactory : WebApplicationFactory<Program>
{
    public const string Code = "TEST-CODE", Password = "uzun bir test cumlesi";
    public Dictionary<string, string> Settings { get; } = [];
    private readonly string _data = Directory.CreateTempSubdirectory("zerosrv-test-").FullName;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("DataDirectory", _data);
        builder.UseSetting("Setup:Code", Code);
        foreach (var (key, value) in Settings) builder.UseSetting(key, value);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_data)) Directory.Delete(_data, recursive: true);
    }

    public HttpClient Browser()
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Accept.ParseAdd("text/html");
        return client;
    }

    /// <summary>Loads the page, then submits its form including the antiforgery token.</summary>
    public static async Task<HttpResponseMessage> SubmitAsync(HttpClient browser, string path, params (string Name, string Value)[] fields)
    {
        var html = await browser.GetStringAsync(path);
        var form = fields.ToDictionary(f => f.Name, f => f.Value);
        form["__RequestVerificationToken"] = WebUtility.HtmlDecode(AntiforgeryToken().Match(html).Groups[1].Value);
        if (Handler().Match(html) is { Success: true } handler) form["_handler"] = handler.Groups[1].Value;
        return await browser.PostAsync(path, new FormUrlEncodedContent(form));
    }

    public static Task<HttpResponseMessage> SetUpAsync(HttpClient browser, string code = Code, string password = Password) =>
        SubmitAsync(browser, "/setup", ("Input.Code", code), ("Input.Name", "serkan"),
            ("Input.Password", password), ("Input.Confirmation", password));

    public static Task<HttpResponseMessage> SignInAsync(HttpClient browser, string name, string password, string path = "/login") =>
        SubmitAsync(browser, path, ("Input.Name", name), ("Input.Password", password));

    /// <summary>Path and query of the redirect, or null when the response is a page.</summary>
    public static string? Target(HttpResponseMessage response) =>
        response.Headers.Location is { } url ? new Uri(new Uri("http://localhost"), url).PathAndQuery : null;

    public async Task<AppUser> AddUserAsync(string name, UserRole role)
    {
        await using var scope = Services.CreateAsyncScope();
        var user = new AppUser { UserName = name, Role = role };
        var result = await scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>().CreateAsync(user, Password);
        Assert.True(result.Succeeded);
        return user;
    }

    public async Task<AppUser> FindAsync(string id)
    {
        await using var db = await Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return await db.Users.AsNoTracking().SingleAsync(u => u.Id == id);
    }

    public async Task<AppUser?> FindByNameAsync(string name)
    {
        await using var db = await Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.UserName == name);
    }

    /// <summary>What an open page of this user would hold: the claims from the moment it was opened.</summary>
    public CurrentUser As(AppUser? user) => new(
        new FixedAuthentication(user),
        Services.GetRequiredService<IDbContextFactory<AppDbContext>>(),
        Services.GetRequiredService<IOptions<IdentityOptions>>());

    public UserService UsersAs(AppUser user) => new(
        Services.GetRequiredService<IServiceScopeFactory>(), As(user), Services.GetRequiredService<IOptions<IdentityOptions>>());

    private sealed class FixedAuthentication(AppUser? user) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(new ClaimsPrincipal(user is null ? new ClaimsIdentity() : new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, user.Id), new Claim("AspNet.Identity.SecurityStamp", user.SecurityStamp!)], "test"))));
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryToken();

    [GeneratedRegex("name=\"_handler\" value=\"([^\"]+)\"")]
    private static partial Regex Handler();
}
