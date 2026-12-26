using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using Utils.Reflection;

namespace Utils.Objects;

/// <summary>
/// Provides helper methods for inspecting numeric types and comparing loosely typed values.
/// </summary>
public static class NumberUtils
{
    /// <summary>
    /// Checks whether the given <paramref name="value"/> is recognized as a numeric type
    /// by verifying that its runtime type implements <see cref="INumber{TSelf}"/>.
    /// </summary>
    /// <param name="value">The object to test.</param>
    /// <returns>True if <paramref name="value"/> is numeric, otherwise false.</returns>
    public static bool IsNumeric([NotNullWhen(true)] object? value)
    {
        if (value is null) return false;
        Type t = value.GetType();

        // Use IsDefinedBy to check if t implements INumber<> at runtime.
        return IsNumeric(t);
    }

    /// <summary>
    /// Checks whether the given <c ref="Type"/> is recognized as a numeric type
    /// by verifying it implements <see cref="INumber{TSelf}"/>.
    /// </summary>
    /// <param name="t">Type to test.</param>
    /// <returns>True if <paramref name="t"/> is numeric, otherwise false.</returns>
    private static bool IsNumeric(Type t) => t.IsDefinedBy(typeof(INumber<>));

    /// <summary>
    /// Checks whether the given CLR <paramref name="type"/> is one of the native numeric primitives.
    /// This helper intentionally targets built-in numeric types and is distinct from
    /// generic math interface checks such as <see cref="INumber{TSelf}"/>.
    /// </summary>
    /// <param name="type">CLR type to test.</param>
    /// <returns><c>true</c> when the type is a native numeric primitive; otherwise <c>false</c>.</returns>
    public static bool IsNativeNumericType(Type type)
    {
        Type effectiveType = Nullable.GetUnderlyingType(type) ?? type;
        return effectiveType == typeof(byte)
            || effectiveType == typeof(sbyte)
            || effectiveType == typeof(short)
            || effectiveType == typeof(ushort)
            || effectiveType == typeof(int)
            || effectiveType == typeof(uint)
            || effectiveType == typeof(long)
            || effectiveType == typeof(ulong)
            || effectiveType == typeof(float)
            || effectiveType == typeof(double)
            || effectiveType == typeof(decimal);
    }

    /// <summary>
    /// Table of C#'s implicit (widening) numeric conversions (ECMA-334 §10.2.1), keyed by source type,
    /// extended with <see cref="decimal"/> as a source for <see cref="float"/>/<see cref="double"/> so
    /// that treating <c>decimal</c> as embeddable into a floating-point type (a deliberate choice of this
    /// library, even though C# itself only allows that conversion explicitly) stays centralized here
    /// rather than re-decided at each call site.
    /// </summary>
    private static readonly Dictionary<Type, Type[]> WideningNumericConversions = new()
    {
        [typeof(sbyte)] = [typeof(short), typeof(int), typeof(long), typeof(float), typeof(double), typeof(decimal)],
        [typeof(byte)] = [typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(decimal)],
        [typeof(short)] = [typeof(int), typeof(long), typeof(float), typeof(double), typeof(decimal)],
        [typeof(ushort)] = [typeof(int), typeof(uint), typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(decimal)],
        [typeof(int)] = [typeof(long), typeof(float), typeof(double), typeof(decimal)],
        [typeof(uint)] = [typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(decimal)],
        [typeof(long)] = [typeof(float), typeof(double), typeof(decimal)],
        [typeof(ulong)] = [typeof(float), typeof(double), typeof(decimal)],
        [typeof(float)] = [typeof(double)],
        [typeof(decimal)] = [typeof(float), typeof(double)],
    };

    /// <summary>
    /// Checks whether an implicit (widening) numeric conversion exists from <paramref name="from"/> to
    /// <paramref name="to"/>. Unlike checking <see cref="IsNativeNumericType(Type)"/> on both endpoints,
    /// this rejects conversions that reduce range or truncate, such as <see cref="double"/> to
    /// <see cref="float"/>, <see cref="double"/> to <see cref="int"/>, or <see cref="long"/> to
    /// <see cref="short"/>. It does not guarantee the conversion is lossless: some accepted entries —
    /// matching C#'s own implicit numeric conversions (e.g. <see cref="long"/> to <see cref="float"/>) as
    /// well as the deliberate <see cref="decimal"/>-to-floating-point extension noted on
    /// <see cref="WideningNumericConversions"/> — can still lose precision for values near the source
    /// type's upper range or significant-digit limit.
    /// </summary>
    /// <param name="from">Source CLR numeric type.</param>
    /// <param name="to">Destination CLR numeric type.</param>
    /// <returns><c>true</c> when the conversion is the identity or a recognized widening; otherwise <c>false</c>.</returns>
    public static bool IsWideningNumericConversion(Type from, Type to)
    {
        Type effectiveFrom = Nullable.GetUnderlyingType(from) ?? from;
        Type effectiveTo = Nullable.GetUnderlyingType(to) ?? to;

        if (effectiveFrom == effectiveTo) return true;

        return WideningNumericConversions.TryGetValue(effectiveFrom, out var targets) && Array.IndexOf(targets, effectiveTo) >= 0;
    }

