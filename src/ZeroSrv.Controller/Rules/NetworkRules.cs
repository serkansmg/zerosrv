using System.Text.Json.Nodes;

namespace ZeroSrv.Controller.Rules;

/// <summary>A network's rules in the controller's own JSON format.</summary>
public sealed record NetworkRules(JsonArray Rules, JsonArray Capabilities, JsonArray Tags);

public sealed record RuleTag(string Name, uint Id, uint? Default, IReadOnlyList<KeyValuePair<string, uint>> Enums, IReadOnlyList<KeyValuePair<string, uint>> Flags)
{
    /// <summary>Reads a number, a name, or several flags separated by spaces or commas.</summary>
    public bool TryParseValue(string text, out uint value)
    {
        value = 0;
        var words = text.ToLowerInvariant().Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
        if (words is [var word])
        {
            foreach (var (name, number) in Enums.Concat(Flags))
            {
                if (name != word) continue;
                value = number;
                return true;
            }
            return uint.TryParse(word, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out value);
        }
        foreach (var flag in words)
        {
            var bit = Flags.FirstOrDefault(f => f.Key == flag).Value;
            if (bit == 0) return false;
            value |= bit;
        }
        return words.Length > 0;
    }
}

public sealed record RuleCapability(string Name, uint Id);

public sealed record CompiledRules(NetworkRules Network, IReadOnlyList<RuleTag> Tags, IReadOnlyList<RuleCapability> Capabilities);

public enum RuleErrorKind
{
    UnexpectedEnd, UnexpectedWord, UnknownName, BadValue, BadName, DuplicateName, DuplicateId, MissingId,
    LeadingOperator, MacroArguments, MacroTooDeep, TooManyRules, TooManyCapabilityRules, TooManyDefinitions
}

public sealed class RuleException(RuleErrorKind kind, int line, string word = "") : Exception($"Line {line}: {kind} {word}")
{
    public RuleErrorKind Kind { get; } = kind;
    public int Line { get; } = line;
    public string Word { get; } = word;
}
