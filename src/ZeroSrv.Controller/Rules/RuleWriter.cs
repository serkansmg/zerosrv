using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ZeroSrv.Controller.Rules;

/// <summary>
/// Turns the controller's JSON back into rule text, for networks whose rules were not written in this panel.
/// The same rules always give the same text, so it also tells whether two rule sets are equal.
/// </summary>
public static class RuleWriter
{
    /// <summary>False when the rules use something the language cannot express.</summary>
    public static bool TryWrite(NetworkRules network, out string text)
    {
        var output = new StringBuilder();
        try
        {
            foreach (var tag in network.Tags.OfType<JsonObject>().OrderBy(t => Number(t, "id")))
            {
                var value = tag["default"] is null ? "" : $" default {Number(tag, "default")}";
                output.Append($"tag tag{Number(tag, "id")} id {Number(tag, "id")}{value};\n");
            }
            foreach (var capability in network.Capabilities.OfType<JsonObject>().OrderBy(c => Number(c, "id")))
            {
                var isDefault = capability["default"]?.GetValue<bool>() == true ? " default" : "";
                output.Append($"\ncap cap{Number(capability, "id")} id {Number(capability, "id")}{isDefault}\n");
                Rules(output, capability["rules"] as JsonArray ?? [], "  ");
                output.Append(";\n");
            }
            if (output.Length > 0) output.Append('\n');
            Rules(output, network.Rules, "");
            text = output.ToString().TrimEnd() + "\n";
            return true;
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or FormatException or JsonException or OverflowException)
        {
            text = "";
            return false;
        }
    }

    private static void Rules(StringBuilder output, JsonArray rules, string indent)
    {
        List<string> matches = [];
        foreach (var rule in rules.OfType<JsonObject>())
        {
            var type = Text(rule, "type");
            var action = RuleLanguage.Actions.FirstOrDefault(a => a.Value == type).Key;
            if (action is null)
            {
                var or = rule["or"]?.GetValue<bool>() == true;
                // A leading "or" matches everything; writing it as "and" would change its meaning.
                if (or && matches.Count == 0) throw new NotSupportedException();
                var not = rule["not"]?.GetValue<bool>() == true ? "not " : "";
                matches.Add((matches.Count == 0 ? "" : or ? "or " : "and ") + not + Match(rule, type));
                continue;
            }

            output.Append(indent).Append(action);
            if (type is RuleLanguage.Tee or RuleLanguage.Watch)
                output.Append(' ').Append(Number(rule, "length") is 0xffff ? "-1" : Number(rule, "length").ToString(CultureInfo.InvariantCulture));
            if (type is RuleLanguage.Tee or RuleLanguage.Watch or RuleLanguage.Redirect)
                output.Append(' ').Append(Text(rule, "address"));
            foreach (var match in matches) output.Append('\n').Append(indent).Append("  ").Append(match);
            output.Append(matches.Count > 0 ? $"\n{indent};\n" : ";\n");
            matches.Clear();
        }
        // Matches without an action do nothing, and the language has no way to write them.
        if (matches.Count > 0) throw new NotSupportedException();
    }

    private static string Match(JsonObject rule, string type)
    {
        foreach (var (word, (matchType, field, names, _)) in RuleLanguage.NumberMatches)
        {
            if (matchType != type) continue;
            var value = Number(rule, field);
            return $"{word} {names.FirstOrDefault(n => n.Value == value).Key ?? value.ToString(CultureInfo.InvariantCulture)}";
        }
        foreach (var (word, matchType) in RuleLanguage.RangeMatches)
            if (matchType == type) return $"{word} {Range(rule)}";
        foreach (var (word, matchType) in RuleLanguage.TagMatches)
            if (matchType == type) return $"{word} tag{Number(rule, "id")} {Number(rule, "value")}";

        return type switch
        {
            "MATCH_SOURCE_ZEROTIER_ADDRESS" => $"ztsrc {Text(rule, "zt")}",
            "MATCH_DEST_ZEROTIER_ADDRESS" => $"ztdest {Text(rule, "zt")}",
            "MATCH_MAC_SOURCE" => $"macsrc {Text(rule, "mac")}",
            "MATCH_MAC_DEST" => $"macdest {Text(rule, "mac")}",
            "MATCH_IPV4_SOURCE" or "MATCH_IPV6_SOURCE" => $"ipsrc {Address(rule)}",
            "MATCH_IPV4_DEST" or "MATCH_IPV6_DEST" => $"ipdest {Address(rule)}",
            "MATCH_IP_TOS" => $"iptos {Number(rule, "mask")} {Range(rule)}",
            "MATCH_ICMP" => $"icmp {Number(rule, "icmpType")} {(rule["icmpCode"] is null ? "-1" : Number(rule, "icmpCode"))}",
            "MATCH_CHARACTERISTICS" => Characteristics(ulong.Parse(Text(rule, "mask"), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)),
            "MATCH_RANDOM" => $"random {(Number(rule, "probability") / (double)uint.MaxValue).ToString("0.############", CultureInfo.InvariantCulture)}",
            _ => throw new NotSupportedException(type)
        };
    }

    private static string Characteristics(ulong mask) =>
        $"chr {RuleLanguage.Characteristics.FirstOrDefault(c => c.Value == mask).Key ?? $"0x{mask:x}"}";

    private static string Range(JsonObject rule)
    {
        var (start, end) = (Number(rule, "start"), Number(rule, "end"));
        return start == end ? $"{start}" : $"{start}-{end}";
    }

    private static string Address(JsonObject rule)
    {
        var parts = Text(rule, "ip").Split('/');
        return $"{IPAddress.Parse(parts[0])}/{parts[1]}";
    }

    private static ulong Number(JsonObject o, string name) =>
        o[name] is JsonValue v ? ulong.Parse(v.ToJsonString(), CultureInfo.InvariantCulture) : throw new FormatException(name);

    private static string Text(JsonObject o, string name) => o[name]?.GetValue<string>() ?? throw new FormatException(name);
}
