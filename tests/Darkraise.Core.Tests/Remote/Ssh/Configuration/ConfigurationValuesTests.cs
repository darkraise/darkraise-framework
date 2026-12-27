using Darkraise.Remote.Ssh.Configuration;

namespace Darkraise.Tests.Remote.Ssh.Configuration;

// The readers of one value each: ssh_config(5), and TIME FORMATS of sshd_config(5).
public sealed class ConfigurationValuesTests
{
    [Fact]
    public void A_time_is_a_row_of_numbers_with_units()
    {
        (string Text, long? Seconds)[] rows =
        [
            ("0", 0),
            ("90", 90),
            ("90s", 90),
            ("10m", 600),
            ("1h30m", 5_400),
            ("1H30M", 5_400),
            ("1w2d3h4m5s", 788_645),
            ("1h30", 3_630),
            ("30s1h", 3_630),
            ("007", 7),
            ("2147483647", 2_147_483_647),
            ("2147483648", null),
            ("4000w", null),
            ("99999999999999999999", null),
            ("9223372036854775807w", null),
            ("", null),
            ("s", null),
            ("1x", null),
            ("1ss", null),
            ("-1", null),
            ("+1", null),
            ("1 ", null),
            (" 1", null),
            ("1.5", null),
            ("1m ", null),
            ("\u0661", null),
        ];
        foreach ((string text, long? seconds) in rows)
        {
            Assert.Equal((text, seconds is not null), (text, ConfigurationValues.TryReadTime(text, out TimeSpan time)));
            Assert.Equal((text, TimeSpan.FromSeconds(seconds ?? 0)), (text, time));
        }

        Assert.True(ConfigurationValues.TryReadTime("None", out TimeSpan infinite));
        Assert.Equal(Timeout.InfiniteTimeSpan, infinite);
    }

    [Fact]
    public void A_size_is_a_number_with_a_unit()
    {
        (string Text, long? Size)[] rows =
        [
            ("0", 0),
            ("512", 512),
            ("1K", 1_024),
            ("1k", 1_024),
            ("16M", 16_777_216),
            ("4g", 4_294_967_296),
            ("8589934591G", 9_223_372_035_781_033_984),
            ("9223372036854775807", long.MaxValue),
            ("default", 0),
            ("DEFAULT", 0),
            ("8589934592G", null),
            ("9223372036854775808", null),
            ("", null),
            ("K", null),
            ("1T", null),
            ("1KK", null),
            ("-1", null),
            ("1 K", null),
            ("none", null),
        ];
        foreach ((string text, long? size) in rows)
        {
            Assert.Equal((text, size is not null), (text, ConfigurationValues.TryReadSize(text, out long read)));
            Assert.Equal((text, size ?? 0), (text, read));
        }
    }

    [Fact]
    public void A_flag_and_a_port_are_read_in_one_way_alone()
    {
        (string Text, bool? Flag)[] flags =
        [
            ("yes", true),
            ("YES", true),
            ("true", true),
            ("no", false),
            ("False", false),
            ("1", null),
            ("on", null),
            ("", null),
            ("yes ", null),
        ];
        foreach ((string text, bool? flag) in flags)
        {
            Assert.Equal((text, flag is not null), (text, ConfigurationValues.TryReadFlag(text, out bool read)));
            Assert.Equal((text, flag ?? false), (text, read));
        }

        (string Text, int? Port)[] ports =
        [
            ("0", 0),
            ("22", 22),
            ("022", 22),
            ("65535", 65_535),
            ("65536", null),
            ("4294967318", null),
            ("ssh", null),
            ("-1", null),
            (" 22", null),
            ("", null),
        ];
        foreach ((string text, int? port) in ports)
        {
            int? found = ConfigurationValues.TryReadPort(text, out int read) ? read : null;
            Assert.Equal((text, port), (text, found));
        }
    }

