namespace Darkraise.Documents.FictionBook;

/// <summary>The limits of a FictionBook that is read.</summary>
/// <param name="MaxBytes">The size of the book, which in an archive is that of the file in it.</param>
public sealed record FictionBookOptions(long MaxBytes = 256L * 1024 * 1024);
