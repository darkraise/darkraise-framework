using System.Diagnostics;
using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Templates;
using static Darkraise.Tests.Inference.Templates.TemplateRendering;

namespace Darkraise.Tests.Inference.Templates;

/// <summary>Every expected text here was written by Jinja 3.1.6 with the settings of transformers.</summary>
public sealed class TemplateLanguageTests
{
    private static readonly TemplateMessage[] Messages = [new("user", " Hi\n😀a\"b\\ "), new("assistant", "a,b,,c")];

    [Theory]
    [InlineData(
        "{{ -7 % 3 }} {{ 7 % -3 }} {{ 1 - 2 - 3 }} {{ 1_000 + true }} {{ -(messages|length) }} {{ -(-3) }}",
        "2 -2 -4 1001 -2 3"
    )]
    [InlineData("{{ 'x' ~ 1 ~ none ~ true ~ foo }}{{ 'a' + 'b' ~ 1 }}{{ 'a' 'b' \"c\" }}", "x1NoneTrueab1abc")]
    [InlineData(
        "{{ 1 < 2 < 3 }} {{ 3 > 2 > 2 }} {{ 1 == true }} {{ 'b' <= 'a' }} {{ none == foo }}",
        "True False True False False"
    )]
    [InlineData("{{ [{'a': 1}, 'x'] == [{'a': true}, 'x'] }} {{ {'a': 1} == {'a': 2} }}", "True False")]
    [InlineData("{{ '\\ue000' < '\\U0001F600' }} {{ 'a' < 'ab' }}", "True True")]
    [InlineData(
        "{{ 'b' in 'abc' }} {{ 1 in [3, true] }} {{ 'role' in messages[0] }} {{ 'x' not in foo }}",
        "True True True True"
    )]
    [InlineData("{{ 0 or 'z' }}{{ '' and 1 }}{{ not foo is defined }}{{ 'a' in ['a'] and not 'b' in ['a'] }}", "zTrueTrue")]
    [InlineData("{{ 'yes' if 1 else 'no' }}{{ 'yes' if 0 }}{{ 'a' if 0 else 'b' if 0 else 'c' }}", "yesc")]
    [InlineData("{{ \"\\n\\x41\\u00e9\\U0001F600\\101\\q\\\\\\\"'\" }}", "\nAé😀A\\q\\\"'")]
    [InlineData("{{ {'a': {'b': 1}}['a']['b'] }}{{ {'a': 1, 'a': 2}.get('a') }}{{ {}.get('z', 'd') }}{{ ()|length }}", "12d0")]
    public void Expressions(string template, string expected) => Assert.Equal(expected, Render(template, Messages).Text);

    [Theory]
    [InlineData("{{ messages[0].content|length }}", "10")]
    [InlineData("{{ messages[0].content[-3:] }}|{{ messages[0].content[::-1] }}", "b\\ | \\b\"a😀\niH ")]
    [InlineData("{{ messages[0].content[4] }}{{ messages[0].content[3:-2:2] }}{{ messages[0].content[100:] }}", "😀\nab")]
    [InlineData("{{ messages[5] }}{{ messages[0].nope }}{{ messages[0]['nope'] }}{{ none.x }}{{ 1[0] }}|", "|")]
    [InlineData(
        "{{ [1,2,3,4][::-1]|join }} {{ [1,2,3,4][1:-1]|join }} {{ [1,2,3,4][3:0:-2]|join }} {{ [1,2,3][-9:9:2]|join }}",
        "4321 23 42 13"
    )]
    [InlineData(
        "{{ messages[-1].content.split(',')|join('-') }} {{ ' x y  z '.split()|join('-') }} {{ 'a.b'.split('.')[-1] }}",
        "a-b--c x-y-z b"
    )]
    [InlineData(
        "{{ 'xxabxx'.strip('x') }} {{ 'xxabxx'.lstrip('x') }} {{ 'xxabxx'.rstrip('x') }} {{ 'aXbX'.replace('X', '--') }}",
        "ab abxx xxab a--b--"
    )]
    [InlineData("{{ 'abc'.startswith('ab') }} {{ 'abc'.endswith('ab') }}", "True False")]
    [InlineData("{{ '😁x😀'|trim('😀') }}|{{ '😁x😀'.lstrip('a😁') }}|{{ '😁x😀'.rstrip('😀x') }}", "😁x|x😀|😁")]
    [InlineData(
        "{{ messages[0].get is defined }}{{ messages[0]['items'] is defined }}{{ 'a'.upper is defined }}{{ [].index is defined }}",
        "TrueTrueTrueTrue"
    )]
    [InlineData(
        "{{ [].append is defined }}{{ {}.pop is defined }}{{ 'a'.get is defined }}{{ namespace(a=1).get is defined }}",
        "FalseFalseFalseFalse"
    )]
    [InlineData("{{ {'items': 1}['items'] }}{{ {'items': 1}.items is boolean }}{{ 'y' if {'items': 0}.items }}", "1Falsey")]
    public void Parts_of_texts_and_lists(string template, string expected) =>
        Assert.Equal(expected, Render(template, Messages).Text);

