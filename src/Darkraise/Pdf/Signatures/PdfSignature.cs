using Darkraise.Imaging;
using Darkraise.Pdf.Forms;
using Darkraise.Pdf.Navigation;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Signatures;

/// <summary>A signature of a document, or its time stamp.</summary>
public sealed class PdfSignature
{
    private readonly PdfDocument _document;

    internal PdfSignature(PdfDocument document, PdfField field, FormNode node, PdfDictionary dictionary)
    {
        (_document, Field, Node, Dictionary) = (document, field, node, dictionary);
        PdfWork work = document.File.Structure;
        IsTimestamp = dictionary.GetName("SubFilter") == "ETSI.RFC3161" || dictionary.GetName("Type") == "DocTimeStamp";
        SignerName = Read("Name");
        Reason = Read("Reason");
        Location = Read("Location");
        ContactInfo = Read("ContactInfo");
        Time = PdfDate.Read(dictionary["M"], work);
        PdfArray uses = dictionary.GetArray("Reference") ?? PdfArray.Empty;
        work.Charge(uses.Count);
        for (int i = 0; i < uses.Count && Certification is null; i++)
        {
            if (uses.GetDictionary(i) is { } use && use.GetName("TransformMethod") == "DocMDP")
                Certification = (PdfCertification)
                    Math.Clamp((use.GetDictionary("TransformParams")?["P"] as PdfNumber)?.ToInt32() ?? 2, 1, 3);
        }

        string? Read(string key) => dictionary[key] is PdfString text ? TextString.Read(text.Bytes, work) : null;
    }

    /// <summary>The field that has it.</summary>
    public PdfField Field { get; }

    /// <summary>Whether it is no person's, but says that the document was there at a time.</summary>
    public bool IsTimestamp { get; }

    /// <summary>The name that is written beside it, which nobody checked; null when there is none.</summary>
    public string? SignerName { get; }

    /// <summary>Why it was signed; null when that is not said.</summary>
    public string? Reason { get; }

    /// <summary>Where it was signed; null when that is not said.</summary>
    public string? Location { get; }

    /// <summary>How to reach the signer; null when that is not said.</summary>
    public string? ContactInfo { get; }

    /// <summary>When the signer says to have signed; null when that is not said.</summary>
    public DateTimeOffset? Time { get; }

    /// <summary>What it allows to be changed; null when it does not say.</summary>
    public PdfCertification? Certification { get; }

    /// <summary>The object of the field that has it, which has several when a file uses a name twice.</summary>
    internal FormNode Node { get; }

    internal PdfDictionary Dictionary { get; }

    /// <summary>Checks the signature. Nothing is asked of the network unless <paramref name="check"/> says so.</summary>
    /// <param name="check">Who is trusted, and when.</param>
    /// <param name="cancellationToken">Stops the check.</param>
    /// <returns>What was found. A damaged signature is a part of it, and no failure.</returns>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="OperationCanceledException">The check was stopped.</exception>
    public PdfSignatureReport Check(PdfSignatureCheck? check = null, CancellationToken cancellationToken = default)
    {
        using PdfFile.Stop stop = PdfFile.StopWith(cancellationToken);
        return new SignatureChecker(_document, this, check ?? new PdfSignatureCheck(), cancellationToken).Check();
    }

    internal static IReadOnlyList<PdfSignature> Read(PdfDocument document, CancellationToken cancellationToken)
    {
        using PdfFile.Stop stop = PdfFile.StopWith(cancellationToken);
        var all = new List<PdfSignature>();
        foreach (PdfField field in document.GetForm(cancellationToken)?.Fields ?? [])
        {
            if (field.Kind != PdfFieldKind.Signature)
                continue;
            foreach (FormNode node in field.Nodes)
            {
                if (FormReader.Find(node.Dictionary, "V") is PdfDictionary signature && signature["Contents"] is PdfString)
                    all.Add(new PdfSignature(document, field, node, signature));
            }
        }

        return all.AsReadOnly();
    }
}
