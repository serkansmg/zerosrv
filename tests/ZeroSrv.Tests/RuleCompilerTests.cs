using System.Text.Json.Nodes;
using ZeroSrv.Controller.Rules;

namespace ZeroSrv.Tests;

public class RuleCompilerTests
{
    /// <summary>every-word.json was produced by ZeroTier's own compiler from the same text.</summary>
    [Fact]
    public void Gives_the_same_result_as_ZeroTiers_compiler()
    {
        var ours = RuleCompiler.Compile(File.ReadAllText("Rules/every-word.rules")).Network;
        var theirs = JsonNode.Parse(File.ReadAllText("Rules/every-word.json"))!["config"]!;

        Assert.Equal(Lines(theirs["rules"]!), Lines(ours.Rules));
        Assert.Equal(Lines(theirs["tags"]!).Order(), Lines(ours.Tags).Order());
        Assert.Equal(Lines(theirs["capabilities"]!).Order(), Lines(ours.Capabilities).Order());
    }

    [Fact]
    public void Text_and_json_convert_both_ways()
    {
        var network = RuleCompiler.Compile(File.ReadAllText("Rules/every-word.rules")).Network;

        Assert.True(RuleWriter.TryWrite(network, out var text));
        Assert.True(RuleWriter.TryWrite(RuleCompiler.Compile(text).Network, out var again));

        Assert.Equal(text, again);
        Assert.Equal(Lines(network.Rules), Lines(RuleCompiler.Compile(text).Network.Rules));
    }

    [Fact]
    public void Refuses_to_rewrite_what_it_cannot_express()
    {
        var unknown = new JsonArray(new JsonObject { ["type"] = "INTEGER_RANGE" }, new JsonObject { ["type"] = "ACTION_ACCEPT" });
        Assert.False(RuleWriter.TryWrite(new NetworkRules(unknown, [], []), out _));
    }

    [Theory]
    [InlineData("accept;\naccpt;", 2, RuleErrorKind.UnexpectedWord)]
    [InlineData("accept", 1, RuleErrorKind.UnexpectedEnd)]
    [InlineData("accept dport;", 1, RuleErrorKind.UnexpectedEnd)]
    [InlineData("accept dport 99999;", 1, RuleErrorKind.BadValue)]
    [InlineData("accept dport 90-80;", 1, RuleErrorKind.BadValue)]
    [InlineData("accept ipsrc 10.0.0.0/33;", 1, RuleErrorKind.BadValue)]
    [InlineData("accept ipsrc 10.1;", 1, RuleErrorKind.BadValue)]
    [InlineData("accept or dport 80;", 1, RuleErrorKind.LeadingOperator)]
    [InlineData("accept tdiff team 0;", 1, RuleErrorKind.UnknownName)]
    [InlineData("tag a;", 1, RuleErrorKind.MissingId)]
    [InlineData("tag a id 1;\ntag b id 1;", 2, RuleErrorKind.DuplicateId)]
    [InlineData("tag a id 1;\ntag a id 2;", 2, RuleErrorKind.DuplicateName)]
    [InlineData("tag drop id 1;", 1, RuleErrorKind.BadName)]
    [InlineData("tag a id 1 default nope;", 1, RuleErrorKind.BadValue)]
    [InlineData("macro m($p)\naccept dport $p; ;\n\ninclude m(x)", 4, RuleErrorKind.BadValue)]
    [InlineData("macro m($p) accept dport $p; ;\ninclude m()", 2, RuleErrorKind.MacroArguments)]
    [InlineData("macro m include m() ;\ninclude m", 2, RuleErrorKind.MacroTooDeep)]
    // The semicolon after the include closes the capability, so "accept" would land in the base rules.
    [InlineData("macro m accept dport 80; ;\ncap a id 1 include m; accept;\n;", 3, RuleErrorKind.UnexpectedWord)]
    [InlineData("tee 128 nothex;", 1, RuleErrorKind.BadValue)]
    public void Points_to_the_line_of_a_mistake(string source, int line, RuleErrorKind kind)
    {
        var error = Assert.Throws<RuleException>(() => RuleCompiler.Compile(source));
        Assert.Equal((line, kind), (error.Line, error.Kind));
    }

    [Fact]
    public void Enforces_the_limits_members_can_handle()
    {
        Assert.Equal(1024, RuleCompiler.Compile(string.Concat(Enumerable.Repeat("accept;\n", 1024))).Network.Rules.Count);
        Assert.Equal(RuleErrorKind.TooManyRules,
            Assert.Throws<RuleException>(() => RuleCompiler.Compile(string.Concat(Enumerable.Repeat("accept;\n", 1025)))).Kind);
        Assert.Equal(RuleErrorKind.TooManyCapabilityRules,
            Assert.Throws<RuleException>(() => RuleCompiler.Compile($"cap a id 1 {string.Concat(Enumerable.Repeat("accept;", 65))} ;")).Kind);
    }

    // Key order and "not"/"or" on actions carry no meaning.
    private static List<string> Lines(JsonNode array) =>
        [.. array.AsArray().Select(o => string.Join(", ", Flatten(o!.AsObject())))];

    private static IEnumerable<string> Flatten(JsonObject o) => o.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p =>
        p.Key + "=" + (p.Value is JsonArray a ? string.Join(" | ", Lines(a)) : p is { Key: "length", Value: { } n } && n.ToJsonString() == "-1" ? "65535" : p.Value?.ToJsonString() ?? "null"));
}
