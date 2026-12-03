using System.Text;

namespace Darkraise.Testing.Generators.Emit;

internal static class Names
{
    public const string Registry = "DarkraiseTestRegistry";
    public const string Program = "DarkraiseTestProgram";

    public static string ClassType(string fullName) => "Class_" + Encode(fullName);

    public static string ClassHint(string fullName) => "DarkraiseTests." + Encode(fullName) + ".g.cs";

    // Hint names are compared without case, so N.B and N.b must differ in more than case: an upper-case letter becomes
    // _ and the letter, _ becomes __ and . becomes _0. Every _ written starts one of those pairs, so the encoding reads
    // back without knowing case: two full names never encode to strings that differ only in case. The result is a valid
    // identifier tail.
    private static string Encode(string fullName)
    {
        StringBuilder text = new(fullName.Length + 8);
        foreach (char c in fullName)
        {
            if (c == '_')
                text.Append("__");
            else if (c == '.')
                text.Append("_0");
            else if (char.IsUpper(c))
                text.Append('_').Append(c);
            else
                text.Append(c);
        }
        return text.ToString();
    }
}
