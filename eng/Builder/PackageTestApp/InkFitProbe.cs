// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Windows.Ink;
using System.Windows.Input;

namespace PackageTestApp;

internal static class InkFitProbe
{
    internal static void Validate()
    {
        ValidateArc(16);
        ValidateArc(16, 59);
        ValidateArc(3, 29, 39, 59);
        ValidateUnevenTriplet(false);
        ValidateUnevenTriplet(true);
        ValidateParabola();
        ValidateParabolaGuardBoundary();
        ValidateCuspTriplet();
    }

    private static void ValidateArc(double width, params int[] closeSamples)
    {
        const double radius = 450;
        var input = new StylusPointCollection();
        for (int i = 0; i <= 72; ++i)
        {
            double angle = -Math.PI / 3 - i * Math.PI / 54;
            AddPoint(angle);
            if (Array.IndexOf(closeSamples, i) >= 0)
            {
                // Both samples are on the arc, just 0.25 DIPs apart. A missing
                // predecessor used to pull this part of the curve over 40 DIPs inward.
                AddPoint(angle - 0.25 / radius);
            }
        }

        var stroke = new Stroke(input, new DrawingAttributes
        {
            FitToCurve = true, Width = width, Height = width, IgnorePressure = true
        });
        var fitted = stroke.GetBezierStylusPoints();
        if (fitted.Count < 3 || !SamePosition(fitted[0], input[0])
            || !SamePosition(fitted[fitted.Count - 1], input[input.Count - 1]))
            throw new InvalidOperationException("Ink fitting lost the arc or moved an endpoint.");

        double peak = 0;
        foreach (StylusPoint point in fitted)
        {
            double dx = point.X - 750;
            double dy = point.Y - 570;
            double error = Math.Abs(Math.Sqrt(dx * dx + dy * dy) - radius);
            peak = Math.Max(peak, error);
        }
        if (!double.IsFinite(peak) || peak > 3)
        {
            throw new InvalidOperationException(
                $"Unexpected ink radius error {peak} DIP (close samples: {closeSamples.Length}).");
        }

        void AddPoint(double angle) => input.Add(new StylusPoint(
            750 + radius * Math.Cos(angle), 570 + radius * Math.Sin(angle)));
    }

    private static void ValidateUnevenTriplet(bool reverse)
    {
        var a = new StylusPoint(0, 0);
        var p = new StylusPoint(50, 0);
        var c = new StylusPoint(50, 1);
        var input = new StylusPointCollection { reverse ? c : a, p, reverse ? a : c };
        var stroke = new Stroke(input, new DrawingAttributes
        {
            FitToCurve = true, Width = 3, Height = 3, IgnorePressure = true
        });
        bool keptCorner = false;
        foreach (StylusPoint point in stroke.GetBezierStylusPoints())
        {
            if (!double.IsFinite(point.X) || !double.IsFinite(point.Y)
                || point.X < -Tolerance || point.X > 50 + Tolerance
                || point.Y < -Tolerance || point.Y > 1 + Tolerance)
            {
                throw new InvalidOperationException($"Ink triplet overshoot (reverse: {reverse}).");
            }
            keptCorner |= SamePosition(point, p);
        }
        if (!keptCorner)
            throw new InvalidOperationException($"Ink lost the corner (reverse: {reverse}).");
    }

    private static void ValidateParabola()
    {
        foreach (double t in new double[] { 0.1, 0.5 })
        {
            const double chord = 100;
            var input = new StylusPointCollection
            {
                new StylusPoint(0, 0),
                new StylusPoint(chord * t, 0),
                new StylusPoint(chord * t, chord * (1 - t))
            };
            double minDistance2 = double.MaxValue;
            foreach (StylusPoint point in Fit(input))
            {
                double dx = point.X - chord * t;
                double dy = point.Y;
                minDistance2 = Math.Min(minDistance2, dx * dx + dy * dy);
            }
            if (minDistance2 > MiddleSampleTolerance * MiddleSampleTolerance)
            {
                throw new InvalidOperationException(
                    $"Ink parabola missed the middle sample by {Math.Sqrt(minDistance2)} DIP (t = {t}).");
            }
        }
    }

    private static void ValidateParabolaGuardBoundary()
    {
        const double chord = 100;
        var steep = new StylusPointCollection
        {
            new StylusPoint(0, 0),
            new StylusPoint(chord * 0.09, 0),
            new StylusPoint(chord * 0.09, chord * (1 - 0.09))
        };
        var fittedSteep = Fit(steep);
        if (fittedSteep.Count != 3 || !SamePosition(fittedSteep[1], steep[1]))
            throw new InvalidOperationException("Ink steep triplet did not fall back to two segments.");

        var gentle = new StylusPointCollection
        {
            new StylusPoint(0, 0),
            new StylusPoint(chord * 0.11, 0),
            new StylusPoint(chord * 0.11, chord * (1 - 0.11))
        };
        if (Fit(gentle).Count <= 3)
            throw new InvalidOperationException("Ink gentle triplet collapsed to straight segments.");
    }

    private static void ValidateCuspTriplet()
    {
        double height = 50 * Math.Sqrt(3);
        var input = new StylusPointCollection
        {
            new StylusPoint(0, 0),
            new StylusPoint(100, 0),
            new StylusPoint(150, height),
            new StylusPoint(50, height),
            new StylusPoint(-50, height),
            new StylusPoint(-150, height)
        };
        bool passesMiddle = false;
        foreach (StylusPoint point in Fit(input))
        {
            double dx = point.X - 100;
            if (dx * dx + point.Y * point.Y <= MiddleSampleTolerance * MiddleSampleTolerance)
            {
                passesMiddle = true;
                break;
            }
        }
        if (!passesMiddle)
            throw new InvalidOperationException("Ink cusp-bounded triplet missed the middle sample.");
    }

    private static StylusPointCollection Fit(StylusPointCollection input) =>
        new Stroke(input, new DrawingAttributes
        {
            FitToCurve = true, Width = 3, Height = 3, IgnorePressure = true
        }).GetBezierStylusPoints();

    private const double Tolerance = 1e-6;
    private const double MiddleSampleTolerance = 0.01;

    private static bool SamePosition(StylusPoint a, StylusPoint b) =>
        Math.Abs(a.X - b.X) <= Tolerance && Math.Abs(a.Y - b.Y) <= Tolerance;
}
