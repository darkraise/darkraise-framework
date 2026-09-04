namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class GraphGeometryTests
{
    /// <summary>The tolerance the geometry validator applies, published so a consumer that must
    /// place rectangles the validator will accept can ask the same question it will be asked.
    /// Touching counts, and so does a gap too small to be meant.</summary>
    [Theory]
    [InlineData(0f, 0f, true)] // identical
    [InlineData(10f, 0f, true)] // partial
    [InlineData(20f, 0f, true)] // flush: shares an edge exactly
    [InlineData(20.00005f, 0f, true)] // a gap under the tolerance
    [InlineData(20.5f, 0f, false)] // a real gap
    [InlineData(0f, 10.5f, false)] // clear on the other axis
    public void RectanglesOverlapCountsTouchingAndSubToleranceGaps(float dx, float dy, bool expected)
    {
        var left = new GraphRect(0f, 0f, 20f, 10f);
        var right = new GraphRect(dx, dy, 20f, 10f);

        Assert.Equal(expected, left.Overlaps(right));
        Assert.Equal(expected, right.Overlaps(left));
    }

    [Theory]
    [InlineData(0, 0, 10000, 0, 100, -10, 100, 20, true)]
    [InlineData(0, 0, 10000, 0, 100, 1, 100, 20, false)]
    public void LongSegmentUsesExactRectangleIntersection(
        float ax,
        float ay,
        float bx,
        float by,
        float rx,
        float ry,
        float rw,
        float rh,
        bool expected
    )
    {
        // Mutation caught: replacing slab clipping with sampled points skips the 20-unit obstacle.
        Assert.Equal(expected, GraphGeometry.SegmentIntersectsRect(new(ax, ay), new(bx, by), new(rx, ry, rw, rh)));
    }

    [Fact]
    public void TinyFarParallelSegmentsDoNotShareAnEndpoint()
    {
        Assert.Equal(
            SegmentIntersectionKind.None,
            GraphGeometry.IntersectSegments(new(0f, 0f), new(0f, 1e-6f), new(100f, 0f), new(100f, 1e-6f))
        );
    }

    [Fact]
    public void DegenerateAndNondegenerateSegmentsHaveExplicitContactKinds()
    {
        Assert.Equal(
            SegmentIntersectionKind.SharedEndpoint,
            GraphGeometry.IntersectSegments(new(2f, 3f), new(2f, 3f), new(2f, 3f), new(2f, 3f))
        );
        Assert.Equal(
            SegmentIntersectionKind.None,
            GraphGeometry.IntersectSegments(new(2f, 3f), new(2f, 3f), new(20f, 30f), new(20f, 30f))
        );
        Assert.Equal(
            SegmentIntersectionKind.SharedEndpoint,
            GraphGeometry.IntersectSegments(new(0f, 0f), new(0f, 0f), new(0f, 0f), new(10f, 0f))
        );
        Assert.Equal(
            SegmentIntersectionKind.EndpointOnInterior,
            GraphGeometry.IntersectSegments(new(5f, 0f), new(5f, 0f), new(0f, 0f), new(10f, 0f))
        );
        Assert.Equal(
            SegmentIntersectionKind.None,
            GraphGeometry.IntersectSegments(new(5f, 1f), new(5f, 1f), new(0f, 0f), new(10f, 0f))
        );
    }

    [Fact]
    public void SegmentClassificationRetainsEveryNondegenerateContactKind()
    {
        Assert.Equal(
            SegmentIntersectionKind.SharedEndpoint,
            GraphGeometry.IntersectSegments(new(0f, 0f), new(10f, 0f), new(10f, 0f), new(10f, 10f))
        );
        Assert.Equal(
            SegmentIntersectionKind.CollinearOverlap,
            GraphGeometry.IntersectSegments(new(0f, 0f), new(1e8f, 0f), new(5e7f, 0.00005f), new(1.5e8f, 0.00005f))
        );
        Assert.Equal(
            SegmentIntersectionKind.EndpointOnInterior,
            GraphGeometry.IntersectSegments(new(0f, 0f), new(10f, 0f), new(5f, 0f), new(5f, 10f))
        );
        Assert.Equal(
            SegmentIntersectionKind.Proper,
            GraphGeometry.IntersectSegments(new(0f, 0f), new(10f, 10f), new(0f, 10f), new(10f, 0f))
        );
        Assert.Equal(
            SegmentIntersectionKind.CollinearOverlap,
            GraphGeometry.IntersectSegments(new(0f, 0f), new(10f, 0f), new(5f, 0f), new(15f, 0f))
        );
    }

    [Fact]
    public void EpsilonDegenerateContactIsStableWhenTheSegmentIsReversed()
    {
        var a = new GraphPoint(86900.3203125f, 341.6966247558594f);
        var b = new GraphPoint(86900.3203125f, 341.6965637207031f);
        var c = new GraphPoint(86900.3203125f, 341.6965026855469f);
        var d = new GraphPoint(86757.1328125f, 294.7254638671875f);

        Assert.Equal(SegmentIntersectionKind.SharedEndpoint, GraphGeometry.IntersectSegments(a, b, c, d));
        Assert.Equal(GraphGeometry.IntersectSegments(a, b, c, d), GraphGeometry.IntersectSegments(b, a, c, d));
    }

    [Fact]
    public void ActualSharedEndpointPrecedesDegenerateMidpointClassification()
    {
        var a = new GraphPoint(0.000099f, 0f);
        var b = new GraphPoint(0.000198f, 0f);
        var c = new GraphPoint(0f, 0f);
        var d = new GraphPoint(-1f, 0f);

        Assert.Equal(SegmentIntersectionKind.SharedEndpoint, GraphGeometry.IntersectSegments(a, b, c, d));
        AssertAllPermutationsEqual("degenerate-shared-precedence", a, b, c, d);
    }

    [Fact]
    public void SeededNondegenerateSegmentPairsAreSwapSymmetric()
    {
        var random = new Random(0x51A7);
        for (int index = 0; index < 4096; index++)
        {
            const float scale = 0.00001f;
            float translateX = index % 3 == 0 ? 87000f : 0f;
            float translateY = index % 7 == 0 ? 340f : 0f;
            GraphPoint a = new(translateX + (random.Next(-8, 9) * scale), translateY + (random.Next(-8, 9) * scale));
            GraphPoint b = new(a.X + (random.Next(11, 33) * scale), a.Y + (random.Next(-30, 31) * scale));
            GraphPoint c = new(translateX + (random.Next(-8, 25) * scale), translateY + (random.Next(-8, 25) * scale));
            GraphPoint d = new(c.X + (random.Next(-30, 31) * scale), c.Y + (random.Next(11, 33) * scale));
            if (IsEpsilonDegenerate(a, b) || IsEpsilonDegenerate(c, d))
                continue;

            SegmentIntersectionKind expected = GraphGeometry.IntersectSegments(a, b, c, d);
            SegmentIntersectionKind actual = GraphGeometry.IntersectSegments(c, d, a, b);
            Assert.True(
                expected == actual,
                $"seeded swap {index}: expected {expected}, actual {actual}; "
                    + $"A={Format(a)}, B={Format(b)}, C={Format(c)}, D={Format(d)}"
            );
        }
    }

    [Fact]
    public void NondegenerateNearCollinearClassificationIsStableWhenThePairIsSwapped()
    {
        var a = new GraphPoint(-0.00004f, 340.00006f);
        var b = new GraphPoint(0.00026f, 340.00027f);
        var c = new GraphPoint(0.00012f, 340.0002f);
        var d = new GraphPoint(0.00036f, 340.00046f);

        Assert.Equal(SegmentIntersectionKind.CollinearOverlap, GraphGeometry.IntersectSegments(a, b, c, d));
        Assert.Equal(GraphGeometry.IntersectSegments(a, b, c, d), GraphGeometry.IntersectSegments(c, d, a, b));
    }

    [Fact]
    public void SegmentClassificationIsInvariantAcrossAllEightPermutations()
    {
        var cases = new List<(string Name, GraphPoint A, GraphPoint B, GraphPoint C, GraphPoint D)>
        {
            ("none", new(0f, 0f), new(1f, 0f), new(0f, 2f), new(1f, 2f)),
            ("shared", new(0f, 0f), new(10f, 0f), new(10f, 0f), new(10f, 10f)),
            ("endpoint-interior", new(0f, 0f), new(10f, 0f), new(5f, 0f), new(5f, 10f)),
            ("proper", new(0f, 0f), new(10f, 10f), new(0f, 10f), new(10f, 0f)),
            ("overlap", new(0f, 0f), new(10f, 0f), new(5f, 0f), new(15f, 0f)),
            (
                "epsilon-degenerate",
                new(86900.3203125f, 341.6966247558594f),
                new(86900.3203125f, 341.6965637207031f),
                new(86900.3203125f, 341.6965026855469f),
                new(86757.1328125f, 294.7254638671875f)
            ),
            ("near-collinear", new(0f, 0f), new(1e8f, 0f), new(5e7f, 0.00005f), new(1.5e8f, 0.00005f)),
            ("translated-small", new(1e7f, -1e7f), new(1e7f + 2f, -1e7f + 2f), new(1e7f, -1e7f + 2f), new(1e7f + 2f, -1e7f)),
        };

        var random = new Random(0x5E6D3);
        for (int index = 0; index < 4096; index++)
        {
            float scale =
                index
                % 4 switch
                {
                    0 => 0.00001f,
                    1 => 0.01f,
                    2 => 10f,
                    _ => 1e7f,
                };
            float translateX = index % 3 == 0 ? 87000f : 0f;
            float translateY = index % 5 == 0 ? -340f : 0f;
            GraphPoint Next() => new(translateX + (random.Next(-32, 33) * scale), translateY + (random.Next(-32, 33) * scale));
            cases.Add(($"seeded-{index}", Next(), Next(), Next(), Next()));
        }

        foreach (var value in cases)
            AssertAllPermutationsEqual(value.Name, value.A, value.B, value.C, value.D);
    }

    [Fact]
    public void HighDynamicReviewerCaseMatchesExactOracleAcrossAllPermutations()
    {
        var a = new GraphPoint(-4.658645e19f, -2.2188678e18f);
        var b = new GraphPoint(1.3382001e-17f, 8.893825e-07f);
        var c = new GraphPoint(-0.0013328197f, -1.1773816f);
        var d = new GraphPoint(3.4596663e-08f, -1.996148e19f);
        SegmentIntersectionKind expected = ExactSegmentOracle.IntersectSegments(a, b, c, d);

        AssertAllPermutationsEqual("reviewer-high-dynamic", expected, a, b, c, d);
    }

    // Production mutation caught: directly rounding the exact dyadic contact to binary32 collapses
    // this Proper crossing onto endpoint a at the 32768 ULP boundary.
    [Fact]
    public void ProperContactSelectsOneRepresentableInteriorPointAcrossAllPermutationsMutation()
    {
        var a = new GraphPoint(32768f, 32768f);
        var b = new GraphPoint(32772f, 32768f);
        var c = new GraphPoint(32768f, 32767.99609375f);
        var d = new GraphPoint(32768.00390625f, 32768.00390625f);
        var expected = new GraphPoint(32768.00390625f, 32768f);
        (GraphPoint A, GraphPoint B, GraphPoint C, GraphPoint D)[] permutations =
        [
            (a, b, c, d),
            (b, a, c, d),
            (a, b, d, c),
            (b, a, d, c),
            (c, d, a, b),
            (d, c, a, b),
            (c, d, b, a),
            (d, c, b, a),
        ];

        foreach (var permutation in permutations)
        {
            SegmentIntersectionKind kind = GraphGeometry.IntersectSegments(
                permutation.A,
                permutation.B,
                permutation.C,
                permutation.D
            );
            GraphPoint contact = GraphGeometry.ContactPoint(permutation.A, permutation.B, permutation.C, permutation.D, kind);

            Assert.Equal(SegmentIntersectionKind.Proper, kind);
            Assert.Equal(expected, contact);
            Assert.DoesNotContain(contact, new[] { a, b, c, d });
            Assert.True(HasStrictlyInteriorProjection(contact, a, b));
            Assert.True(HasStrictlyInteriorProjection(contact, c, d));
        }
    }

    // Production mutation caught: returning the rounded exact point when no binary32 point has a
    // strictly interior projection on both segments can publish one of the crossing's endpoints.
    [Fact]
    public void ProperContactSelectsNonEndpointRepresentativeWhenStrictBinary32InteriorIsImpossibleMutation()
    {
        var a = new GraphPoint(Float(1191182339), Float(1191182340));
        var b = new GraphPoint(Float(1191182332), Float(1191182332));
        var c = new GraphPoint(Float(1191182337), Float(1191182337));
        var d = new GraphPoint(Float(1191182337), Float(1191182338));
        var expected = new GraphPoint(Float(1191182336), Float(1191182338));
        (GraphPoint A, GraphPoint B, GraphPoint C, GraphPoint D)[] permutations =
        [
            (a, b, c, d),
            (b, a, c, d),
            (a, b, d, c),
            (b, a, d, c),
            (c, d, a, b),
            (d, c, a, b),
            (c, d, b, a),
            (d, c, b, a),
        ];

        Assert.Equal(32768.01171875f, a.X);
        Assert.Equal(32768.015625f, a.Y);
        Assert.Equal(32767.9921875f, b.X);
        Assert.Equal(32767.9921875f, b.Y);
        Assert.Equal(32768.00390625f, c.X);
        Assert.Equal(32768.00390625f, c.Y);
        Assert.Equal(32768.00390625f, d.X);
        Assert.Equal(32768.0078125f, d.Y);
        Assert.Equal(d.Y, MathF.BitIncrement(c.Y));

        foreach (var permutation in permutations)
        {
            SegmentIntersectionKind kind = GraphGeometry.IntersectSegments(
                permutation.A,
                permutation.B,
                permutation.C,
                permutation.D
            );
            GraphPoint contact = GraphGeometry.ContactPoint(permutation.A, permutation.B, permutation.C, permutation.D, kind);

            Assert.Equal(SegmentIntersectionKind.Proper, kind);
            Assert.Equal(expected, contact);
            Assert.DoesNotContain(contact, new[] { a, b, c, d });
            Assert.False(HasStrictlyInteriorProjection(contact, c, d));
        }

        static float Float(int bits) => BitConverter.Int32BitsToSingle(bits);
    }

    // Production mutation caught: using the rounded GraphPoint as contact identity collapses two
    // exact Proper contacts that land on the same binary32 display representative.
    [Fact]
    public void ExactContactIdentityDistinguishesRoundedCollisionAcrossAllPermutationsMutation()
    {
        GraphPoint x0y0 = new(Float(1199570954), Float(1199570954));
        float unit = MathF.BitIncrement(x0y0.X) - x0y0.X;
        var a = new GraphPoint(x0y0.X - (3f * unit), x0y0.Y);
        var b = new GraphPoint(x0y0.X + unit, x0y0.Y + unit);
        var e = new GraphPoint(x0y0.X - (2f * unit), x0y0.Y);
        var c = x0y0;
        var d = new GraphPoint(x0y0.X, x0y0.Y + unit);

        GraphContact first = GraphGeometry.Contact(a, b, c, d, SegmentIntersectionKind.Proper);
        GraphContact second = GraphGeometry.Contact(b, e, c, d, SegmentIntersectionKind.Proper);

        Assert.Equal(new GraphPoint(Float(1199570953), Float(1199570955)), first.At);
        Assert.Equal(first.At, second.At);
        Assert.NotEqual(first.Identity, second.Identity);
        Assert.Equal(first.Identity, GraphGeometry.Contact(b, a, c, d, SegmentIntersectionKind.Proper).Identity);
        Assert.Equal(first.Identity, GraphGeometry.Contact(a, b, d, c, SegmentIntersectionKind.Proper).Identity);
        Assert.Equal(first.Identity, GraphGeometry.Contact(c, d, a, b, SegmentIntersectionKind.Proper).Identity);
        Assert.Equal(second.Identity, GraphGeometry.Contact(e, b, d, c, SegmentIntersectionKind.Proper).Identity);
        Assert.Equal(second.Identity, GraphGeometry.Contact(c, d, b, e, SegmentIntersectionKind.Proper).Identity);
        Assert.Equal(
            2,
            new HashSet<ExactContactIdentity>
            {
                first.Identity,
                second.Identity,
                GraphGeometry.Contact(b, a, d, c, SegmentIntersectionKind.Proper).Identity,
                GraphGeometry.Contact(e, b, c, d, SegmentIntersectionKind.Proper).Identity,
            }.Count
        );

        static float Float(int bits) => BitConverter.Int32BitsToSingle(bits);
    }

    [Fact]
    public void HighDynamicFiniteFuzzMatchesIndependentExactOracle()
    {
        var cases = new List<(string Name, GraphPoint A, GraphPoint B, GraphPoint C, GraphPoint D)>
        {
            ("max-finite", new(float.MaxValue, 0f), new(-float.MaxValue, 0f), new(0f, -float.MaxValue), new(0f, float.MaxValue)),
            ("subnormal-and-signed-zero", new(float.Epsilon, -0f), new(1f, 1f), new(-0f, 1f), new(1f, 0f)),
            (
                "large-translation",
                new(1e20f, -1e20f),
                new(1e20f + 1e14f, -1e20f + 1e14f),
                new(1e20f, -1e20f + 1e14f),
                new(1e20f + 1e14f, -1e20f)
            ),
            ("mixed-exponents", new(-1e-30f, 1e30f), new(1e25f, -1e-25f), new(-1e20f, -1e20f), new(1e-20f, 1e-20f)),
        };
        var random = new Random(0x4D7A91);
        for (int attempts = 0; cases.Count < 2052 && attempts < 20_000; attempts++)
        {
            var a = new GraphPoint(NextWideFloat(random), NextWideFloat(random));
            var b = new GraphPoint(NextWideFloat(random), NextWideFloat(random));
            var c = new GraphPoint(NextWideFloat(random), NextWideFloat(random));
            var d = new GraphPoint(NextWideFloat(random), NextWideFloat(random));
            if (!ExactSegmentOracle.IsNondegenerate(a, b) || !ExactSegmentOracle.IsNondegenerate(c, d))
                continue;
            cases.Add(($"wide-{cases.Count}", a, b, c, d));
        }
        Assert.Equal(2052, cases.Count);

        foreach (var value in cases)
        {
            SegmentIntersectionKind expected = ExactSegmentOracle.IntersectSegments(value.A, value.B, value.C, value.D);
            AssertAllPermutationsEqual(value.Name, expected, value.A, value.B, value.C, value.D);
        }
    }

    [Fact]
    public void SegmentClassificationSeparatesSharedEndpointsCrossingsAndOverlap()
    {
        // Mutation caught: treating every touching pair as a proper crossing hides endpoint exemptions.
        Assert.Equal(
            SegmentIntersectionKind.SharedEndpoint,
            GraphGeometry.IntersectSegments(new(0, 0), new(10, 0), new(10, 0), new(10, 10))
        );
        Assert.Equal(
            SegmentIntersectionKind.Proper,
            GraphGeometry.IntersectSegments(new(0, 0), new(10, 10), new(0, 10), new(10, 0))
        );
        Assert.Equal(
            SegmentIntersectionKind.CollinearOverlap,
            GraphGeometry.IntersectSegments(new(0, 0), new(10, 0), new(5, 0), new(15, 0))
        );
    }

    [Fact]
    public void SegmentClassificationSeparatesEndpointOnInteriorFromSharedEndpoint()
    {
        // Mutation caught: classifying a T-junction as SharedEndpoint would allow forbidden interior contact.
        Assert.Equal(
            SegmentIntersectionKind.EndpointOnInterior,
            GraphGeometry.IntersectSegments(new(0, 0), new(10, 0), new(5, 0), new(5, 10))
        );
    }

    [Fact]
    public void RectangleTangencyCountsAsAnIntersection()
    {
        // Mutation caught: strict interior rectangle clipping lets clearance tangencies through.
        Assert.True(
            GraphGeometry.SegmentIntersectsRect(new GraphPoint(-5f, 0f), new GraphPoint(15f, 0f), new GraphRect(0f, 0f, 10f, 10f))
        );
    }

    [Fact]
    public void PolylineReportsAnyTouchingSegmentAgainstObstacle()
    {
        // Mutation caught: checking only the first polyline segment misses a later obstacle collision.
        Assert.True(
            GraphGeometry.PolylineIntersectsRect([new(0f, 20f), new(10f, 20f), new(10f, 5f)], new GraphRect(5f, 0f, 10f, 10f))
        );
    }

    [Fact]
    public void PolylineIntersectionsAreOrderedBySegmentOrdinal()
    {
        // Mutation caught: hash-backed candidate enumeration makes intersection reporting nondeterministic.
        var intersections = GraphGeometry.PolylineIntersections(
            [new(0f, 0f), new(10f, 0f), new(10f, 10f)],
            [new(5f, -5f), new(5f, 5f), new(15f, 5f)]
        );

        Assert.Equal([(0, 0, SegmentIntersectionKind.Proper), (1, 1, SegmentIntersectionKind.Proper)], intersections);
    }

    private static void AssertAllPermutationsEqual(string name, GraphPoint a, GraphPoint b, GraphPoint c, GraphPoint d)
    {
        SegmentIntersectionKind expected = GraphGeometry.IntersectSegments(a, b, c, d);
        AssertAllPermutationsEqual(name, expected, a, b, c, d);
    }

    private static void AssertAllPermutationsEqual(
        string name,
        SegmentIntersectionKind expected,
        GraphPoint a,
        GraphPoint b,
        GraphPoint c,
        GraphPoint d
    )
    {
        (GraphPoint A, GraphPoint B, GraphPoint C, GraphPoint D)[] permutations =
        [
            (a, b, c, d),
            (b, a, c, d),
            (a, b, d, c),
            (b, a, d, c),
            (c, d, a, b),
            (d, c, a, b),
            (c, d, b, a),
            (d, c, b, a),
        ];

        foreach (var permutation in permutations)
        {
            SegmentIntersectionKind actual = GraphGeometry.IntersectSegments(
                permutation.A,
                permutation.B,
                permutation.C,
                permutation.D
            );
            Assert.True(
                expected == actual,
                $"{name}: expected {expected}, actual {actual}; "
                    + $"A={Format(permutation.A)}, B={Format(permutation.B)}, "
                    + $"C={Format(permutation.C)}, D={Format(permutation.D)}"
            );
        }
    }

    private static string Format(GraphPoint point) => $"({point.X:R},{point.Y:R})";

    private static bool IsEpsilonDegenerate(GraphPoint a, GraphPoint b) =>
        MathF.Abs(a.X - b.X) <= GraphGeometry.Epsilon && MathF.Abs(a.Y - b.Y) <= GraphGeometry.Epsilon;

    private static bool HasStrictlyInteriorProjection(GraphPoint point, GraphPoint a, GraphPoint b)
    {
        double dx = (double)b.X - a.X;
        double dy = (double)b.Y - a.Y;
        double parameter = ((((double)point.X - a.X) * dx) + (((double)point.Y - a.Y) * dy)) / ((dx * dx) + (dy * dy));
        return parameter > 0d && parameter < 1d;
    }

    private static float NextWideFloat(Random random)
    {
        int sign = random.Next(2) << 31;
        int exponent = random.Next(255) << 23;
        int fraction = random.Next(1 << 23);
        return BitConverter.Int32BitsToSingle(sign | exponent | fraction);
    }
}
