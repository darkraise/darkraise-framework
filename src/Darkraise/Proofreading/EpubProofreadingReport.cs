namespace Darkraise.Proofreading;

/// <summary>An issue of a book.</summary>
/// <param name="Document">The path of the document in the book.</param>
/// <param name="Passage">The number of the passage in the document, from 0.</param>
/// <param name="Text">The whole passage, which is where <see cref="TextIssue.Start"/> counts.</param>
/// <param name="Issue">What is wrong.</param>
public sealed record EpubIssue(string Document, int Passage, string Text, TextIssue Issue);

/// <summary>What was found in a book.</summary>
/// <param name="Issues">The issues in the order of the book.</param>
/// <param name="PassageCount">The passages that were checked.</param>
/// <param name="Problems">What was not checked, and why, each in a sentence or two.</param>
public sealed record EpubProofreadingReport(IReadOnlyList<EpubIssue> Issues, int PassageCount, IReadOnlyList<string> Problems);
