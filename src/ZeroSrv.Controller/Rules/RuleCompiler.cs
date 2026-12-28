using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ZeroSrv.Controller.Rules;

/// <summary>
/// Compiles ZeroTier's rule definition language (docs.zerotier.com/rules) to the JSON the controller applies.
/// Written from the language's documentation. Stricter than the controller, which skips what it does not understand:
/// a rule that silently disappears can open a network.
/// </summary>
public sealed partial class RuleCompiler
{
    public const int MaxRules = 1024, MaxCapabilityRules = 64, MaxDefinitions = 128;
    private const int MaxMacroDepth = 16;

    public const string Default = """
        # Only IPv4, ARP and IPv6
        drop
          not ethertype ipv4
          and not ethertype arp
          and not ethertype ipv6
        ;

        accept;
        """;

    private readonly record struct Token(string Text, int Line);

    private sealed record Macro(string[] Parameters, Token[] Body);

    private readonly Dictionary<string, RuleTag> _tags = [];
    private readonly Dictionary<string, RuleCapability> _capabilities = [];
    private readonly Dictionary<string, Macro> _macros = [];
    private readonly JsonArray _rules = [], _capabilityRules = [];
    private int _includes;

    private RuleCompiler() { }

    /// <exception cref="RuleException">The text is not valid; carries the line.</exception>
    public static CompiledRules Compile(string source)
    {
        var compiler = new RuleCompiler();
        compiler.Statements(new Reader(Tokenize(source)), compiler._rules, topLevel: true, depth: 0);
        var tags = new JsonArray([.. compiler._tags.Values.Select(t => new JsonObject { ["id"] = t.Id, ["default"] = t.Default })]);
        return new CompiledRules(
            new NetworkRules(compiler._rules, compiler._capabilityRules, tags),
            [.. compiler._tags.Values], [.. compiler._capabilities.Values]);
    }

    private static List<Token> Tokenize(string source)
    {
        var tokens = new List<Token>();
        var lines = source.ReplaceLineEndings("\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            foreach (Match word in Words().Matches(lines[i].Split('#')[0]))
                tokens.Add(new Token(word.Value.ToLowerInvariant(), i + 1));
        }
        return tokens;
    }

    [GeneratedRegex(@"[;(),]|[^\s;(),]+")]
    private static partial Regex Words();

    [GeneratedRegex(@"^[a-z_][a-z0-9_.-]*$")]
    private static partial Regex Name();

    private void Statements(Reader reader, JsonArray rules, bool topLevel, int depth)
    {
        while (reader.TryNext(out var word))
        {
            if (RuleLanguage.Actions.TryGetValue(word.Text, out var action)) Action(reader, action, rules);
            else if (word.Text == "include")
            {
                Include(reader, word, rules, depth);
                // An include has no semicolon of its own: inside a block the next one closes the block.
                if (topLevel) reader.Skip(";");
            }
            else if (topLevel && word.Text == "tag") Tag(reader, word);
            else if (topLevel && word.Text == "cap") Capability(reader, word, depth);
            else if (topLevel && word.Text == "macro") DefineMacro(reader);
            else throw new RuleException(RuleErrorKind.UnexpectedWord, word.Line, word.Text);
        }
    }

    private void Action(Reader reader, string type, JsonArray rules)
    {
        var action = new JsonObject { ["type"] = type };
        if (type is RuleLanguage.Tee or RuleLanguage.Watch)
        {
            var length = reader.Next();
            action["length"] = length.Text == "-1" ? 0xffff : Number(length, 0xffff);
        }
        if (type is RuleLanguage.Tee or RuleLanguage.Watch or RuleLanguage.Redirect) action["address"] = ZeroTierAddress(reader.Next());

        var first = true;
        while (true)
        {
            var word = reader.Next();
            if (word.Text == ";") break;

            var or = word.Text == "or";
            if (word.Text is "and" or "or")
            {
                // The state before the first match is "true", so a leading "or" would match everything.
                if (first) throw new RuleException(RuleErrorKind.LeadingOperator, word.Line, word.Text);
                word = reader.Next();
            }
            var not = word.Text == "not";
            if (not) word = reader.Next();

            var match = ReadMatch(reader, word);
            match["not"] = not;
            match["or"] = or;
            Add(rules, match, word.Line);
            first = false;
        }
        Add(rules, action, reader.Line);
    }

