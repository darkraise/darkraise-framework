namespace Darkraise.Games.SpaceRanger.Readers;

/// <summary>
/// A simple line buffer for text parsing.
/// </summary>
public class LinesBuffer(string[] lines)
{
    private int _currentIndex;

    public string? Get()
    {
        if (_currentIndex >= lines.Length)
            return null;
        return lines[_currentIndex++];
    }

    public int Seek(int offset)
    {
        _currentIndex = Math.Clamp(_currentIndex + offset, 0, lines.Length);
        return _currentIndex;
    }
}
