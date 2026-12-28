using Microsoft.AspNetCore.Mvc;
using ZeroSrv.Web.Security;

namespace ZeroSrv.Web.Backup;

public static class BackupEndpoints
{
    // Form parameters make the antiforgery middleware check the token before these run.
    public static void MapBackup(this WebApplication app)
    {
        var group = app.MapGroup("/backup").RequireAuthorization(Policies.Admin).AddEndpointFilter(RequestUser.Filter)
            .AddEndpointFilter(async (context, next) =>
                context.HttpContext.RequestServices.GetRequiredService<BackupService>().IsAvailable ? await next(context) : Results.NotFound());

        group.MapPost("/", async ([FromForm] string password, BackupService backup, CancellationToken ct) =>
            password.Length < BackupFile.MinPasswordLength
                ? Results.LocalRedirect("/settings?backup=short")
                : Results.File(await backup.CreateAsync(password, ct), "application/octet-stream",
                    $"zerosrv-{DateTime.UtcNow:yyyyMMdd-HHmm}.zsb"));

        group.MapPost("/restore", async (IFormFile file, [FromForm] string password, BackupService backup, CancellationToken ct) =>
        {
            using var content = new MemoryStream();
            await file.CopyToAsync(content, ct);
            var result = await backup.RestoreAsync(content.ToArray(), password, ct);
            return Results.LocalRedirect($"/settings?restore={result}");
        });
    }
}