    [Theory]
    [InlineData("{{ foo|default('d') }}{{ ''|default('d') }}{{ ''|default('e', true) }}{{ none|default('d') }}", "deNone")]
    [InlineData("{{ x|default(default_value='d') }}{{ ''|default('e', boolean=true) }}", "de")]
    [InlineData("{{ '12'|int + 1 }} {{ '3.9'|int }} {{ 'x'|int(5) }} {{ none|int }} {{ ' -4 '|int }}", "13 3 5 0 -4")]
    [InlineData(
        "{{ '1_000'|int }} {{ '1__0'|int(7) }} {{ '_1'|int(7) }} {{ '1_0.5'|int }} {{ '1_e3'|int(7) }} {{ '1e1_0'|int }}",
        "1000 7 7 10 7 10000000000"
    )]
    [InlineData("{{ '1e1000'|int(7) }} {{ 'inf'|int(7) }} {{ '-9223372036854775808'|int }}", "7 7 -9223372036854775808")]
    [InlineData("{{ 'straße ŉ ﬁ ı ſ ǆ ᾳ 𐐨'|upper }}", "STRASSE ʼN FI I S Ǆ ΑΙ 𐐀")]
    [InlineData(
        "{{ ['a', 'b']|map('upper')|list|join('+') }} {{ 'abc'|list|join('.') }} {{ foo|join('x') }}{{ foo|length }}",
        "A+B a.b.c 0"
    )]
    [InlineData(
        "{{ ('a,b,c'.split(',')|last).strip() }}{{ 'abc'|first }}{{ {'x': 1, 'y': 2}|last }}{{ []|first }}{{ foo|last is defined }}",
        "cayFalse"
    )]
    [InlineData("{% for k, v in {'B': 1, 'a': 2, 'C': 3}|dictsort %}{{ k }}{{ v }}{% endfor %}", "a2B1C3")]
    [InlineData(
        "{% for k, v in {'x': 1, 'y': '2'}|items %}{{ k }}={{ v }}{% if not loop.last %};{% endif %}{% endfor %}",
        "x=1;y=2"
    )]
    [InlineData(
        "{{ 'x' is string }}{{ messages is mapping }}{{ messages[0] is sequence }}{{ 1 is iterable }}{{ foo is iterable }}",
        "TrueFalseTrueFalseTrue"
    )]
    [InlineData(
        "{{ none is none }}{{ 1 is true }}{{ false is false }}{{ 1 is boolean }}{{ foo is not undefined }}",
        "TrueFalseTrueFalseFalse"
    )]
    [InlineData("{{ range(3)|join }} {{ range(1, 4)|join }} {{ range(5, 0, -2)|join }} {{ range(3, 1)|join }}|", "012 123 531 |")]
    [InlineData(
        "{{ strftime_now('%Y-%m-%d %d %b %Y %B %A %a %H:%M:%S %I %p %j %y %-d %-m %% %-H') }}",
        "2026-12-31 31 Dec 2026 December Thursday Thu 09:05:07 09 AM 365 26 31 12 % 9"
    )]
    [InlineData("{{ strftime_now('%-M %-T %-% 100%') }}{{ strftime_now('a%-') }}", "5 09:05:07 % 100%a%-")]
    [InlineData("{{ strftime_now is defined }}{{ tools is none }}{{ add_generation_prompt }}{{ bos_token }}", "TrueTrueTrue")]
    public void Functions(string template, string expected) => Assert.Equal(expected, Render(template, Messages).Text);