    [Fact]
    public void An_end_of_a_forward_is_a_port_with_an_address_or_a_path()
    {
        (string Text, (string? Host, int Port, string? Path)? Expected)[] rows =
        [
            ("80", (null, 80, null)),
            ("0", (null, 0, null)),
            ("localhost:80", ("localhost", 80, null)),
            ("*:80", ("*", 80, null)),
            (":80", ("", 80, null)),
            ("127.0.0.1:0", ("127.0.0.1", 0, null)),
            ("[::1]:80", ("::1", 80, null)),
            ("[localhost]:80", ("localhost", 80, null)),
            ("[]:80", ("", 80, null)),
            ("/run/a.sock", (null, 0, "/run/a.sock")),
            ("/run/a:80", (null, 0, "/run/a:80")),
            ("[/run/a:80]", (null, 0, "/run/a:80")),
            ("./a", (null, 0, "./a")),
            ("", null),
            ("ssh", null),
            ("localhost", null),
            ("localhost:", null),
            ("localhost:ssh", null),
            ("localhost:65536", null),
            ("::1:80", null),
            ("[::1]", null),
            ("[::1]80", null),
            ("[::1:80", null),
            ("::1]:80", null),
            ("[[::1]]:80", null),
            ("[a]b:80", null),
        ];
        List<string> wrong = [];
        foreach ((string text, (string? Host, int Port, string? Path)? expected) in rows)
        {
            bool isEnd = ConfigurationValues.TryReadForwardEnd(text, out string? host, out int port, out string? path);
            if ((isEnd ? (host, port, path) : ((string?, int, string?)?)null) != expected)
            {
                wrong.Add($"{text}: {isEnd} {host} {port} {path}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public void A_jump_is_a_list_of_hosts()
    {
        (string Text, (string? User, string Host, int? Port)[]? Hops)[] rows =
        [
            ("gate", [(null, "gate", null)]),
            ("bob@gate:2200", [("bob", "gate", 2200)]),
            ("a,b@c , d:23", [(null, "a", null), ("b", "c", null), (null, "d", 23)]),
            ("b@c@gate", [("b@c", "gate", null)]),
            (@"CORP\bob@gate", [(@"CORP\bob", "gate", null)]),
            ("[::1]", [(null, "::1", null)]),
            ("bob@[2001:db8::1]:23", [("bob", "2001:db8::1", 23)]),
            ("[gate]:23", [(null, "gate", 23)]),
            ("gate:", [(null, "gate", null)]),
            ("ssh://gate", [(null, "gate", null)]),
            ("SSH://bob@gate:23", [("bob", "gate", 23)]),
            ("ssh://b%6Fb@gate", [("bob", "gate", null)]),
            ("ssh://b%C3%BCr@[::1]:23", [("b\u00FCr", "::1", 23)]),
            // Outside of a URI a `%` starts a token.
            ("%r@gate", [("%r", "gate", null)]),
            ("b%6Fb@gate", [("b%6Fb", "gate", null)]),
            ("", null),
            (",", null),
            ("a,", null),
            (",a", null),
            ("a,,b", null),
            ("@gate", null),
            ("bob@", null),
            ("bob@:22", null),
            (":22", null),
            ("::1", null),
            ("gate:0", null),
            ("gate:65536", null),
            ("gate:ssh", null),
            ("gate:22:23", null),
            ("[::1", null),
            ("[]", null),
            ("[::1]23", null),
            ("a]", null),
            ("a b", null),
            ("a/23", null),
            ("ssh://gate/", null),
            ("ssh://", null),
            ("ssh://b%6@gate", null),
            ("ssh://b%zz@gate", null),
            ("ssh://b%@gate", null),
            ("ssh://b%FF@gate", null),
            ("ssh://b%0Ab@gate", null),
            ("ssh://%00@gate", null),
            ("b\u001Bb@gate", null),
        ];
        List<string> wrong = [];
        foreach ((string text, (string? User, string Host, int? Port)[]? hops) in rows)
        {
            IReadOnlyList<(string? User, string Host, int? Port)>? read = ConfigurationValues.ReadJump(text);
            if ((read is null) != (hops is null) || (read is not null && hops is not null && !read.SequenceEqual(hops)))
            {
                wrong.Add($"{text}: {(read is null ? "malformed" : string.Join(' ', read))}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public void A_list_of_patterns_matches_where_none_behind_a_mark_does()
    {
        (string Text, string Patterns, bool IgnoreCase, bool IsMatch)[] rows =
        [
            ("web", "web", false, true),
            ("web", "db,web", false, true),
            ("web", "db", false, false),
            ("Web", "web", false, false),
            ("Web", "web", true, true),
            ("web", "*,!web", false, false),
            ("web", "!web,*", false, false),
            ("web", "!db", false, false),
            ("web", "!db,w?b", false, true),
            ("web", "", false, false),
            ("web", " web", false, false),
        ];
        foreach ((string text, string patterns, bool ignoreCase, bool isMatch) in rows)
        {
            Assert.Equal((text, patterns, isMatch), (text, patterns, ConfigurationValues.Matches(text, patterns, ignoreCase)));
        }
    }

    [Fact]
    public void A_list_of_algorithms_changes_the_defaults_by_its_first_character()
    {
        string[] defaults = ["a1", "a2", "b1"];
        string[] all = ["a1", "b1", "c1", "a2", "c2"];
        (string List, bool Wildcards, string[] Expected)[] rows =
        [
            ("b1,a1", true, ["b1", "a1"]),
            ("b1,a1,b1", true, ["b1", "a1"]),
            ("c*", true, ["c1", "c2"]),
            ("c?,a1", true, ["c1", "c2", "a1"]),
            ("c*", false, ["c*"]),
            ("x9", true, ["x9"]),
            ("+c1", true, ["a1", "a2", "b1", "c1"]),
            ("+c*,a1", true, ["a1", "a2", "b1", "c1", "c2"]),
            ("+c*", false, ["a1", "a2", "b1", "c*"]),
            ("-a1", true, ["a2", "b1"]),
            ("-a*", false, ["b1"]),
            ("-*,!a1", true, ["a1"]),
            ("-x", true, ["a1", "a2", "b1"]),
            ("^b1", true, ["b1", "a1", "a2"]),
            ("^c*", true, ["c1", "c2", "a1", "a2", "b1"]),
            ("^x9,b1", true, ["x9", "b1", "a1", "a2"]),
            ("z*", true, []),
            ("-*", true, []),
            ("+", true, ["a1", "a2", "b1"]),
            ("", true, []),
        ];
        foreach ((string list, bool wildcards, string[] expected) in rows)
        {
            Assert.Equal(
                $"{list}: {string.Join(',', expected)}",
                $"{list}: {string.Join(',', ConfigurationValues.Assemble(list, defaults, all, wildcards))}"
            );
        }
    }
}
