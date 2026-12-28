namespace ZeroSrv.Controller.Rules;

/// <summary>Names of the rule definition language and their values in the controller's JSON format.</summary>
internal static class RuleLanguage
{
    public const string Drop = "ACTION_DROP", Accept = "ACTION_ACCEPT", Break = "ACTION_BREAK",
        Tee = "ACTION_TEE", Watch = "ACTION_WATCH", Redirect = "ACTION_REDIRECT";

    public static readonly Dictionary<string, string> Actions = new()
    {
        ["drop"] = Drop,
        ["accept"] = Accept,
        ["break"] = Break,
        ["tee"] = Tee,
        ["watch"] = Watch,
        ["redirect"] = Redirect
    };

    public static readonly Dictionary<string, string> TagMatches = new()
    {
        ["tdiff"] = "MATCH_TAGS_DIFFERENCE",
        ["tand"] = "MATCH_TAGS_BITWISE_AND",
        ["tor"] = "MATCH_TAGS_BITWISE_OR",
        ["txor"] = "MATCH_TAGS_BITWISE_XOR",
        ["teq"] = "MATCH_TAGS_EQUAL",
        ["tseq"] = "MATCH_TAG_SENDER",
        ["treq"] = "MATCH_TAG_RECEIVER"
    };

    public static readonly Dictionary<string, string> RangeMatches = new()
    {
        ["sport"] = "MATCH_IP_SOURCE_PORT_RANGE",
        ["dport"] = "MATCH_IP_DEST_PORT_RANGE",
        ["framesize"] = "MATCH_FRAME_SIZE_RANGE"
    };

    /// <summary>Matches with one number, which may also be given by name.</summary>
    public static readonly Dictionary<string, (string Type, string Field, Dictionary<string, uint> Names, uint Max)> NumberMatches = new()
    {
        ["ethertype"] = ("MATCH_ETHERTYPE", "etherType", new()
        {
            ["ipv4"] = 0x0800,
            ["arp"] = 0x0806,
            ["wol"] = 0x0842,
            ["rarp"] = 0x8035,
            ["atalk"] = 0x809b,
            ["aarp"] = 0x80f3,
            ["ipx_a"] = 0x8137,
            ["ipx_b"] = 0x8138,
            ["ipv6"] = 0x86dd
        }, 0xffff),
        ["ipprotocol"] = ("MATCH_IP_PROTOCOL", "ipProtocol", new()
        {
            ["icmp"] = 1,
            ["igmp"] = 2,
            ["ipip"] = 4,
            ["tcp"] = 6,
            ["egp"] = 8,
            ["igp"] = 9,
            ["udp"] = 17,
            ["rdp"] = 27,
            ["esp"] = 50,
            ["ah"] = 51,
            ["icmp6"] = 58,
            ["l2tp"] = 115,
            ["sctp"] = 132,
            ["udplite"] = 136
        }, 0xff)
    };

    public static readonly Dictionary<string, ulong> Characteristics = new()
    {
        ["inbound"] = 1UL << 63,
        ["multicast"] = 1UL << 62,
        ["broadcast"] = 1UL << 61,
        ["ipauth"] = 1UL << 60,
        ["tcp_fin"] = 0x001,
        ["tcp_syn"] = 0x002,
        ["tcp_rst"] = 0x004,
        ["tcp_psh"] = 0x008,
        ["tcp_ack"] = 0x010,
        ["tcp_urg"] = 0x020,
        ["tcp_ece"] = 0x040,
        ["tcp_cwr"] = 0x080,
        ["tcp_ns"] = 0x100,
        ["tcp_rs2"] = 0x200,
        ["tcp_rs1"] = 0x400,
        ["tcp_rs0"] = 0x800
    };

    /// <summary>Words that start a statement or a match, and so cannot be used as names.</summary>
    public static readonly HashSet<string> Reserved =
    [
        .. Actions.Keys, .. TagMatches.Keys, .. RangeMatches.Keys, .. NumberMatches.Keys,
        "tag", "cap", "macro", "include", "id", "default", "enum", "flag", "and", "or", "not",
        "ztsrc", "ztdest", "macsrc", "macdest", "ipsrc", "ipdest", "iptos", "icmp", "chr", "random"
    ];
}
