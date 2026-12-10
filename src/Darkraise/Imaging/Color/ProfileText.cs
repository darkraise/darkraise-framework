namespace Darkraise.Imaging.Color;

internal static class ProfileText
{
    // A profile's description is the file's own text: a line break or an escape sequence in it would forge lines in a
    // log, a warning list or a terminal once it is put into a message.
    public static string Printable(string text)
    {
        if (!text.Any(char.IsControl))
        {
            return text;
        }
        char[] chars = text.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (char.IsControl(chars[i]))
            {
                chars[i] = '?';
            }
        }
        return new string(chars);
    }
}