    private void Add(JsonArray rules, JsonObject rule, int line)
    {
        var isBase = ReferenceEquals(rules, _rules);
        if (rules.Count >= (isBase ? MaxRules : MaxCapabilityRules))
            throw new RuleException(isBase ? RuleErrorKind.TooManyRules : RuleErrorKind.TooManyCapabilityRules, line);
        rules.Add(rule);
    }

    private JsonObject ReadMatch(Reader reader, Token word)
    {
        if (RuleLanguage.NumberMatches.TryGetValue(word.Text, out var number))
        {
            var value = reader.Next();
            return new JsonObject
            {
                ["type"] = number.Type,
                [number.Field] = number.Names.TryGetValue(value.Text, out var named) ? named : Number(value, number.Max)
            };
        }
        if (RuleLanguage.RangeMatches.TryGetValue(word.Text, out var range)) return Range(range, reader.Next(), 0xffff);
        if (RuleLanguage.TagMatches.TryGetValue(word.Text, out var tagMatch))
        {
            var name = reader.Next();
            if (!_tags.TryGetValue(name.Text, out var tag)) throw new RuleException(RuleErrorKind.UnknownName, name.Line, name.Text);
            return new JsonObject { ["type"] = tagMatch, ["id"] = tag.Id, ["value"] = TagValue(reader.Next(), tag.Enums, tag.Flags) };
        }

        switch (word.Text)
        {
            case "ztsrc" or "ztdest":
                return new JsonObject
                {
                    ["type"] = word.Text == "ztsrc" ? "MATCH_SOURCE_ZEROTIER_ADDRESS" : "MATCH_DEST_ZEROTIER_ADDRESS",
                    ["zt"] = ZeroTierAddress(reader.Next())
                };
            case "macsrc" or "macdest":
                var mac = reader.Next();
                var digits = mac.Text.Replace(":", "").Replace("-", "");
                if (digits.Length != 12 || !digits.All(char.IsAsciiHexDigit)) throw Bad(mac);
                return new JsonObject
                {
                    ["type"] = word.Text == "macsrc" ? "MATCH_MAC_SOURCE" : "MATCH_MAC_DEST",
                    ["mac"] = string.Join(':', digits.Chunk(2).Select(c => new string(c)))
                };
            case "ipsrc" or "ipdest":
                return IpMatch(word.Text == "ipsrc" ? "SOURCE" : "DEST", reader.Next());
            case "iptos":
                var mask = Number(reader.Next(), 0xff);
                var tos = Range("MATCH_IP_TOS", reader.Next(), 0xff);
                tos["mask"] = mask;
                return tos;
            case "icmp":
                var type = Number(reader.Next(), 0xff);
                var code = reader.Next();
                return new JsonObject
                {
                    ["type"] = "MATCH_ICMP",
                    ["icmpType"] = type,
                    ["icmpCode"] = code.Text == "-1" ? null : Number(code, 0xff)
                };
            case "chr":
                var bits = reader.Next();
                if (!RuleLanguage.Characteristics.TryGetValue(bits.Text, out var value) && !TryHex(bits.Text, out value)) throw Bad(bits);
                return new JsonObject { ["type"] = "MATCH_CHARACTERISTICS", ["mask"] = value.ToString("x16") };
            case "random":
                var chance = reader.Next();
                if (!double.TryParse(chance.Text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var p) || p > 1) throw Bad(chance);
                return new JsonObject { ["type"] = "MATCH_RANDOM", ["probability"] = (uint)(p * uint.MaxValue) };
            case ";":
                throw new RuleException(RuleErrorKind.UnexpectedEnd, word.Line);
            default:
                throw new RuleException(RuleErrorKind.UnexpectedWord, word.Line, word.Text);
        }
    }

    private static JsonObject IpMatch(string side, Token token)
    {
        var parts = token.Text.Split('/');
        if (parts.Length > 2 || !IpRange.TryParseAddress(parts[0], out var address)) throw Bad(token);
        var isIpv4 = address.AddressFamily == AddressFamily.InterNetwork;
        var bits = isIpv4 ? 32u : 128u;
        var prefix = parts.Length == 2 ? Number(token with { Text = parts[1] }, bits) : bits;
        return new JsonObject { ["type"] = $"MATCH_IPV{(isIpv4 ? 4 : 6)}_{side}", ["ip"] = $"{address}/{prefix}" };
    }

