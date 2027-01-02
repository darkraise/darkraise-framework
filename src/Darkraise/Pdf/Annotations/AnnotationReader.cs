using Darkraise.Pdf.Navigation;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Annotations;

/// <summary>Reads the notes of a page. Fields belong to the form, and the windows of notes to the notes.</summary>
internal static class AnnotationReader
{
    private const int NoteBytes = 512;

    internal static IReadOnlyList<PdfAnnotation> Read(PdfPage page, CancellationToken cancellationToken)
    {
        if (page.Dictionary.GetArray("Annots") is not { } notes)
            return [];
        PdfWork work = page.File.Structure;
        var all = new List<PdfAnnotation>();
        var known = new Dictionary<PdfDictionary, PdfAnnotation>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < notes.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            work.Charge(NoteBytes);
            if (
                notes.GetDictionary(i) is not { } note
                || note.GetName("Subtype") is null or "Widget" or "Popup"
                || known.ContainsKey(note)
            )
                continue;
            var annotation = new PdfAnnotation(page, note, work);
            if (annotation.Kind == PdfAnnotationKind.Link)
            {
                DestinationReader destinations = page.Document.GetDestinations(cancellationToken);
                (annotation.Destination, annotation.Address) = (destinations.Read(note), destinations.ReadUri(note));
            }

            known.Add(note, annotation);
            all.Add(annotation);
        }

        foreach (PdfAnnotation annotation in all)
        {
            if (
                annotation.Dictionary.GetDictionary("IRT") is { } first
                && known.TryGetValue(first, out PdfAnnotation? answered)
                && answered != annotation
            )
            {
                annotation.AnswerTo = answered;
                answered.Answers.Add(annotation);
            }
        }

        return all.AsReadOnly();
    }
}
