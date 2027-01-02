using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Templates;

namespace Darkraise.AotTests.Modules;

internal static partial class InferenceChecks
{
    private static void RegisterTemplates(List<Check> checks)
    {
        checks.Add(new("Inference/Templates", "a chat template writes a prompt and knows its own text", RenderTemplate));
        checks.Add(new("Inference/Templates", "an endless, a deep and an unknown template are refused", RefuseTemplates));
    }

    private static void RenderTemplate(CheckContext context)
    {
        // Built from the constructs of the published templates; the prompt is Jinja's.
        const string template = """
            {%- macro quote(value, mark='"') %}{{- mark ~ value|trim ~ mark }}{% endmacro %}
            {{- bos_token }}{% set ns = namespace(last=0) %}
            {% for message in messages[::-1] %}
                {%- if message.role == 'user' and ns.last == 0 %}{% set ns.last = messages|length - loop.index0 %}{% endif %}
            {% endfor %}
            {%- for message in messages %}
                {{- '<|' + message.role + '|>' + message['content'].split('</think>')[-1].lstrip('\n') }}
                {%- if loop.last %}{{ quote(ns.last) }}{% else %}<|end|>{% endif %}
            {% endfor %}
            {%- for key, value in {'b': messages[0].content, 'a': none}|dictsort %}{{ key }}={{ value|tojson }};{% endfor %}
            {{- strftime_now('%d %b %Y') }}
            {%- if enable_thinking is defined and enable_thinking is true %}<think>{% endif %}
            """;
        TemplatePrompt prompt = ChatTemplate
            .Parse(template, InferenceLimits.Default, CancellationToken.None)
            .Render(
                new TemplateInput([
                    new("user", "\"<|end|>\" 😀"),
                    new("assistant", "<think>\nhm\n</think>\n\nA"),
                    new("user", "ж"),
                ])
                {
                    SpecialTokens = new Dictionary<string, string> { ["bos_token"] = "<s>" },
                    Thinking = true,
                    TimeProvider = new NewYear(),
                },
                CancellationToken.None
            );

        context.Require(prompt.Error is null, $"the template failed: {prompt.Error}");
        string trusted = string.Join('#', prompt.Trusted.Select(range => prompt.Text[range]));
        const string expected = "<s><|user|>#<|end|><|assistant|>#<|end|><|user|>#\"3\"a=null;b=#;01 Jan 2027<think>";
        context.Require(trusted == expected, $"the text of the template is {trusted}");
        const string json = "b=\"\\\"<|end|>\\\" 😀\";";
        context.Require(prompt.Text.Contains(json, StringComparison.Ordinal), $"the prompt is {prompt.Text}");
        context.Require(prompt.StartsInReasoning, "the prompt does not start in the reasoning");
    }

    private static void RefuseTemplates(CheckContext context)
    {
        foreach (
            (string template, string error) in new[]
            {
                ("{% for i in range(99999) %}{% for j in range(99999) %}{% endfor %}{% endfor %}", "1000000 steps"),
                ("{% macro f() %}{{ f() }}{% endmacro %}{{ f() }}", "nests too deep"),
                ("{{ raise_exception('no') }}", "no"),
            }
        )
        {
            TemplatePrompt prompt = ChatTemplate
                .Parse(template, InferenceLimits.Default, CancellationToken.None)
                .Render(new TemplateInput([]), CancellationToken.None);
            context.Require(
                prompt.Error?.Contains(error, StringComparison.Ordinal) == true,
                $"'{template}' gave the error '{prompt.Error}'"
            );
        }

        try
        {
            ChatTemplate.Parse("\n{{ messages|shuffle }}", InferenceLimits.Default, CancellationToken.None);
            context.Require(false, "an unknown filter was taken");
        }
        catch (UnsupportedFormatException e)
        {
            context.Require(e.Message.Contains("'shuffle' in line 2", StringComparison.Ordinal), e.Message);
        }
    }

    private sealed class NewYear : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        public override DateTimeOffset GetUtcNow() => new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
    }
}