    [Theory]
    [InlineData("{{ messages[0]|tojson }}", "{\"role\": \"user\", \"content\": \" Hi\\n😀a\\\"b\\\\ \"}")]
    [InlineData("{{ messages[0].content|tojson(ensure_ascii=true) }}", "\" Hi\\n\\ud83d\\ude00a\\\"b\\\\ \"")]
    [InlineData(
        "{{ {'b': 1, 'a': [none, false]}|tojson(separators=(',', ':'), sort_keys=true) }}",
        "{\"a\":[null,false],\"b\":1}"
    )]
    [InlineData(
        "{{ {'b': [1, 2], 'a': [], 'c': {}}|tojson(indent=2) }}",
        "{\n  \"b\": [\n    1,\n    2\n  ],\n  \"a\": [],\n  \"c\": {}\n}"
    )]
    [InlineData("{{ '\\u2028\\x7f\\x01'|tojson }}", "\"\u2028\u007f\\u0001\"")]
    public void Json(string template, string expected) => Assert.Equal(expected, Render(template, Messages).Text);

    [Theory]
    [InlineData(
        "{% for x in [1,2,3,4,5] %}{% if x == 2 %}{% continue %}{% endif %}{% if x == 4 %}{% break %}{% endif %}{{ loop.index0 }}:{{ loop.previtem }}<{{ x }}>{{ loop.nextitem }} {% endfor %}",
        "0:<1>2 2:2<3>4 "
    )]
    [InlineData("{% set a = 1 %}{% for i in range(3) %}{% set a = a + i %}{{ a }}{% endfor %}{{ a }}", "1231")]
    [InlineData(
        "{% set ns = namespace(a=1) %}{% for i in range(3) %}{% set ns.a = ns.a + i %}{% endfor %}{{ ns.a }}{{ ns.b is defined }}",
        "4False"
    )]
    [InlineData("{% if 0 %}a{% elif 1 %}{% set q = 5 %}b{% else %}c{% endif %}{{ q }}", "b5")]
    [InlineData("{% set b %} x {{ 1 }}{% set inner = 3 %} {% endset %}[{{ b }}]{{ inner }}", "[ x 1 ]")]
    [InlineData(
        "{% for x in [1,2] %}{% for y in [loop.index0, 7] %}{{ loop.index0 }}{{ y }}{% endfor %}{{ loop.last }}{% endfor %}",
        "0017False0117True"
    )]
    [InlineData(
        "{% macro m(a, b=2, c=a) %}({{ a }},{{ b }},{{ c }}){{ later('z') }}{% endmacro %}{% macro later(z) -%} L{{ z }} {%- endmacro %}{{ m(1) }}{{ m(1, c=3) }}{{ m() }}{{ m(b=1, a=9)|trim('()') }}",
        "(1,2,1)Lz(1,2,3)Lz(,2,)Lz9,1,9)Lz"
    )]
    [InlineData("{% macro f(n) %}{% if n %}{{ n }}{{ f(n - 1) }}{% endif %}{% endmacro %}{{ f(5) }}", "54321")]
    [InlineData("{% generation %}{% set g = 1 %}G{{ g }}{% endgeneration %}{{ g }}", "G1")]
    public void Statements(string template, string expected) => Assert.Equal(expected, Render(template, Messages).Text);

