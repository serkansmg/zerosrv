using System.Net;
using Microsoft.Extensions.DependencyInjection;
using ZeroSrv.Web.Data;
using ZeroSrv.Web.Security;

namespace ZeroSrv.Tests;

public sealed class SignInTests : IDisposable
{
    private readonly PanelFactory _panel = new();

    public void Dispose() => _panel.Dispose();

    [Fact]
    public async Task Setup_needs_the_code_and_closes_for_good()
    {
        var browser = _panel.Browser();
        Assert.Equal("/setup", (await browser.GetAsync("/")).Headers.Location?.OriginalString);

        var wrong = await PanelFactory.SetUpAsync(browser, code: "WRONG");
        Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        Assert.Contains("The setup code is wrong", await wrong.Content.ReadAsStringAsync());
        Assert.Contains("at least 12", await (await PanelFactory.SetUpAsync(browser, password: "short")).Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.Redirect, (await PanelFactory.SetUpAsync(browser)).StatusCode);
        Assert.Contains("serkan", await browser.GetStringAsync("/"));

        Assert.Equal("/login", (await _panel.Browser().GetAsync("/setup")).Headers.Location?.OriginalString);
        // Even a form that was open before setup finished cannot create a second administrator.
        Assert.Null(await _panel.Services.GetRequiredService<SetupService>()
            .CreateAdminAsync(PanelFactory.Code, "second", PanelFactory.Password));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/users")]
    [InlineData("/settings")]
    [InlineData("/networks/a1b2c3d4e50a1b2c")]
    [InlineData("/account/password")]
    public async Task Every_page_requires_sign_in(string path)
    {
        await PanelFactory.SetUpAsync(_panel.Browser());

        var response = await _panel.Browser().GetAsync(path);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/login", response.Headers.Location!.IsAbsoluteUri
            ? response.Headers.Location.PathAndQuery : response.Headers.Location.OriginalString);
    }

    [Fact]
    public async Task Pages_allow_no_foreign_content_and_no_framing()
    {
        await PanelFactory.SetUpAsync(_panel.Browser());

        var policies = (await _panel.Browser().GetAsync("/login")).Headers.GetValues("Content-Security-Policy").ToList();

        Assert.Contains(policies, p => p.Contains("default-src 'self'") && p.Contains("frame-ancestors 'none'") && !p.Contains("script-src"));
    }

    [Fact]
    public async Task Pages_load_the_script_that_places_open_lists()
    {
        await PanelFactory.SetUpAsync(_panel.Browser());

        var page = await _panel.Browser().GetStringAsync("/login");
        var script = System.Text.RegularExpressions.Regex.Match(page, "src=\"(_content/SMG\\.BlazorComponents/js/select[^\"]*)\"").Groups[1].Value;

        Assert.Contains("smg-select-panel", await _panel.Browser().GetStringAsync("/" + script));
    }

