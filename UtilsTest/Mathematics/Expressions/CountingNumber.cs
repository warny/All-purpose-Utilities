using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// A user numeric type (it implements <see cref="INumber{TSelf}"/>, so the engine recognizes it as numeric) whose conversion to
/// <see cref="double"/> is observable user code: it counts its calls, returns a value that depends on their number and may throw
/// (mission FLATTEN-MULT-GROUPS, review R2). Only the conversion is meaningful; the arithmetic members are inert stubs.
/// </summary>
internal readonly struct CountingNumber : INumber<CountingNumber>, IConvertible
{
    /// <summary>The number of conversions of every instance on this thread.</summary>
    [ThreadStatic]
    public static int Conversions;

    /// <summary>Whether a conversion throws on this thread.</summary>
    [ThreadStatic]
    public static bool Throws;

    /// <summary>The wrapped value.</summary>
    private readonly double _value;

    /// <summary>Initializes a value.</summary>
    /// <param name="value">The value.</param>
    public CountingNumber(double value) => _value = value;

    /// <summary>The conversion: counted, dependent on the number of calls, throwing on demand.</summary>
    /// <returns>The value plus the number of earlier conversions.</returns>
    private double Convert()
    {
        int calls = Conversions++;
        if (Throws) throw new InvalidOperationException("conversion of a CountingNumber");
        return _value + calls;
    }

    /// <inheritdoc/>
    public double ToDouble(IFormatProvider? provider) => Convert();

    /// <inheritdoc/>
    public TypeCode GetTypeCode() => TypeCode.Object;

    /// <inheritdoc/>
    public bool ToBoolean(IFormatProvider? provider) => Convert() != 0;

    /// <inheritdoc/>
    public byte ToByte(IFormatProvider? provider) => (byte)Convert();

    /// <inheritdoc/>
    public char ToChar(IFormatProvider? provider) => (char)Convert();

    /// <inheritdoc/>
    public DateTime ToDateTime(IFormatProvider? provider) => throw new InvalidCastException();

    /// <inheritdoc/>
    public decimal ToDecimal(IFormatProvider? provider) => (decimal)Convert();

    /// <inheritdoc/>
    public short ToInt16(IFormatProvider? provider) => (short)Convert();

    /// <inheritdoc/>
    public int ToInt32(IFormatProvider? provider) => (int)Convert();

    /// <inheritdoc/>
    public long ToInt64(IFormatProvider? provider) => (long)Convert();

    /// <inheritdoc/>
    public sbyte ToSByte(IFormatProvider? provider) => (sbyte)Convert();

    /// <inheritdoc/>
    public float ToSingle(IFormatProvider? provider) => (float)Convert();

    /// <inheritdoc/>
    public string ToString(IFormatProvider? provider) => _value.ToString(provider);

    /// <inheritdoc/>
    public object ToType(Type conversionType, IFormatProvider? provider) => throw new InvalidCastException();

    /// <inheritdoc/>
    public ushort ToUInt16(IFormatProvider? provider) => (ushort)Convert();

    /// <inheritdoc/>
    public uint ToUInt32(IFormatProvider? provider) => (uint)Convert();

    /// <inheritdoc/>
    public ulong ToUInt64(IFormatProvider? provider) => (ulong)Convert();

    /// <inheritdoc/>
    public override string ToString() => _value.ToString(CultureInfo.InvariantCulture);

    /// <inheritdoc/>
    public string ToString(string? format, IFormatProvider? formatProvider) => _value.ToString(format, formatProvider);

    /// <inheritdoc/>
    public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
        => _value.TryFormat(destination, out charsWritten, format, provider);

    /// <inheritdoc/>
    public int CompareTo(object? obj) => obj is CountingNumber other ? _value.CompareTo(other._value) : 1;

    /// <inheritdoc/>
    public int CompareTo(CountingNumber other) => _value.CompareTo(other._value);

    /// <inheritdoc/>
    public bool Equals(CountingNumber other) => _value.Equals(other._value);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is CountingNumber other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => _value.GetHashCode();

    /// <inheritdoc/>
    public static CountingNumber One => new(1);

    /// <inheritdoc/>
    public static int Radix => 2;

    /// <inheritdoc/>
    public static CountingNumber Zero => new(0);

    /// <inheritdoc/>
    public static CountingNumber AdditiveIdentity => Zero;

    /// <inheritdoc/>
    public static CountingNumber MultiplicativeIdentity => One;

    /// <inheritdoc/>
    public static CountingNumber Abs(CountingNumber value) => new(Math.Abs(value._value));

    /// <inheritdoc/>
    public static bool IsCanonical(CountingNumber value) => true;

    /// <inheritdoc/>
    public static bool IsComplexNumber(CountingNumber value) => false;

    /// <inheritdoc/>
    public static bool IsEvenInteger(CountingNumber value) => double.IsEvenInteger(value._value);

    /// <inheritdoc/>
    public static bool IsFinite(CountingNumber value) => double.IsFinite(value._value);

    /// <inheritdoc/>
    public static bool IsImaginaryNumber(CountingNumber value) => false;

    /// <inheritdoc/>
    public static bool IsInfinity(CountingNumber value) => double.IsInfinity(value._value);

    /// <inheritdoc/>
    public static bool IsInteger(CountingNumber value) => double.IsInteger(value._value);

    /// <inheritdoc/>
    public static bool IsNaN(CountingNumber value) => double.IsNaN(value._value);

    /// <inheritdoc/>
    public static bool IsNegative(CountingNumber value) => double.IsNegative(value._value);

    /// <inheritdoc/>
    public static bool IsNegativeInfinity(CountingNumber value) => double.IsNegativeInfinity(value._value);

    /// <inheritdoc/>
    public static bool IsNormal(CountingNumber value) => double.IsNormal(value._value);

    /// <inheritdoc/>
    public static bool IsOddInteger(CountingNumber value) => double.IsOddInteger(value._value);

    /// <inheritdoc/>
    public static bool IsPositive(CountingNumber value) => double.IsPositive(value._value);

    /// <inheritdoc/>
    public static bool IsPositiveInfinity(CountingNumber value) => double.IsPositiveInfinity(value._value);

    /// <inheritdoc/>
    public static bool IsRealNumber(CountingNumber value) => true;

    /// <inheritdoc/>
    public static bool IsSubnormal(CountingNumber value) => double.IsSubnormal(value._value);

    /// <inheritdoc/>
    public static bool IsZero(CountingNumber value) => value._value == 0;

    /// <inheritdoc/>
    public static CountingNumber MaxMagnitude(CountingNumber x, CountingNumber y) => new(double.MaxMagnitude(x._value, y._value));

    /// <inheritdoc/>
    public static CountingNumber MaxMagnitudeNumber(CountingNumber x, CountingNumber y) => new(double.MaxMagnitudeNumber(x._value, y._value));

    /// <inheritdoc/>
    public static CountingNumber MinMagnitude(CountingNumber x, CountingNumber y) => new(double.MinMagnitude(x._value, y._value));

    /// <inheritdoc/>
    public static CountingNumber MinMagnitudeNumber(CountingNumber x, CountingNumber y) => new(double.MinMagnitudeNumber(x._value, y._value));

    /// <inheritdoc/>
    public static CountingNumber Parse(ReadOnlySpan<char> s, NumberStyles style, IFormatProvider? provider) => new(double.Parse(s, style, provider));

    /// <inheritdoc/>
    public static CountingNumber Parse(string s, NumberStyles style, IFormatProvider? provider) => new(double.Parse(s, style, provider));

    /// <inheritdoc/>
    public static CountingNumber Parse(ReadOnlySpan<char> s, IFormatProvider? provider) => new(double.Parse(s, provider));

    /// <inheritdoc/>
    public static CountingNumber Parse(string s, IFormatProvider? provider) => new(double.Parse(s, provider));

    /// <inheritdoc/>
    public static bool TryParse(ReadOnlySpan<char> s, NumberStyles style, IFormatProvider? provider, [MaybeNullWhen(false)] out CountingNumber result)
    {
        bool parsed = double.TryParse(s, style, provider, out double value);
        result = new(value);
        return parsed;
    }

    /// <inheritdoc/>
    public static bool TryParse([NotNullWhen(true)] string? s, NumberStyles style, IFormatProvider? provider, [MaybeNullWhen(false)] out CountingNumber result)
    {
        bool parsed = double.TryParse(s, style, provider, out double value);
        result = new(value);
        return parsed;
    }

    /// <inheritdoc/>
    public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, [MaybeNullWhen(false)] out CountingNumber result)
        => TryParse(s, NumberStyles.Float, provider, out result);

    /// <inheritdoc/>
    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, [MaybeNullWhen(false)] out CountingNumber result)
        => TryParse(s, NumberStyles.Float, provider, out result);

    /// <inheritdoc/>
    static bool INumberBase<CountingNumber>.TryConvertFromChecked<TOther>(TOther value, out CountingNumber result)
    {
        result = default;
        return false;
    }

    /// <inheritdoc/>
    static bool INumberBase<CountingNumber>.TryConvertFromSaturating<TOther>(TOther value, out CountingNumber result)
    {
        result = default;
        return false;
    }

    /// <inheritdoc/>
    static bool INumberBase<CountingNumber>.TryConvertFromTruncating<TOther>(TOther value, out CountingNumber result)
    {
        result = default;
        return false;
    }

    /// <inheritdoc/>
    static bool INumberBase<CountingNumber>.TryConvertToChecked<TOther>(CountingNumber value, [MaybeNullWhen(false)] out TOther result)
    {
        result = default;
        return false;
    }

    /// <inheritdoc/>
    static bool INumberBase<CountingNumber>.TryConvertToSaturating<TOther>(CountingNumber value, [MaybeNullWhen(false)] out TOther result)
    {
        result = default;
        return false;
    }

    /// <inheritdoc/>
    static bool INumberBase<CountingNumber>.TryConvertToTruncating<TOther>(CountingNumber value, [MaybeNullWhen(false)] out TOther result)
    {
        result = default;
        return false;
    }

    /// <inheritdoc/>
    public static CountingNumber operator +(CountingNumber value) => value;

    /// <inheritdoc/>
    public static CountingNumber operator +(CountingNumber left, CountingNumber right) => new(left._value + right._value);

    /// <inheritdoc/>
    public static CountingNumber operator -(CountingNumber value) => new(-value._value);

    /// <inheritdoc/>
    public static CountingNumber operator -(CountingNumber left, CountingNumber right) => new(left._value - right._value);

    /// <inheritdoc/>
    public static CountingNumber operator ++(CountingNumber value) => new(value._value + 1);

    /// <inheritdoc/>
    public static CountingNumber operator --(CountingNumber value) => new(value._value - 1);

    /// <inheritdoc/>
    public static CountingNumber operator *(CountingNumber left, CountingNumber right) => new(left._value * right._value);

    /// <inheritdoc/>
    public static CountingNumber operator /(CountingNumber left, CountingNumber right) => new(left._value / right._value);

    /// <inheritdoc/>
    public static CountingNumber operator %(CountingNumber left, CountingNumber right) => new(left._value % right._value);

    /// <inheritdoc/>
    public static bool operator ==(CountingNumber left, CountingNumber right) => left.Equals(right);

    /// <inheritdoc/>
    public static bool operator !=(CountingNumber left, CountingNumber right) => !left.Equals(right);

    /// <inheritdoc/>
    public static bool operator <(CountingNumber left, CountingNumber right) => left._value < right._value;

    /// <inheritdoc/>
    public static bool operator >(CountingNumber left, CountingNumber right) => left._value > right._value;

    /// <inheritdoc/>
    public static bool operator <=(CountingNumber left, CountingNumber right) => left._value <= right._value;

    /// <inheritdoc/>
    public static bool operator >=(CountingNumber left, CountingNumber right) => left._value >= right._value;
}