    [Theory]
    [InlineData("  {% if 1 %}\n  a\n  {% endif %}\n b\n", "  a\n b")]
    [InlineData("x  {% if 1 %}  \n y{% endif %}\n\n", "x    \n y")]
    [InlineData("  {%+ if 1 %}\n a{% endif +%}\n b", "   a\n b")]
    [InlineData("a \n\n {%- if 1 -%} \n\n b {%- endif -%}  \n c", "abc")]
    [InlineData("{{ 1 }}\n{{ 2 }}  \n  {{- 3 -}}  \n 4\n\n", "1\n234\n")]
    [InlineData("  {# c #}\nx\n  {#- c -#}\n y {# z #}  \nq", "xy   \nq")]
    [InlineData("a\r\nb\r{% if 1 %}\r\nc{% endif %}\r\n", "a\nb\nc")]
    [InlineData("{{ '%}' }}{{ '}}' }}{{ {'a':{'b':{}}}|length}}{a}%}", "%}}}1{a}%}")]
    [InlineData("", "")]
    public void White_space_around_tags(string template, string expected) =>
        Assert.Equal(expected, Render(template, Messages).Text);

    [Theory]
    [InlineData("a\n{{ x|title }}", "the filter 'title' in line 2")]
    [InlineData("{{ x|map('title') }}", "the filter 'title' in line 1")]
    [InlineData("{{ x|map(attribute='a') }}", "the filter 'map' without")]
    [InlineData("{{ x|tojson(default=1) }}", "'tojson' with the argument 'default'")]
    [InlineData("{{ x|trim(1, 2) }}", "'trim' with 2 arguments")]
    [InlineData("\n\n{{ x is divisibleby(3) }}", "the test 'divisibleby' in line 3")]
    [InlineData("{% if 0 %}{{ lipsum() }}{% endif %}", "the function 'lipsum'")]
    [InlineData("{{ x.append(1) }}", "the method 'append'")]
    [InlineData("{% include 'a' %}", "the statement 'include'")]
    [InlineData("{% raw %}{{{% endraw %}", "the statement 'raw'")]
    [InlineData("{% for x in y if x %}{% endfor %}", "the condition of a 'for'")]
    [InlineData("{% for x in y %}{% else %}{% endfor %}", "the 'else' of a 'for'")]
    [InlineData("{% for x in y %}{{ loop.cycle }}{% endfor %}", "'loop.cycle'")]
    [InlineData("{% macro m() %}{{ varargs }}{% endmacro %}", "the variable 'varargs'")]
    [InlineData("{{ 2 * 3 }}", "the operator '*'")]
    [InlineData("{{ 1.5 }}", "the number '1.5' that is not whole")]
    [InlineData("{{ 99999999999999999999 }}", "a number of more than 63 bits")]
    [InlineData("{% set a = 1, 2 %}", "a tuple without parentheses")]
    [InlineData("{% set a, b = c %}", "this form of 'set'")]
    [InlineData("{{ dict([]) }}", "'dict' with a value that has no name")]
    public void What_is_not_known_is_refused_by_its_name_and_line(string template, string what) =>
        Assert.Contains(what, Assert.Throws<UnsupportedFormatException>(() => Parse(template)).Message);

    [Theory]
    [InlineData("{{ a")]
    [InlineData("{# a")]
    [InlineData("{{ 'a }}")]
    [InlineData("{{ '\\xg0' }}")]
    [InlineData("{{ '\\U00110000' }}")]
    [InlineData("{{ a b }}")]
    [InlineData("{{ (a }}")]
    [InlineData("{{ a ] }}")]
    [InlineData("{{ ! }}")]
    [InlineData("{{ if }}")]
    [InlineData("{{ range() }}")]
    [InlineData("{{ f(a=1, a=2) }}")]
    [InlineData("{% %}")]
    [InlineData("{% if a %}")]
    [InlineData("{% endif %}")]
    [InlineData("{% if a %}{% endfor %}")]
    [InlineData("{% break %}")]
    [InlineData("{% for a of b %}{% endfor %}")]
    [InlineData("{%")]
    [InlineData("{{")]
    public void A_broken_template_is_refused(string template) =>
        Assert.StartsWith(
            "The chat template is broken in line 1: ",
            Assert.Throws<MalformedFileException>(() => Parse(template)).Message
        );

