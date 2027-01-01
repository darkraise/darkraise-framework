using System.Text;
using Darkraise.Inference;
using Darkraise.Inference.NGrams;

namespace Darkraise.Tests.Inference.NGrams;

internal static partial class ArpaFile
{
    internal static NgramModel Read(string text, InferenceLimits? limits = null) => Read(Encoding.UTF8.GetBytes(text), limits);

    internal static NgramModel Read(byte[] file, InferenceLimits? limits = null) =>
        NgramModel.Load(file, limits ?? InferenceLimits.Default, TestContext.Current.CancellationToken);
}
