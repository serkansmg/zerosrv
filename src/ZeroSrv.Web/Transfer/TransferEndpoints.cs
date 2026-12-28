using ZeroSrv.Controller;
using ZeroSrv.Web.Rules;
using ZeroSrv.Web.Security;

namespace ZeroSrv.Web.Transfer;

public static class TransferEndpoints
{
    /// <summary>Open to everyone who may see the network; the controller checks that.</summary>
    public static void MapNetworkExport(this WebApplication app) =>
        app.MapGet("/networks/{id}/export", async (string id, IZeroTierController controller, RuleService rules, CancellationToken ct) =>
        {
            var network = await controller.GetNetworkAsync(id, ct);
            var state = await rules.LoadAsync(network.Id);
            var file = NetworkFile.From(network, state.Origin == RuleOrigin.Unreadable ? null : state.Text);
            var name = string.Concat(network.Name.Split(Path.GetInvalidFileNameChars().Union("\\/:*?\"<>|").ToArray())).Trim();
            return Results.File(file.ToBytes(), "application/json", $"{name} {network.Id}.json".Trim());
        }).AddEndpointFilter(RequestUser.Filter);
}
