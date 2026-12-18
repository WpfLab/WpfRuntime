// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

global using ArgumentRange = MS.Internal.PresentationFramework.ArgumentRange;

using System;
using System.Runtime.CompilerServices;
using System.Windows;

namespace MS.Internal.PresentationFramework;

internal static class ArgumentRange
{
    internal static void ThrowIfNegative(int value, [CallerArgumentExpression(nameof(value))] string paramName = null)
    {
        if (value < 0)
        {
            throw new ArgumentOutOfRangeException(paramName, value, SR.Format(SR.NegativeValue, paramName));
        }
    }

    internal static void ThrowIfNegative(long value, [CallerArgumentExpression(nameof(value))] string paramName = null)
    {
        if (value < 0)
        {
            throw new ArgumentOutOfRangeException(paramName, value, SR.Format(SR.NegativeValue, paramName));
        }
    }

    internal static void ThrowIfNegative(double value, [CallerArgumentExpression(nameof(value))] string paramName = null)
    {
        if (double.IsNegative(value))
        {
            throw new ArgumentOutOfRangeException(paramName, value, SR.Format(SR.NegativeValue, paramName));
        }
    }

    internal static void ThrowIfNegativeOrZero(int value, [CallerArgumentExpression(nameof(value))] string paramName = null)
    {
        if (value <= 0)
        {
            throw new ArgumentOutOfRangeException(paramName, value, SR.Format(SR.ArgumentRangeGreaterThan, paramName, 0));
        }
    }

    internal static void ThrowIfGreaterThan(long value, long limit, [CallerArgumentExpression(nameof(value))] string paramName = null)
    {
        if (value > limit)
        {
            throw new ArgumentOutOfRangeException(paramName, value, SR.Format(SR.ArgumentRangeLessThanOrEqual, paramName, limit));
        }
    }

    internal static void ThrowIfGreaterThan(int value, int limit, [CallerArgumentExpression(nameof(value))] string paramName = null)
    {
        if (value > limit)
        {
            throw new ArgumentOutOfRangeException(paramName, value, SR.Format(SR.ArgumentRangeLessThanOrEqual, paramName, limit));
        }
    }

    internal static void ThrowIfGreaterThan(double value, double limit, [CallerArgumentExpression(nameof(value))] string paramName = null)
    {
        if (value > limit)
        {
            throw new ArgumentOutOfRangeException(paramName, value, SR.Format(SR.ArgumentRangeLessThanOrEqual, paramName, limit));
        }
    }

    internal static void ThrowIfGreaterThanOrEqual(int value, int limit, [CallerArgumentExpression(nameof(value))] string paramName = null)
    {
        if (value >= limit)
        {
            throw new ArgumentOutOfRangeException(paramName, value, SR.Format(SR.ArgumentRangeLessThan, paramName, limit));
        }
    }

    internal static void ThrowIfLessThan(int value, int limit, [CallerArgumentExpression(nameof(value))] string paramName = null)
    {
        if (value < limit)
        {
            throw new ArgumentOutOfRangeException(paramName, value, SR.Format(SR.ArgumentRangeGreaterThanOrEqual, paramName, limit));
        }
    }

    internal static void ThrowIfLessThan(long value, long limit, [CallerArgumentExpression(nameof(value))] string paramName = null)
    {
        if (value < limit)
        {
            throw new ArgumentOutOfRangeException(paramName, value, SR.Format(SR.ArgumentRangeGreaterThanOrEqual, paramName, limit));
        }
    }

    internal static void ThrowIfLessThan(double value, double limit, [CallerArgumentExpression(nameof(value))] string paramName = null)
    {
        if (value < limit)
        {
            throw new ArgumentOutOfRangeException(paramName, value, SR.Format(SR.ArgumentRangeGreaterThanOrEqual, paramName, limit));
        }
    }

    internal static void ThrowIfLessThanOrEqual(double value, double limit, [CallerArgumentExpression(nameof(value))] string paramName = null)
    {
        if (value <= limit)
        {
            throw new ArgumentOutOfRangeException(paramName, value, SR.Format(SR.ArgumentRangeGreaterThan, paramName, limit));
        }
    }
}
