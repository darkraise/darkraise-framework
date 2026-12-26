namespace Darkraise.Tests.Imaging.Formats.Raw.LibRaw;

public class LaterWorkingMemoryTests
{
    public static TheoryData<string, string> Cases
    {
        get
        {
            var cases = new TheoryData<string, string>();
            foreach (string part in (string[])["libraw", "crx"])
            {
                // The reader refuses the levels of a camera of more bits in a stream of 8.
                foreach (
                    VendorCase item in VendorCase
                        .Load(part)
                        .Where(item => !item.Id.EndsWith("--one-plane", StringComparison.Ordinal))
                )
                    cases.Add(part, item.Id);
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void What_a_decoder_holds_beside_the_frame_counts_against_the_limit(string part, string id)
    {
        VendorCase item = Assert.Single(VendorCase.Load(part), item => item.Id == id);
        WorkingMemory.AssertCounted(
            item,
            item.Extension switch
            {
                ".cr3" => WaveletsAtOnce,
                ".orf" => requests => requests.Max(),
                _ when id.StartsWith("panasonic-dc-s5m2", StringComparison.Ordinal) => requests => requests.Max(),
                _ => null,
            }
        );
    }

    // The bands' table is given back first, and with steps the window they are read through; the steps of each tile and the
    // thread's buffer stay.
    private static long WaveletsAtOnce(IReadOnlyList<long> requests) => requests.Skip(requests.Count > 2 ? 2 : 1).Sum();
}
