using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroSrv.Web.Data;

namespace ZeroSrv.Web.Security;

public static class Policies
{
    public const string Admin = "admin";
    public const string CreateNetworks = "create-networks";
}

public static class SecurityExtensions
{
    public static void AddZeroSrvSecurity(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        var dataDirectory = Path.GetFullPath(builder.Configuration["DataDirectory"] ?? ".data", builder.Environment.ContentRootPath);
        WaitUntilWritable(dataDirectory);

        services.AddDbContextFactory<AppDbContext>(o => o.UseSqlite($"Data Source={Path.Combine(dataDirectory, "zerosrv.db")}"));
        // Kept with the database, so replacing the container does not sign everyone out.
        services.AddDataProtection().SetApplicationName("ZeroSrv")
            .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataDirectory, "keys")));

        services.AddIdentityCore<AppUser>(o =>
            {
                // Length beats composition rules (NIST SP 800-63B).
                o.Password.RequiredLength = 12;
                o.Password.RequireDigit = o.Password.RequireLowercase = o.Password.RequireUppercase = o.Password.RequireNonAlphanumeric = false;
                o.Lockout.MaxFailedAccessAttempts = 10;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
            })
            .AddEntityFrameworkStores<AppDbContext>().AddSignInManager()
            .AddTokenProvider<AuthenticatorTokenProvider<AppUser>>(TokenOptions.DefaultAuthenticatorProvider).AddClaimsPrincipalFactory<ClaimsFactory>();

        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddCookie(IdentityConstants.ApplicationScheme, o =>
        {
            o.Cookie.Name = "zerosrv";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Lax;
            o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            o.ExpireTimeSpan = TimeSpan.FromDays(7);
            o.SlidingExpiration = true;
            o.LoginPath = "/login";
            o.AccessDeniedPath = "/";
            o.Events = new CookieAuthenticationEvents { OnValidatePrincipal = SecurityStampValidator.ValidatePrincipalAsync };
        }).AddCookie(IdentityConstants.TwoFactorUserIdScheme, o =>
        {
            // Between the password and the code. Accepted only by the page that asks for the code.
            o.Cookie.Name = "zerosrv-code";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            o.ExpireTimeSpan = TimeSpan.FromMinutes(5);
            o.SlidingExpiration = false;
        });
        services.AddAntiforgery(o => o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest);
        services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(1));

        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(Policies.CreateNetworks, p => p.RequireAssertion(c =>
                c.User.IsInRole(nameof(UserRole.Admin)) || (c.User.IsInRole(nameof(UserRole.Operator)) && !c.User.HasClaim(LimitedClaim, ""))))
            .AddPolicy(Policies.Admin, p => p.RequireRole(nameof(UserRole.Admin)));
        services.AddCascadingAuthenticationState();
        services.AddScoped<AuthenticationStateProvider, RevalidatingAuthentication>();
        services.AddScoped<ICurrentUser, CurrentUser>();
        services.AddMemoryCache();
        services.AddScoped<TwoFactorService>();
        services.AddScoped<UserService>();
        services.AddSingleton<SetupService>();

        // Password and setup-code attempts, per address. Account lockout covers attempts spread over many addresses.
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                HttpMethods.IsPost(context.Request.Method)
                && (context.Request.Path.StartsWithSegments("/login") || context.Request.Path.StartsWithSegments("/setup")
                    || context.Request.Path.StartsWithSegments("/account"))
                    ? RateLimitPartition.GetFixedWindowLimiter(
                        context.Connection.RemoteIpAddress?.ToString() ?? "",
                        _ => new FixedWindowRateLimiterOptions { PermitLimit = 15, Window = TimeSpan.FromMinutes(1) })
                    : RateLimitPartition.GetNoLimiter("unlimited"));
        });

        services.Configure<ForwardedHeadersOptions>(o =>
        {
            // Only listed proxies may set the client address. With both lists empty the middleware would trust
            // everyone, so without a proxy the headers stay off.
            o.KnownProxies.Clear();
            o.KnownIPNetworks.Clear();
            foreach (var proxy in (builder.Configuration["TrustedProxies"] ?? builder.Configuration["TRUSTED_PROXIES"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(proxy));
            o.ForwardedHeaders = o.KnownIPNetworks.Count == 0
                ? ForwardedHeaders.None
                : ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        });
    }

    /// <summary>Docker creates a mounted folder for root; the controller container hands it over when it starts.</summary>
    private static void WaitUntilWritable(string directory)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Directory.CreateDirectory(directory);
                using var probe = new FileStream(Path.Combine(directory, $".probe-{Environment.ProcessId}"), FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
                return;
            }
            catch (UnauthorizedAccessException) when (attempt < 60) { Thread.Sleep(500); }
            catch (UnauthorizedAccessException ex)
            {
                throw new InvalidOperationException($"Cannot write to {directory}. Is the controller container running, with the same folder?", ex);
            }
        }
    }

    public const string MustChangePasswordClaim = "must_change_password";
    private const string LimitedClaim = "limited";

    private sealed class ClaimsFactory(UserManager<AppUser> users, IOptions<IdentityOptions> options)
        : UserClaimsPrincipalFactory<AppUser>(users, options)
    {
        protected override async Task<ClaimsIdentity> GenerateClaimsAsync(AppUser user)
        {
            var identity = await base.GenerateClaimsAsync(user);
            identity.AddClaim(new Claim(identity.RoleClaimType, user.Role.ToString()));
            if (user.MustChangePassword) identity.AddClaim(new Claim(MustChangePasswordClaim, ""));
            if (user.IsLimited) identity.AddClaim(new Claim(LimitedClaim, ""));
            return identity;
        }
    }
}