    private static JsonObject Range(string type, Token token, uint max)
    {
        var parts = token.Text.Split('-');
        if (parts.Length > 2) throw Bad(token);
        var start = Number(token with { Text = parts[0] }, max);
        var end = parts.Length == 2 ? Number(token with { Text = parts[1] }, max) : start;
        return start <= end ? new JsonObject { ["type"] = type, ["start"] = start, ["end"] = end } : throw Bad(token);
    }

    private void Tag(Reader reader, Token at)
    {
        var name = NewName(reader.Next(), _tags.ContainsKey);
        uint? id = null;
        Token? defaultValue = null;
        List<KeyValuePair<string, uint>> enums = [], flags = [];
        while (reader.Next() is { Text: not ";" } word)
        {
            switch (word.Text)
            {
                case "id":
                    id = Number(reader.Next(), uint.MaxValue);
                    if (_tags.Values.Any(t => t.Id == id)) throw new RuleException(RuleErrorKind.DuplicateId, word.Line, id.ToString()!);
                    break;
                case "default":
                    defaultValue = reader.Next();
                    break;
                case "enum" or "flag":
                    var isFlag = word.Text == "flag";
                    var value = Number(reader.Next(), isFlag ? 31 : uint.MaxValue);
                    var label = NewName(reader.Next(), n => enums.Concat(flags).Any(e => e.Key == n));
                    (isFlag ? flags : enums).Add(new(label, isFlag ? 1u << (int)value : value));
                    break;
                default:
                    throw new RuleException(RuleErrorKind.UnexpectedWord, word.Line, word.Text);
            }
        }
        if (_tags.Count >= MaxDefinitions) throw new RuleException(RuleErrorKind.TooManyDefinitions, at.Line);
        _tags[name] = new RuleTag(name, id ?? throw new RuleException(RuleErrorKind.MissingId, at.Line, name),
            defaultValue is { } d ? TagValue(d, enums, flags) : null, enums, flags);
    }

    private void Capability(Reader reader, Token at, int depth)
    {
        var name = NewName(reader.Next(), _capabilities.ContainsKey);
        uint? id = null;
        var isDefault = false;
        var rules = new JsonArray();
        while (reader.Next() is { Text: not ";" } word)
        {
            if (word.Text == "id")
            {
                id = Number(reader.Next(), uint.MaxValue);
                if (_capabilities.Values.Any(c => c.Id == id)) throw new RuleException(RuleErrorKind.DuplicateId, word.Line, id.ToString()!);
            }
            else if (word.Text == "default") isDefault = true;
            else if (word.Text == "include") Include(reader, word, rules, depth);
            else if (RuleLanguage.Actions.TryGetValue(word.Text, out var action)) Action(reader, action, rules);
            else throw new RuleException(RuleErrorKind.UnexpectedWord, word.Line, word.Text);
        }
        if (_capabilities.Count >= MaxDefinitions) throw new RuleException(RuleErrorKind.TooManyDefinitions, at.Line);
        _capabilities[name] = new RuleCapability(name, id ?? throw new RuleException(RuleErrorKind.MissingId, at.Line, name));
        _capabilityRules.Add(new JsonObject { ["id"] = id, ["default"] = isDefault, ["rules"] = rules });
    }

    private void DefineMacro(Reader reader)
    {
        var name = NewName(reader.Next(), _macros.ContainsKey);
        var parameters = Arguments(reader);
        if (parameters.FirstOrDefault(p => p.Text.Length < 2 || p.Text[0] != '$') is { Text: not null } bad)
            throw new RuleException(RuleErrorKind.BadName, bad.Line, bad.Text);

        // The body is a list of actions and includes, each closed by ";", then one more ";".
        var body = new List<Token>();
        while (reader.Next() is { Text: not ";" } word)
        {
            body.Add(word);
            var isInclude = word.Text == "include";
            if (!isInclude && !RuleLanguage.Actions.ContainsKey(word.Text))
                throw new RuleException(RuleErrorKind.UnexpectedWord, word.Line, word.Text);
            if (isInclude)
            {
                body.Add(reader.Next());
                if (reader.Skip("("))
                {
                    body.Add(new Token("(", word.Line));
                    do body.Add(reader.Next()); while (body[^1].Text != ")");
                }
            }
            else
            {
                do body.Add(reader.Next()); while (body[^1].Text != ";");
            }
        }
        _macros[name] = new Macro([.. parameters.Select(p => p.Text)], [.. body]);
    }