    [Theory]
    [InlineData("\n{{ foo.bar }}", "in line 2: it reads 'bar' of 'foo', which is undefined.")]
    [InlineData("{{ 'a' + foo }}", "it calculates with a text and 'foo', which is undefined")]
    [InlineData("{{ 'a' + 1 }}", "it calculates with a text and a number")]
    [InlineData("{{ 1 in 'abc' }}", "it looks for a number in a text")]
    [InlineData("{{ 1 < 'a' }}", "it compares the order of a number and a text")]
    [InlineData("{{ none|length }}", "it asks for the length of none")]
    [InlineData("{{ messages }}", "it writes a list as a text")]
    [InlineData("{{ namespace()|tojson }}", "it writes a namespace as JSON")]
    [InlineData("{% for a in none %}{% endfor %}", "it goes through the elements of none")]
    [InlineData("{% for a, b in [(1, 2, 3)] %}{% endfor %}", "it takes 3 values apart into 2")]
    [InlineData("{% macro m(a) %}{% endmacro %}{{ m(1, 2) }}", "it gives 'm' too many arguments")]
    [InlineData("{% macro m(a) %}{% endmacro %}{{ m(1, a=2) }}", "an argument 'a' that it cannot take")]
    [InlineData("{% set foo.a = 1 %}", "which is no namespace")]
    [InlineData("{{ 1 % 0 }}", "it divides by zero")]
    [InlineData("{{ '99999999999999999999'|int }}", "a number of more than 63 bits")]
    [InlineData("{{ '-1e19'|int }}", "a number of more than 63 bits")]
    [InlineData("{% for i in [1] %}{% set l = loop %}{{ l.index }}{% endfor %}", "it reads 'loop.index', which is not supported")]
    [InlineData("{% for i in [1] %}{{ loop['length'] }}{% endfor %}", "it reads 'loop.length', which is not supported")]
    [InlineData(
        "{% macro m(l) %}{{ l.revindex0 }}{% endmacro %}{% for i in [1] %}{{ m(loop) }}{% endfor %}",
        "it reads 'loop.revindex0', which is not supported"
    )]
    [InlineData("{{ messages[0].items }}", "it writes a function as a text")]
    [InlineData("{{ 9223372036854775807 + 1 }}", "more than 63 bits")]
    [InlineData("{{ [1][::0] }}", "a step of zero")]
    [InlineData("{{ 'a'.split('') }}", "it splits a text at an empty one")]
    [InlineData("{{ strftime_now('%Q') }}", "a form of the date that is not supported")]
    public void What_Python_would_refuse_is_an_error_of_the_prompt(string template, string error)
    {
        TemplatePrompt prompt = Render(template, Messages);

        Assert.StartsWith("The chat template of the model fails in line ", prompt.Error);
        Assert.Contains(error, prompt.Error!);
        Assert.Equal("", prompt.Text);
    }

    [Theory]
    [InlineData("{% for i in range(999999999) %}{% endfor %}", "it takes more than 1000000 steps")]
    [InlineData("{% for i in range(999999) %}{% for j in range(999999) %}{% endfor %}{% endfor %}", "1000000 steps")]
    [InlineData(
        "{% set n = namespace(x=[1]) %}{% for i in range(60) %}{% set n.x = [n.x, n.x] %}{% endfor %}{{ n.x|tojson }}",
        "1000000 steps"
    )]
    [InlineData(
        "{% set n = namespace(x='a') %}{% for i in range(20) %}{% set n.x = n.x ~ n.x %}{% endfor %}{% for i in range(9999) %}{{ 'b' ~ n.x in n.x ~ 'c' }}{% endfor %}",
        "1000000 steps"
    )]
    [InlineData(
        "{% set n = namespace(x='a') %}{% for i in range(60) %}{% set n.x = n.x ~ n.x %}{% endfor %}",
        "longer than 16777216 characters"
    )]
    [InlineData("{% macro f() %}{{ f() }}{% endmacro %}{{ f() }}", "it nests too deep")]
    [InlineData(
        "{% set n = namespace(x=[]) %}{% for i in range(9999) %}{% set n.x = [n.x] %}{% endfor %}{{ n.x == [n.x] }}{{ n.x|tojson }}",
        "it nests too deep"
    )]
    public void An_endless_template_ends_by_a_limit(string template, string error) =>
        Assert.Contains(error, Render(template, Messages).Error!);

