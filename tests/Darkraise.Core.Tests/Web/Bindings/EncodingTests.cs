namespace Darkraise.Tests.Web.Bindings;

[Trait("Category", "Webview")]
public sealed class EncodingTests
{
    [Theory]
    [InlineData("new TextEncoder().encode('é\\ud800x')", "195,169,239,191,189,120")]
    [InlineData("new TextEncoder().encoding", "utf-8")]
    [InlineData("Object.values(new TextEncoder().encodeInto('aé', new Uint8Array(2)))", "1,1")]
    [InlineData("new TextDecoder().decode(new Uint8Array([0xef, 0xbb, 0xbf, 0xc3, 0xa9, 0xff]))", "é\ufffd")]
    [InlineData("new TextDecoder('utf-8', { ignoreBOM: true }).decode(new Uint8Array([0xef, 0xbb, 0xbf])).length", "1")]
    [InlineData("new TextDecoder('latin1').encoding + new TextDecoder(' UTF-16 ').encoding", "windows-1252utf-16le")]
    [InlineData("new TextDecoder('euc-kr').decode(new Uint8Array([0x41, 0xc9, 0xa1]))", "A\ufffd")]
    [InlineData("new TextDecoder('euc-kr').decode(new Uint8Array([0x41, 0xc9]))", "A\ufffd")]
    [InlineData("new TextDecoder('shift_jis').decode(new Uint8Array([0xf0, 0x40]))", "\ue000")]
    [InlineData(
        "(() => { try { return new TextDecoder('euc-kr', { fatal: true }).decode(new Uint8Array([0xc9, 0xa1])) } catch (e) { return e.name } })()",
        "TypeError"
    )]
    [InlineData("new TextDecoder('windows-1251').decode(new Uint8Array([0xcf, 0xf0]).buffer)", "Пр")]
    [InlineData(
        "(() => { const d = new TextDecoder(); return d.decode(new Uint8Array([0xe2, 0x82]), { stream: true }) + '|' + d.decode(new Uint8Array([0xac])); })()",
        "|€"
    )]
    [InlineData(
        "(() => { const d = new TextDecoder(); return d.decode(new Uint8Array([0xef, 0xbb]), { stream: true }) + d.decode(new Uint8Array([0xbf, 0x61]), { stream: true }) + d.decode(new Uint8Array([0xef, 0xbb, 0xbf])).length; })()",
        "a1"
    )]
    [InlineData("new TextDecoder().decode()", "")]
    [InlineData("(() => { const a = new Uint32Array(4); return crypto.getRandomValues(a) === a && a.length; })()", "4")]
    public void Text_becomes_bytes_and_back(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open("");

        Assert.Equal(expected, page.Eval(source));
    }

    [Theory]
    [InlineData(
        "new TextDecoder('utf-9')",
        "RangeError: Failed to construct 'TextDecoder': The encoding label provided ('utf-9') is invalid."
    )]
    [InlineData(
        "new TextDecoder('replacement')",
        "RangeError: Failed to construct 'TextDecoder': The encoding label provided ('replacement') is invalid."
    )]
    [InlineData(
        "new TextDecoder('utf-8', { fatal: true }).decode(new Uint8Array([0xff]))",
        "TypeError: Failed to execute 'decode' on 'TextDecoder': The encoded data was not valid."
    )]
    [InlineData(
        "new TextDecoder('windows-1253', { fatal: true }).decode(new Uint8Array([0xaa]))",
        "TypeError: Failed to execute 'decode' on 'TextDecoder': The encoded data was not valid."
    )]
    public void What_is_no_text_is_refused(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open("");

        Assert.Equal(expected, page.Throws(source));
    }

    [Fact]
    public void A_blob_takes_bytes_as_they_are_and_gives_them_back()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            """
            const bytes = new Uint8Array([0, 200, 65]);
            const blob = new Blob([bytes.subarray(1), 'é', new Uint16Array([1]).buffer], { type: 'a/b' });
            bytes[1] = 7;
            blob.arrayBuffer().then((b) => console.log(b instanceof ArrayBuffer, new Uint8Array(b).join()));
            blob.bytes().then((b) => console.log(b.join()));
            const reader = new FileReader();
            reader.onload = () => console.log(new Uint8Array(reader.result).join());
            reader.readAsArrayBuffer(blob);
            """
        );
        page.Settle();

        Assert.Equal(["true 200,65,195,169,1,0", "200,65,195,169,1,0", "200,65,195,169,1,0"], page.Log);
    }
}
