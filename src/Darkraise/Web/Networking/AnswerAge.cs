namespace Darkraise.Web.Networking;

/// <summary>How old an answer is and how long it is fresh (RFC 9111 §4.2).</summary>
/// <param name="Received">When it was there.</param>
/// <param name="Initial">Its age then.</param>
/// <param name="Lifetime">How long after the server made it it is fresh; zero when it never is.</param>
/// <param name="IsImmutable">Whether it does not change while it is fresh.</param>
internal readonly record struct AnswerAge(DateTimeOffset Received, TimeSpan Initial, TimeSpan Lifetime, bool IsImmutable)
{
    private static readonly TimeSpan MaxGuess = TimeSpan.FromDays(7);

    /// <summary>Reads the age and the lifetime.</summary>
    /// <param name="control">The answer's <c>Cache-Control</c>.</param>
    /// <param name="headers">The answer's headers.</param>
    /// <param name="mayGuess">Whether a lifetime may be guessed from the time since the last change (§4.2.2).</param>
    /// <param name="asked">When the request was sent.</param>
    /// <param name="received">When the answer's headers were there.</param>
    /// <returns>Both.</returns>
    public static AnswerAge Of(
        CacheControl control,
        IReadOnlyList<NetworkHeader> headers,
        bool mayGuess,
        DateTimeOffset asked,
        DateTimeOffset received
    )
    {
        DateTimeOffset made = DateOf(Value(headers, "Date")) ?? received;
        TimeSpan apparent = Longer(received - made, TimeSpan.Zero);
        TimeSpan told = CacheControl.Seconds(Value(headers, "Age")) ?? TimeSpan.Zero;
        TimeSpan lifetime =
            control.NoCache ? TimeSpan.Zero
            : control.MaxAge is { } maxAge ? maxAge
            : Value(headers, "Expires") is { } expires ? Longer((DateOf(expires) ?? made) - made, TimeSpan.Zero)
            : mayGuess && DateOf(Value(headers, "Last-Modified")) is { } changed && changed < made
                ? TimeSpan.FromTicks(Math.Min((made - changed).Ticks / 10, MaxGuess.Ticks))
            : TimeSpan.Zero;
        return new AnswerAge(
            received,
            Longer(apparent, told + Longer(received - asked, TimeSpan.Zero)),
            lifetime,
            control.Immutable
        );
    }

    /// <summary>Gets the age at a time.</summary>
    /// <param name="now">The time.</param>
    /// <returns>The age.</returns>
    public TimeSpan At(DateTimeOffset now) => Initial + Longer(now - Received, TimeSpan.Zero);

    /// <summary>Gets whether the answer is fresh at a time.</summary>
    /// <param name="now">The time.</param>
    /// <returns>Whether it is.</returns>
    public bool IsFresh(DateTimeOffset now) => Lifetime > At(now);

    /// <summary>Gets a header's first value.</summary>
    /// <param name="headers">The headers.</param>
    /// <param name="name">The name.</param>
    /// <returns>The value; null when there is none.</returns>
    public static string? Value(IReadOnlyList<NetworkHeader> headers, string name)
    {
        foreach (NetworkHeader header in headers)
            if (header.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                return header.Value;
        return null;
    }

    private static DateTimeOffset? DateOf(string? text) => text is null ? null : CookieDate.Parse(text);

    private static TimeSpan Longer(TimeSpan one, TimeSpan other) => one > other ? one : other;
}