    [Fact]
    public async Task The_live_connection_requires_sign_in()
    {
        await PanelFactory.SetUpAsync(_panel.Browser());

        var response = await _panel.Browser().PostAsync("/_blazor/negotiate?negotiateVersion=1", null);

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Signs_in_and_out()
    {
        await PanelFactory.SetUpAsync(_panel.Browser());
        var browser = _panel.Browser();

        var response = await PanelFactory.SignInAsync(browser, "serkan", PanelFactory.Password);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("zerosrv="));
        Assert.Contains("httponly", cookie);
        Assert.Contains("samesite=lax", cookie);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/")).StatusCode);

        // Without the token from the page, another site cannot sign the user out.
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync("/logout", new FormUrlEncodedContent([]))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/")).StatusCode);

        var html = await browser.GetStringAsync("/");
        var token = System.Text.RegularExpressions.Regex.Match(html, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
        await browser.PostAsync("/logout", new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token }));
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync("/")).StatusCode);
    }

    [Theory]
    [InlineData("https://evil.example/")]
    [InlineData("//evil.example/")]
    [InlineData("/\\evil.example/")]
    public async Task Never_redirects_to_another_site(string target)
    {
        await PanelFactory.SetUpAsync(_panel.Browser());

        var response = await PanelFactory.SignInAsync(
            _panel.Browser(), "serkan", PanelFactory.Password, "/login?ReturnUrl=" + Uri.EscapeDataString(target));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.DoesNotContain("evil", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Locks_the_account_and_slows_down_guessing()
    {
        await PanelFactory.SetUpAsync(_panel.Browser());
        var browser = _panel.Browser();
        for (var i = 0; i < 10; i++) await PanelFactory.SignInAsync(browser, "serkan", "wrong");

        var locked = await PanelFactory.SignInAsync(browser, "serkan", PanelFactory.Password);
        Assert.Equal(HttpStatusCode.OK, locked.StatusCode);
        Assert.Contains("Wrong user name or password", await locked.Content.ReadAsStringAsync());

        // A made-up client address must not give a fresh allowance: no proxy is configured.
        HttpStatusCode last = default;
        browser.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.9");
        for (var i = 0; i < 5; i++) last = (await PanelFactory.SignInAsync(browser, "nobody", "wrong")).StatusCode;
        Assert.Equal(HttpStatusCode.TooManyRequests, last);
    }

    [Fact]
    public async Task Changing_the_password_cannot_be_used_to_guess_it()
    {
        var browser = _panel.Browser();
        await PanelFactory.SetUpAsync(browser);
        for (var i = 0; i < 10; i++)
        {
            await PanelFactory.SubmitAsync(browser, "/account/password", ("Input.Current", "wrong"),
                ("Input.Password", "another long password"), ("Input.Confirmation", "another long password"));
        }

        var response = await PanelFactory.SubmitAsync(browser, "/account/password", ("Input.Current", PanelFactory.Password),
            ("Input.Password", "another long password"), ("Input.Confirmation", "another long password"));

        Assert.Contains("The current password is wrong", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_temporary_password_only_opens_the_change_page()
    {
        await PanelFactory.SetUpAsync(_panel.Browser());
        var admin = await _panel.AddUserAsync("admin2", UserRole.Admin);
        var service = _panel.UsersAs(admin);
        var (_, password) = await service.CreateAsync("ayse", UserRole.Viewer);
        var browser = _panel.Browser();
        await PanelFactory.SignInAsync(browser, "ayse", password!);

        Assert.Equal("/account/password", (await browser.GetAsync("/")).Headers.Location?.OriginalString);
        var changed = await PanelFactory.SubmitAsync(browser, "/account/password",
            ("Input.Current", password!), ("Input.Password", PanelFactory.Password), ("Input.Confirmation", PanelFactory.Password));

        Assert.Equal(HttpStatusCode.Redirect, changed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/")).StatusCode);
    }

    [Fact]
    public async Task The_administrator_can_come_from_the_configuration_once()
    {
        _panel.Settings["Setup:AdminUser"] = "patron";
        _panel.Settings["Setup:AdminPassword"] = PanelFactory.Password;

        Assert.StartsWith("/login", (await _panel.Browser().GetAsync("/setup")).Headers.Location!.OriginalString);
        var browser = _panel.Browser();
        await PanelFactory.SignInAsync(browser, "patron", PanelFactory.Password);
        Assert.Contains("href=\"/users\"", await browser.GetStringAsync("/"));

        _panel.Settings["Setup:AdminUser"] = "another";
        await _panel.Services.GetRequiredService<SetupService>().InitializeAsync();
        Assert.Null(await _panel.FindByNameAsync("another"));
    }

    [Theory]
    [InlineData("patron", "short")]
    [InlineData("patron", "")]
    [InlineData("", PanelFactory.Password)]
    public async Task A_bad_configured_administrator_falls_back_to_the_setup_code(string name, string password)
    {
        _panel.Settings["Setup:AdminUser"] = name;
        _panel.Settings["Setup:AdminPassword"] = password;

        Assert.Equal(HttpStatusCode.Redirect, (await PanelFactory.SetUpAsync(_panel.Browser())).StatusCode);
        Assert.NotNull(await _panel.FindByNameAsync("serkan"));
    }

    [Fact]
    public async Task An_administrator_can_choose_the_password()
    {
        await PanelFactory.SetUpAsync(_panel.Browser());
        var users = _panel.UsersAs(await _panel.AddUserAsync("admin", UserRole.Admin));

        Assert.Equal(UserError.WeakPassword, (await users.CreateAsync("ayse", UserRole.Viewer, "short")).Error);
        Assert.Equal((UserError.None, null), await users.CreateAsync("ayse", UserRole.Viewer, "elle secilen sifre", mustChange: false));
        Assert.Equal("/", await SignInTargetAsync("elle secilen sifre"));

        var ayse = (await _panel.FindByNameAsync("ayse"))!;
        Assert.Equal(UserError.WeakPassword, (await users.ResetPasswordAsync(ayse.Id, "short")).Error);
        Assert.Equal((UserError.None, null), await users.ResetPasswordAsync(ayse.Id, "ikinci uzun sifre"));
        Assert.Null(await SignInTargetAsync("elle secilen sifre"));
        Assert.True((await _panel.FindByNameAsync("ayse"))!.MustChangePassword);

        async Task<string?> SignInTargetAsync(string password) =>
            PanelFactory.Target(await PanelFactory.SignInAsync(_panel.Browser(), "ayse", password));
    }

    [Fact]
    public async Task A_viewer_cannot_open_the_users_page()
    {
        await PanelFactory.SetUpAsync(_panel.Browser());
        await _panel.AddUserAsync("ayse", UserRole.Viewer);
        var browser = _panel.Browser();
        await PanelFactory.SignInAsync(browser, "ayse", PanelFactory.Password);

        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync("/users")).StatusCode);
        Assert.DoesNotContain("href=\"/users\"", await browser.GetStringAsync("/"));
    }
}
