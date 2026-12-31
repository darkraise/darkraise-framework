// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/page/cpdf_streamcontentparser.cpp, cpdf_allstates.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Pdf.Fonts;

namespace Darkraise.Pdf.Content;

/// <summary>What the operators of a content stream have set so far.</summary>
/// <remarks>A value, so that <c>q</c> keeps a copy of it.</remarks>
internal struct ContentState
{
    private float _scale;
    private Vector2 _line;
    private Vector2 _position;
    private Matrix3x2 _shown;

    /// <summary>The state a page or a form begins with.</summary>
    /// <param name="matrix">From the content's space to the space of what shows it.</param>
    internal ContentState(in Matrix3x2 matrix)
    {
        Transform = matrix;
        TextMatrix = Matrix3x2.Identity;
        _shown = Matrix3x2.Identity;
        Around = matrix;
        _scale = 1;
        Style = new TextStyle(null, 1, 0, 0, 0, 1);
    }

    /// <summary>How things are drawn; null when the content is read for its texts alone.</summary>
    internal DrawingState? Drawing { readonly get; set; }

    /// <summary>The matrix the content began with, in whose space patterns lie.</summary>
    internal Matrix3x2 Around { readonly get; private set; }

    internal TextStyle Style { readonly get; set; }

    internal Matrix3x2 Transform { readonly get; private set; }

    internal Matrix3x2 TextMatrix { readonly get; private set; }

    internal float Leading { readonly get; set; }

    internal float Rise { readonly get; set; }

    /// <summary>The state a form begins with, which takes how texts look but not where they are.</summary>
    internal readonly ContentState ForForm(in Matrix3x2 matrix) =>
        new(matrix)
        {
            Style = Style,
            _shown = _shown,
            Drawing = Drawing,
        };

    internal void Concatenate(in Matrix3x2 matrix)
    {
        Transform = matrix * Transform;
        Update();
    }

    internal void SetTextMatrix(in Matrix3x2 matrix)
    {
        TextMatrix = matrix;
        Update();
        _line = _position = Vector2.Zero;
    }

    internal void SetHorizontalScale(float scale)
    {
        _scale = scale;
        Update();
    }

    internal void MoveLine(Vector2 by) => _position = _line += by;

    /// <summary>Moves the next text along a line.</summary>
    internal void Move(float distance, bool isVertical) =>
        _position += isVertical ? new Vector2(0, distance) : new Vector2(distance * _scale, 0);

    /// <summary>From the space of a text that is shown now to the space of what shows the content.</summary>
    internal readonly Matrix3x2 GetShownMatrix()
    {
        Vector2 position = Vector2.Transform(
            Vector2.Transform(new Vector2(_position.X, _position.Y + Rise), TextMatrix),
            Transform
        );
        return _shown with { M31 = position.X, M32 = position.Y };
    }

    private void Update() => _shown = Matrix3x2.CreateScale(_scale, 1) * TextMatrix * Transform;
}