    private void Include(Reader reader, Token at, JsonArray rules, int depth)
    {
        var name = reader.Next();
        if (!_macros.TryGetValue(name.Text, out var macro)) throw new RuleException(RuleErrorKind.UnknownName, name.Line, name.Text);
        var arguments = Arguments(reader);
        if (arguments.Count != macro.Parameters.Length) throw new RuleException(RuleErrorKind.MacroArguments, at.Line, name.Text);
        if (depth >= MaxMacroDepth || ++_includes > MaxRules) throw new RuleException(RuleErrorKind.MacroTooDeep, at.Line, name.Text);

        // Errors inside the macro point to the include, where the argument is.
        var body = macro.Body.Select(t =>
        {
            var i = Array.IndexOf(macro.Parameters, t.Text);
            return i >= 0 ? new Token(arguments[i].Text, at.Line) : t with { Line = at.Line };
        });
        Statements(new Reader([.. body]), rules, topLevel: false, depth + 1);
    }

    private static List<Token> Arguments(Reader reader)
    {
        List<Token> arguments = [];
        if (!reader.Skip("(")) return arguments;
        if (reader.Skip(")")) return arguments;
        while (true)
        {
            var argument = reader.Next();
            if (argument.Text is ";" or "(" or ")" or ",") throw new RuleException(RuleErrorKind.UnexpectedWord, argument.Line, argument.Text);
            arguments.Add(argument);
            var next = reader.Next();
            if (next.Text == ")") return arguments;
            if (next.Text != ",") throw new RuleException(RuleErrorKind.UnexpectedWord, next.Line, next.Text);
        }
    }

    private static string NewName(Token token, Func<string, bool> exists)
    {
        if (!Name().IsMatch(token.Text) || RuleLanguage.Reserved.Contains(token.Text)) throw new RuleException(RuleErrorKind.BadName, token.Line, token.Text);
        return exists(token.Text) ? throw new RuleException(RuleErrorKind.DuplicateName, token.Line, token.Text) : token.Text;
    }

    private static uint TagValue(Token token, IEnumerable<KeyValuePair<string, uint>> enums, IEnumerable<KeyValuePair<string, uint>> flags)
    {
        foreach (var (name, value) in enums.Concat(flags))
            if (name == token.Text) return value;
        return Number(token, uint.MaxValue);
    }

    private static string ZeroTierAddress(Token token) =>
        token.Text.Length == 10 && token.Text.All(char.IsAsciiHexDigit) ? token.Text : throw Bad(token);

    private static uint Number(Token token, uint max)
    {
        var ok = TryHex(token.Text, out var value)
            || ulong.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        return ok && value <= max ? (uint)value : throw Bad(token);
    }

    private static bool TryHex(string text, out ulong value)
    {
        value = 0;
        return text.StartsWith("0x", StringComparison.Ordinal)
            && ulong.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
    }

    private static RuleException Bad(Token token) =>
        token.Text == ";" ? new(RuleErrorKind.UnexpectedEnd, token.Line) : new(RuleErrorKind.BadValue, token.Line, token.Text);

    private sealed class Reader(List<Token> tokens)
    {
        private int _next;

        public int Line => tokens.Count == 0 ? 1 : tokens[Math.Clamp(_next - 1, 0, tokens.Count - 1)].Line;

        public bool TryNext(out Token token)
        {
            token = _next < tokens.Count ? tokens[_next] : default;
            return _next++ < tokens.Count;
        }

        public Token Next() => TryNext(out var token) ? token : throw new RuleException(RuleErrorKind.UnexpectedEnd, Line);

        public bool Skip(string text)
        {
            if (_next >= tokens.Count || tokens[_next].Text != text) return false;
            _next++;
            return true;
        }
    }
}
