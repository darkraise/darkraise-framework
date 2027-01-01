using System.Globalization;
using System.Text;
using Darkraise.Inference;
using Darkraise.Inference.NGrams;

namespace Darkraise.Tests.Inference.NGrams;

/// <summary>Models in the ARPA format, written for these tests.</summary>
internal static class ArpaFile
{
    /// <summary>
    /// Four words long. "ship lands", "ship lands here" and "soon again" are only there as the ends of longer sequences.
    /// </summary>
    internal static readonly string[][] Reference =
    [
        [
            "-2.5|<unk>",
            "-99|<s>|-0.5",
            "-1.25|</s>",
            "-0.9|старый|-0.3",
            "-1.1|ship|0",
            "-1.2|lands",
            "-1.3|here|-0.1",
            "-1.6|soon|-0.2",
            "-1.7|again",
        ],
        [
            "-0.4|<s> старый|-0.2",
            "-0.5|старый ship|-0.25",
            "-0.6|lands here",
            "-0.3|here </s>",
            "-0.7|ship soon|-0.05",
            "-0.8|<s> ship|-0.15",
            "-0.35|again </s>",
        ],
        ["-0.2|<s> старый ship|-0.15", "-0.15|старый ship lands|-0.35", "-0.45|ship soon again|0", "-0.55|lands here </s>|-0.2"],
        ["-0.05|<s> старый ship lands", "-0.11|старый ship lands here"],
    ];

    /// <summary>The same with so few sequences that those that are only ends need more room than a table of KenLM has.</summary>
    internal static readonly string[][] Crowded = [Reference[0], Reference[1][..5], Reference[2][..3], Reference[3]];

    internal static string Write(params string[][] sequences)
    {
        StringBuilder text = new("\\data\\\n");
        for (int i = 0; i < sequences.Length; i++)
            text.Append(CultureInfo.InvariantCulture, $"ngram {i + 1}={sequences[i].Length}\n");
        for (int i = 0; i < sequences.Length; i++)
            text.Append(CultureInfo.InvariantCulture, $"\n\\{i + 1}-grams:\n{string.Join('\n', sequences[i])}\n");
        return text.Append("\n\\end\\\n").Replace('|', '\t').ToString();
    }

    internal static NgramModel Read(string text, InferenceLimits? limits = null) => Read(Encoding.UTF8.GetBytes(text), limits);

    internal static NgramModel Read(byte[] file, InferenceLimits? limits = null) =>
        NgramModel.Load(file, limits ?? InferenceLimits.Default, TestContext.Current.CancellationToken);
}
