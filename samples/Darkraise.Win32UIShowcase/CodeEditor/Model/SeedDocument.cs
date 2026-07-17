namespace Darkraise.Win32UIShowcase.CodeEditor.Model;

/// <summary>
/// One seeded editor document (spec §4). Dirty = <c>Code != Baseline</c>; a null
/// <see cref="Baseline"/> means the document boots clean (baseline equals the code).
/// </summary>
public sealed record SeedDocument(string FileName, string Code, string? Baseline);