    /// <summary>
    /// Checks whether the given CLR <paramref name="type"/> is one of the native integral primitives.
    /// This helper intentionally targets built-in integer types and is distinct from
    /// generic math interface checks such as <see cref="IBinaryInteger{TSelf}"/>.
    /// </summary>
    /// <param name="type">CLR type to test.</param>
    /// <returns><c>true</c> when the type is a native integral primitive; otherwise <c>false</c>.</returns>
    public static bool IsNativeIntegerType(Type type)
    {
        Type effectiveType = Nullable.GetUnderlyingType(type) ?? type;
        return effectiveType == typeof(byte)
            || effectiveType == typeof(sbyte)
            || effectiveType == typeof(short)
            || effectiveType == typeof(ushort)
            || effectiveType == typeof(int)
            || effectiveType == typeof(uint)
            || effectiveType == typeof(long)
            || effectiveType == typeof(ulong);
    }

    /// <summary>
    /// Checks whether the given <paramref name="value"/> is integral,
    /// i.e. it implements <see cref="IBinaryInteger{TSelf}"/>.
    /// </summary>
    /// <param name="value">The object to test.</param>
    /// <returns>True if <paramref name="value"/> is integral, otherwise false.</returns>
    public static bool IsIntegralType(object value)
    {
        if (value is null) return false;
        Type t = value.GetType();

        // IBinaryInteger<> is the .NET 7 interface for integral numeric types.
        return t.IsDefinedBy(typeof(IBinaryInteger<>));
    }

    /// <summary>
    /// Checks whether the given <paramref name="value"/> is a floating-point type,
    /// i.e. it implements <see cref="IFloatingPoint{TSelf}"/>.
    /// </summary>
    /// <param name="value">The object to test.</param>
    /// <returns>True if <paramref name="value"/> is floating-point, otherwise false.</returns>
    public static bool IsFloatingPointType(object value)
    {
        if (value is null) return false;
        Type t = value.GetType();

        // IFloatingPoint<> is the .NET 7 interface for float, double, decimal, etc.
        return t.IsDefinedBy(typeof(IFloatingPoint<>));
    }

    /// <summary>
    /// Compares two objects that are presumed to be numeric. If both are integral,
    /// uses integer-based comparison (by converting to long). Otherwise, falls back
    /// to decimal-based comparison to preserve as much precision as possible.
    /// </summary>
    /// <param name="left">The left numeric operand.</param>
    /// <param name="right">The right numeric operand.</param>
    /// <returns>
    /// A negative value if <paramref name="left"/> &lt; <paramref name="right"/>, 
    /// zero if they are equal, 
    /// a positive value if <paramref name="left"/> &gt; <paramref name="right"/>.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// Thrown if <paramref name="left"/> or <paramref name="right"/> is not numeric.
    /// </exception>
    public static int CompareNumeric(object left, object right)
    {
        if (!IsNumeric(left)) throw new ArgumentException($"Value '{left}' is not numeric.", nameof(left));
        if (!IsNumeric(right)) throw new ArgumentException($"Value '{right}' is not numeric.", nameof(right));

        // If both are integral, compare them as 64-bit signed integers
        if (IsIntegralType(left) && IsIntegralType(right))
        {
            try
            {
                long lVal = Convert.ToInt64(left, CultureInfo.InvariantCulture);
                long rVal = Convert.ToInt64(right, CultureInfo.InvariantCulture);
                return lVal.CompareTo(rVal);
            }
            catch
            {
                // If out of range (e.g. very large ulong), fallback to decimal below
            }
        }

        // Otherwise, or if integral conversion failed, do decimal-based comparison
        decimal dLeft = Convert.ToDecimal(left, CultureInfo.InvariantCulture);
        decimal dRight = Convert.ToDecimal(right, CultureInfo.InvariantCulture);
        return dLeft.CompareTo(dRight);
    }

    /// <summary>
    /// Tries to compare two objects as numeric values without throwing exceptions for invalid or overflow cases.
    /// If both are integral, compares them as 64-bit integers; otherwise attempts decimal-based comparison.
    /// </summary>
    /// <param name="left">The left numeric operand.</param>
    /// <param name="right">The right numeric operand.</param>
    /// <param name="result">
    /// Receives &lt; 0 if <paramref name="left"/> &lt; <paramref name="right"/>,
    /// 0 if they are equal, &gt; 0 if <paramref name="left"/> &gt; <paramref name="right"/>.
    /// </param>
    /// <returns>True if both operands were numeric and successfully compared; otherwise false.</returns>
    public static bool TryCompareNumeric(object left, object right, out int result)
    {
        result = 0;
        if (!IsNumeric(left) || !IsNumeric(right))
            return false;

        // If both are integral, attempt integer-based comparison first
        if (IsIntegralType(left) && IsIntegralType(right))
        {
            if (left is BigInteger || right is BigInteger)
            {
                BigInteger lVal = left is BigInteger ? (BigInteger)left : (BigInteger)Convert.ChangeType(left, typeof(BigInteger));
                BigInteger rVal = right is BigInteger ? (BigInteger)right : (BigInteger)Convert.ChangeType(right, typeof(BigInteger));
                return lVal.Equals(rVal);
            }
            try
            {
                long lVal = Convert.ToInt64(left, CultureInfo.InvariantCulture);
                long rVal = Convert.ToInt64(right, CultureInfo.InvariantCulture);
                return lVal.Equals(rVal);
            }
            catch
            {
                // Overflow or cast issue => fallback to decimal
            }
        }

        // Fallback: attempt decimal comparison
        try
        {
            decimal dLeft = Convert.ToDecimal(left, CultureInfo.InvariantCulture);
            decimal dRight = Convert.ToDecimal(right, CultureInfo.InvariantCulture);
            result = dLeft.CompareTo(dRight);
            return true;
        }
        catch
        {
            // If conversion to decimal also fails, we can't compare numerically
            return false;
        }
    }
}
