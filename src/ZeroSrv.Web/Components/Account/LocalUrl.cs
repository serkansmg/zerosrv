namespace ZeroSrv.Web.Components.Account;

public static class LocalUrl
{
    /// <summary>The address if it stays on this site, otherwise the home page.</summary>
    public static string OrHome(string? url) =>
        url is ['/', ..] && url is not ['/', '/' or '\\', ..] && !url.Any(char.IsControl) ? url : "/";
}
