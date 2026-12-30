using System.Text;
using Darkraise.Archives;
using Darkraise.IO;

namespace Darkraise.AotTests.Modules;

internal static class ArchivesChecks
{
    // Written by 7-Zip 24.09.
    private const string SevenZip =
        "N3q8ryccAATJxdT4IQAAAAAAAABSAAAAAAAAAJXL3nDgACIAGV0AJBlJmG8WAoxsbnwgjJnUpUxzQsqF9bwAAAABBAYAAQkhAAcLAQABISEBAAwjAAgKATPOgsMAAAUBGQwAAAAAAAAAAAAAAAARDQBoAC4AdAB4AHQAAAAUCgEAqVEFxr2V3QEVBgEAIICkgQAA";

    internal static void Register(List<Check> checks) => checks.Add(new("Archives", "A 7z archive is unpacked", Unpack));

    private static void Unpack(CheckContext context)
    {
        using ArchiveFile archive = ArchiveFile.Open(ByteSource.FromMemory(Convert.FromBase64String(SevenZip)));
        string text = Encoding.UTF8.GetString(archive.ReadEntry(archive.Entries[0]));
        context.Require(text == "Hello, seven zip. Hello, seven zip.", $"the text is '{text}'");
    }
}
