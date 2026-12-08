using System.Security.Cryptography;

namespace Darkraise.Tests.Remote.Acceptance.FrameworkSupport;

internal sealed class FixtureDsa : DSA
{
    public override byte[] CreateSignature(byte[] rgbHash) => throw new NotSupportedException();

    public override bool VerifySignature(byte[] rgbHash, byte[] rgbSignature) => throw new NotSupportedException();

    public override DSAParameters ExportParameters(bool includePrivateParameters) => throw new NotSupportedException();

    public override void ImportParameters(DSAParameters parameters) => throw new NotSupportedException();
}
