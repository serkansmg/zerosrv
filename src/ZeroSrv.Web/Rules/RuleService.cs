using Microsoft.EntityFrameworkCore;
using ZeroSrv.Controller;
using ZeroSrv.Controller.Rules;
using ZeroSrv.Web.Data;

namespace ZeroSrv.Web.Rules;

public enum RuleOrigin { Panel, Outside, Unreadable }

/// <param name="Compiled">Null when the rules cannot be shown as text.</param>
public sealed record RuleState(string Text, RuleOrigin Origin, CompiledRules? Compiled);

/// <summary>
/// Rule text for the editor. What the controller applies always wins: the stored text, with its names and
/// comments, is used only while it still compiles to exactly that. Access is checked by the controller it calls.
/// </summary>
public sealed class RuleService(IZeroTierController controller, IDbContextFactory<AppDbContext> databases)
{
    public async Task<RuleState> LoadAsync(string networkId)
    {
        var applied = await controller.GetRulesAsync(networkId);
        var readable = RuleWriter.TryWrite(applied, out var current);

        await using var db = await databases.CreateDbContextAsync();
        var stored = (await db.RuleTexts.AsNoTracking().SingleOrDefaultAsync(r => r.NetworkId == networkId))?.Text;
        if (stored is not null && readable && TryCompile(stored) is { } compiled
            && RuleWriter.TryWrite(compiled.Network, out var expected) && expected == current)
        {
            return new RuleState(stored, RuleOrigin.Panel, compiled);
        }

        if (!readable || TryCompile(current) is not { } fromController) return new RuleState("", RuleOrigin.Unreadable, null);
        return new RuleState(current, stored is null ? RuleOrigin.Panel : RuleOrigin.Outside, fromController);
    }

    /// <exception cref="RuleException">The text is not valid; nothing was changed.</exception>
    public async Task SaveAsync(string networkId, string text)
    {
        var compiled = RuleCompiler.Compile(text);
        await controller.UpdateRulesAsync(networkId, compiled.Network);

        await using var db = await databases.CreateDbContextAsync();
        if (await db.RuleTexts.FindAsync(networkId) is { } existing) existing.Text = text;
        else db.RuleTexts.Add(new NetworkRuleText { NetworkId = networkId, Text = text });
        await db.SaveChangesAsync();
    }

    private static CompiledRules? TryCompile(string text)
    {
        try { return RuleCompiler.Compile(text); }
        catch (RuleException) { return null; }
    }
}
