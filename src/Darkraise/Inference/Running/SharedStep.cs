namespace Darkraise.Inference.Running;

/// <summary>A step of a model that several texts share, in which a text whose numbers are not finite fails alone.</summary>
internal static class SharedStep
{
    /// <summary>
    /// Runs the texts together. A model does not say whose numbers were not finite, so each half of them runs again on its own
    /// then, until only the texts are left that have such numbers.
    /// </summary>
    /// <param name="texts">The texts, at least one.</param>
    /// <param name="run">Runs some of them. When it throws that exception, they have to be as before.</param>
    /// <param name="fail">Ends a text that fails alone.</param>
    internal static void Run<T>(List<T> texts, Action<List<T>> run, Action<T, NotFiniteNumberException> fail)
    {
        try
        {
            run(texts);
        }
        catch (NotFiniteNumberException e)
        {
            if (texts.Count == 1)
            {
                fail(texts[0], e);
                return;
            }

            int half = texts.Count / 2;
            Run(texts.GetRange(0, half), run, fail);
            Run(texts.GetRange(half, texts.Count - half), run, fail);
        }
    }
}