    [Theory]
    [InlineData("{% set m = {t: 1} %}")]
    [InlineData("{% if t in m %}{% endif %}")]
    [InlineData("{% if m.get(t) %}{% endif %}")]
    [InlineData("{% set z = m|dictsort %}")]
    public void A_long_key_of_a_mapping_is_paid_for(string statement) =>
        Assert.Contains(
            "1000000 steps",
            Render(
                "{% set n = namespace(t='a') %}{% for i in range(17) %}{% set n.t = n.t ~ n.t %}{% endfor %}{% set t = n.t %}"
                    + "{% set m = {t: 1} %}{% for i in range(9999) %}"
                    + statement
                    + "{% endfor %}"
            ).Error!
        );

    [Fact]
    public void The_parameters_of_a_macro_are_paid_for()
    {
        string parameters = string.Join(',', Enumerable.Range(0, 2_000).Select(i => $"a{i}=1"));
        const string loop = "{% for i in range(600) %}{{ m() }}{% endfor %}";

        Assert.Contains("1000000 steps", Render($"{{% macro m({parameters}) %}}{{% endmacro %}}{loop}").Error!);
        Assert.Contains(
            "1000000 steps",
            Render($"{{% macro m({parameters}) %}}{{% endmacro %}}{{{{ m({parameters}) }}}}").Error!
        );
    }

    [Fact]
    public void A_name_has_a_limit()
    {
        string longest = new('a', 256);

        Assert.Equal("1", Render($"{{% set {longest} = 1 %}}{{{{ {longest} }}}}").Text);
        Assert.Contains(
            "a name of more than 256 characters in line 2",
            Assert.Throws<UnsupportedFormatException>(() => Parse($"\n{{{{ {longest}a }}}}")).Message
        );
    }

    [Fact]
    [Trait("Category", "Timing")]
    public void A_template_of_the_largest_size_is_read_in_seconds()
    {
        string texts = "{{ " + string.Concat(Enumerable.Repeat("\"a\"", 349_000)) + " }}";
        string names = "{{ namespace(" + string.Join(',', Enumerable.Range(0, 110_000).Select(i => $"a{i}=1")) + ") is none }}";

        long start = Stopwatch.GetTimestamp();
        Assert.Equal(349_000, Render(texts).Text.Length);
        Parse(names);

        Assert.True(Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(10), $"It took {Stopwatch.GetElapsedTime(start)}.");
    }

    [Theory]
    [InlineData("{{ messages[0][messages[0].content].x }}", "it reads 'x' of 'an item', which is undefined")]
    [InlineData("{{ namespace()[messages[0].content] + 1 }}", "'an item', which is undefined")]
    [InlineData("{{ foo[messages[0].content] }}", "it reads 'an item' of 'foo', which is undefined")]
    public void An_error_does_not_show_the_text_of_a_message(string template, string error)
    {
        string? shown = Render(template, new TemplateMessage("user", "private")).Error;

        Assert.Contains(error, shown!);
        Assert.DoesNotContain("private", shown!);
    }

    [Fact]
    public void The_number_of_a_day_loses_all_its_zeros()
    {
        ManualClock clock = new() { Zone = TimeZoneInfo.Utc };
        clock.Advance(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero) - clock.GetUtcNow());
        TemplatePrompt prompt = Parse("{{ strftime_now('%-j %j %-H') }}")
            .Render(new TemplateInput([]) { TimeProvider = clock }, TestContext.Current.CancellationToken);

