using System.Buffers.Binary;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using ZeroSrv.Web.Data;
using ZeroSrv.Web.Security;

namespace ZeroSrv.Tests;

public sealed partial class TwoFactorTests : IDisposable
{
    private readonly PanelFactory _panel = new();

    public void Dispose() => _panel.Dispose();

    [Fact]
    public async Task Asks_for_the_code_after_the_password()
    {
        var (key, _) = await EnableAsync("serkan");
        var browser = _panel.Browser();

        var first = await PanelFactory.SignInAsync(browser, "serkan", PanelFactory.Password, "/login?ReturnUrl=%2Fsettings");
        Assert.StartsWith("/login/code", PanelFactory.Target(first));
        // The password alone opens nothing.
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync("/")).StatusCode);

        Assert.Contains("The code is wrong", await (await CodeAsync(browser, "000000")).Content.ReadAsStringAsync());
        var code = Totp(key, 1);
        var second = await CodeAsync(browser, code, "/login/code?ReturnUrl=%2Fsettings");
        Assert.Equal("/settings", PanelFactory.Target(second));
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/")).StatusCode);

        // Someone who saw the password and the code cannot use the code again.
        var other = _panel.Browser();
        await PanelFactory.SignInAsync(other, "serkan", PanelFactory.Password);
        Assert.Contains("already used", await (await CodeAsync(other, code)).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_recovery_code_works_once()
    {
        var (_, recovery) = await EnableAsync("serkan");
        Assert.Equal(10, recovery.Count);

        foreach (var expected in new[] { HttpStatusCode.Redirect, HttpStatusCode.OK })
        {
            var browser = _panel.Browser();
            await PanelFactory.SignInAsync(browser, "serkan", PanelFactory.Password);
            Assert.Equal(expected, (await CodeAsync(browser, recovery[0].ToLowerInvariant())).StatusCode);
        }
    }

    [Fact]
    public async Task Guessing_codes_locks_the_account_even_when_the_password_is_known()
    {
        var (_, recovery) = await EnableAsync("serkan");
        var user = (await _panel.FindByNameAsync("serkan"))!;
        for (var i = 0; i < 10; i++)
        {
            // The right password in between must not reset the count.
            await using var scope = _panel.Services.CreateAsyncScope();
            var signIn = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.SignInManager<AppUser>>();
            var tracked = (await signIn.UserManager.FindByIdAsync(user.Id))!;
            Assert.True((await signIn.CheckPasswordSignInAsync(tracked, PanelFactory.Password, true)).Succeeded);
            Assert.False(await scope.ServiceProvider.GetRequiredService<TwoFactorService>().VerifyAsync(tracked, "000000"));
        }

        await using var last = _panel.Services.CreateAsyncScope();
        var service = last.ServiceProvider.GetRequiredService<TwoFactorService>();
        Assert.False(await service.VerifyAsync((await last.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<AppUser>>().FindByIdAsync(user.Id))!, recovery[0]));
    }

    [Fact]
    public async Task Codes_tried_at_the_same_moment_are_all_counted()
    {
        var (_, recovery) = await EnableAsync("serkan");
        var id = (await _panel.FindByNameAsync("serkan"))!.Id;
        var ready = new Barrier(10);

        await Task.WhenAll(Enumerable.Range(0, 10).Select(i => Task.Run(() => TryAsync("00000" + i, ready))));

        Assert.True((await _panel.FindByNameAsync("serkan"))!.LockoutEnd > DateTimeOffset.UtcNow);
        Assert.False(await TryAsync(recovery[0], null));

        async Task<bool> TryAsync(string code, Barrier? start)
        {
            await using var scope = _panel.Services.CreateAsyncScope();
            var user = await scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<AppUser>>().FindByIdAsync(id);
            // Everyone has read the account before anyone tries a code.
            start?.SignalAndWait(TimeSpan.FromSeconds(10));
            return await scope.ServiceProvider.GetRequiredService<TwoFactorService>().VerifyAsync(user!, code);
        }
    }

    [Fact]
    public async Task A_password_reset_ends_a_sign_in_that_waits_for_the_code()
    {
        var (_, recovery) = await EnableAsync("serkan");
        var admin = await _panel.AddUserAsync("admin2", UserRole.Admin);
        await using var scope = _panel.Services.CreateAsyncScope();
        // Read before the reset, as a request that is already on its way.
        var user = (await scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<AppUser>>().FindByNameAsync("serkan"))!;

        await _panel.UsersAs(admin).ResetPasswordAsync(user.Id);

        Assert.False(await scope.ServiceProvider.GetRequiredService<TwoFactorService>().VerifyAsync(user, recovery[0]));
    }

    [Fact]
    public async Task Turning_it_on_needs_the_password_and_a_right_code()
    {
        var browser = _panel.Browser();
        await PanelFactory.SetUpAsync(browser);
        var page = await browser.GetStringAsync("/account/two-factor");
        var (key, field) = (Key(page), Sealed().Match(page).Groups[1].Value);

        await SubmitAsync(browser, field, Totp(key), "wrong password");
        await SubmitAsync(browser, field, "000000", PanelFactory.Password);
        await SubmitAsync(browser, "made-up", Totp(key), PanelFactory.Password);

        Assert.False((await _panel.FindByNameAsync("serkan"))!.TwoFactorEnabled);
    }

    [Fact]
    public async Task Turning_it_off_needs_the_password_and_a_code()
    {
        var browser = _panel.Browser();
        var (_, recovery) = await EnableAsync("serkan", browser);

        Assert.Equal(HttpStatusCode.OK, (await DisableAsync("wrong password", recovery[0])).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await DisableAsync(PanelFactory.Password, "000000")).StatusCode);
        Assert.True((await _panel.FindByNameAsync("serkan"))!.TwoFactorEnabled);

        Assert.Equal(HttpStatusCode.Redirect, (await DisableAsync(PanelFactory.Password, recovery[0])).StatusCode);
        Assert.False((await _panel.FindByNameAsync("serkan"))!.TwoFactorEnabled);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/")).StatusCode);

        Task<HttpResponseMessage> DisableAsync(string password, string code) => PanelFactory.SubmitAsync(
            browser, "/account/two-factor", ("Input.Password", password), ("Input.Code", code));
    }

    [Fact]
    public async Task An_administrator_can_turn_it_off_for_someone_else()
    {
        await EnableAsync("serkan");
        var admin = await _panel.AddUserAsync("admin2", UserRole.Admin);
        var op = await _panel.AddUserAsync("op", UserRole.Operator);
        var id = (await _panel.FindByNameAsync("serkan"))!.Id;

        await Assert.ThrowsAsync<ZeroSrv.Controller.ControllerException>(() => _panel.UsersAs(op).DisableTwoFactorAsync(id));
        Assert.Equal(UserError.None, await _panel.UsersAs(admin).DisableTwoFactorAsync(id));

        Assert.Equal("/", PanelFactory.Target(await PanelFactory.SignInAsync(_panel.Browser(), "serkan", PanelFactory.Password)));
    }

    [Fact]
    public async Task The_container_commands_let_a_locked_out_administrator_back_in()
    {
        var open = _panel.Browser();
        await EnableAsync("serkan", open);

        Assert.Equal((0, "Two-step sign-in is off for serkan."), await RunAsync("reset-2fa", "SERKAN"));
        Assert.False((await _panel.FindByNameAsync("serkan"))!.TwoFactorEnabled);

        var (exit, output) = await RunAsync("reset-password", "serkan");
        Assert.Equal(0, exit);
        var password = Regex.Match(output, "serkan: (\\S+)").Groups[1].Value;
        var browser = _panel.Browser();
        await PanelFactory.SignInAsync(browser, "serkan", password);
        Assert.Equal("/account/password", (await browser.GetAsync("/")).Headers.Location?.OriginalString);

        Assert.Equal(1, (await RunAsync("reset-2fa", "nobody")).Exit);
        Assert.Equal(2, (await RunAsync("reset-2fa")).Exit);

        async Task<(int Exit, string Output)> RunAsync(params string[] args)
        {
            Assert.True(RecoveryCommands.Matches(args));
            var writer = new StringWriter();
            return (await RecoveryCommands.RunAsync(_panel.Services, args, writer), writer.ToString().Trim());
        }
    }

    private async Task<(string Key, List<string> Recovery)> EnableAsync(string name, HttpClient? browser = null)
    {
        browser ??= _panel.Browser();
        await PanelFactory.SetUpAsync(browser);
        var page = await browser.GetStringAsync("/account/two-factor");
        Assert.Contains("<svg", page);
        var key = Key(page);
        var response = await SubmitAsync(browser, Sealed().Match(page).Groups[1].Value, Totp(key), PanelFactory.Password);
        var recovery = Recovery().Matches(await response.Content.ReadAsStringAsync()).Select(m => m.Value).ToList();
        Assert.True((await _panel.FindByNameAsync(name))!.TwoFactorEnabled);
        // This session goes on.
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/")).StatusCode);
        return (key, recovery);
    }

    private static Task<HttpResponseMessage> SubmitAsync(HttpClient browser, string key, string code, string password) =>
        PanelFactory.SubmitAsync(browser, "/account/two-factor", ("Input.Key", key), ("Input.Code", code), ("Input.Password", password));

    private static Task<HttpResponseMessage> CodeAsync(HttpClient browser, string code, string path = "/login/code") =>
        PanelFactory.SubmitAsync(browser, path, ("Input.Code", code));

    private static string Key(string page) => KeyText().Match(page).Groups[1].Value.Replace(" ", "");

    /// <summary>RFC 6238, written independently of the panel, as an authenticator app would do it.</summary>
    private static string Totp(string base32, int stepOffset = 0)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bits = string.Concat(base32.Select(c => Convert.ToString(alphabet.IndexOf(c), 2).PadLeft(5, '0')));
        var key = Enumerable.Range(0, bits.Length / 8).Select(i => Convert.ToByte(bits.Substring(i * 8, 8), 2)).ToArray();
        var counter = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30 + stepOffset);
#pragma warning disable CA5350 // Authenticator apps use SHA-1.
        var hash = HMACSHA1.HashData(key, counter);
#pragma warning restore CA5350
        var number = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(hash[^1] & 15)) & 0x7fffffff;
        return (number % 1_000_000).ToString("D6");
    }

    [GeneratedRegex("name=\"Input.Key\" value=\"([^\"]+)\"")]
    private static partial Regex Sealed();

    [GeneratedRegex("class=\"zs-key\">([^<]+)<")]
    private static partial Regex KeyText();

    [GeneratedRegex("[2-9BCDFGHJKMNPQRTVWXY]{5}-[2-9BCDFGHJKMNPQRTVWXY]{5}")]
    private static partial Regex Recovery();
}
