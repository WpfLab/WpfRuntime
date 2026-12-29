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
        var input = new StylusPointCollection
        {
            new StylusPoint(0, 0),
            new StylusPoint(50, 0),
            new StylusPoint(50, 50)
        };
        var stroke = new Stroke(input, new DrawingAttributes
        {
            FitToCurve = true, Width = 3, Height = 3, IgnorePressure = true
        });
        bool passesMiddle = false;
        foreach (StylusPoint point in stroke.GetBezierStylusPoints())
        {
            double dx = point.X - 50;
            double dy = point.Y;
            if (dx * dx + dy * dy <= 0.25 * 0.25)
            {
                passesMiddle = true;
                break;
            }
        }
        if (!passesMiddle)
            throw new InvalidOperationException("Ink parabola missed the middle sample.");
    }

    private const double Tolerance = 1e-6;

    private static bool SamePosition(StylusPoint a, StylusPoint b) =>
        Math.Abs(a.X - b.X) <= Tolerance && Math.Abs(a.Y - b.Y) <= Tolerance;
}