        Assert.Equal("1 001 0", prompt.Text);
    }

    [Fact]
    public void A_deep_template_does_not_exhaust_a_small_stack()
    {
        string deepest =
            string.Concat(Enumerable.Repeat("{% if 1 %}", 62)) + "x" + string.Concat(Enumerable.Repeat("{% endif %}", 62));
        string brackets = "{{ " + new string('(', 62) + "1" + new string(')', 62) + " }}";
        string tooDeep = "{{ " + new string('[', 70) + new string(']', 70) + " }}";
        const string recursion = "{% macro f(x) %}{% if x %}{{ f([x]|list)|trim }}{% endif %}{% endmacro %}{{ f(1) }}";
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        string[] results = [];

        Thread thread = new(
            () =>
                results = [
                    .. new[] { deepest, brackets, tooDeep, recursion }.Select(template =>
                    {
                        try
                        {
                            TemplatePrompt prompt = ChatTemplate
                                .Parse(template, InferenceLimits.Default, cancellationToken)
                                .Render(new TemplateInput([]), cancellationToken);
                            return prompt.Error ?? prompt.Text;
                        }
                        catch (UnsupportedFormatException e)
                        {
                            return e.Message;
                        }
                    }),
                ],
            maxStackSize: 512 * 1024
        );
        thread.Start();
        thread.Join();

        Assert.Equal(["x", "1"], results[..2]);
        Assert.Contains("a nesting of more than 64", results[2]);
        Assert.Contains("it nests too deep", results[3]);
    }

    [Fact]
    public void Long_conversations_stay_within_the_limits()
    {
        const string template =
            "{% for m in messages[::-1] %}{% if '</think>' in m.content %}{{ m.content.split('</think>')[-1] }}{% endif %}{% endfor %}"
            + "{% for m in messages %}{{ '<|' + m.role + '|>\\n' + m.content.strip() + '<|end|>\\n' }}{% endfor %}";
        TemplateMessage[] many = [.. Enumerable.Range(0, 4000).Select(i => new TemplateMessage("user", $"text {i}"))];
        TemplateMessage[] big = [.. Enumerable.Range(0, 4).Select(_ => new TemplateMessage("user", new string('x', 1_000_000)))];

        Assert.EndsWith("text 3999<|end|>\n", Render(template, many).Text);
        Assert.Equal(4 * (1_000_000 + "<|user|>\n<|end|>\n".Length), Render(template, big).Text.Length);
    }

    [Fact]
    public void The_size_of_a_template_is_limited()
    {
        InferenceLimits limits = InferenceLimits.Default with { MaxTemplateBytes = 4 };
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        Assert.Equal("жж", ChatTemplate.Parse("жж", limits, cancellationToken).Render(new([]), cancellationToken).Text);
        Assert.Throws<InferenceLimitExceededException>(() => ChatTemplate.Parse("жжa", limits, cancellationToken));
    }

    [Fact]
    public void Damaged_templates_never_fail_in_another_way()
    {
        const string template =
            "{%- macro m(a, b=1) %}{{- a|trim ~ b }}{% endmacro %}{# c #}{% set ns = namespace(x='') %}\n"
            + "{% for x in messages[::-1] %}{%- if x.role == 'user' and not loop.first %}{% set ns.x = x.content.split(',')[0] %}"
            + "{% else %}{{ m(x['content'], b=x|tojson) }}{% endif %}{% endfor %}{{ [1, 'a', {'k': (2,)}]|tojson }}{{ ns.x }}";
        string[] pieces =
        [
            "{%",
            "%}",
            "{{",
            "}}",
            "-",
            "'",
            "(",
            ")",
            "[",
            "]",
            "{",
            "}",
            "|",
            ".",
            ",",
            "=",
            "\\",
            " if ",
            " is ",
            "9",
            "\n",
        ];
        Random random = new(17);
        for (int round = 0; round < 2000; round++)
        {
            string damaged = template;
            for (int change = random.Next(1, 4); change > 0; change--)
            {
                int start = random.Next(damaged.Length);
                damaged = damaged[..start] + pieces[random.Next(pieces.Length)] + damaged[(start + random.Next(2))..];
            }

            try
            {
                Render(damaged, Messages);
            }
            catch (FileFormatException) { }
        }
    }
}
