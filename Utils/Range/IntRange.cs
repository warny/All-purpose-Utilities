using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Numerics;
using Utils.Mathematics;

namespace Utils.Range
{
    /// <summary>
    /// Represents a collection of integer intervals (ranges),
    /// each of which may include negative or positive infinity as an endpoint.
    /// 
    /// Bitwise-like operators for set operations:
    ///   | (Union),
    ///   &amp; (Intersection),
    ///   ^ (Symmetric Difference),
    ///   ~ (Complement).
    /// 
    /// Internally stores multiple non-overlapping intervals sorted by their (Min, Max).
    /// A null Minimum =&gt; -∞.
    /// A null Maximum =&gt; +∞.
    /// </summary>
    public sealed class IntRange<T> :
        IEnumerable<T>,
        IBitwiseOperators<IntRange<T>, IntRange<T>, IntRange<T>>,
        ISubtractionOperators<IntRange<T>, IntRange<T>, IntRange<T>>,
        IFormattable
        where T : struct, IBinaryInteger<T>, IComparable<T>, IMinMaxValue<T>
    {
        #region Inner Class: SimpleRange

        /// <summary>
        /// Represents a single contiguous interval of integers, 
        /// where endpoints can be null to indicate -∞ or +∞.
        /// </summary>
        private struct SimpleRange : IComparable<SimpleRange?>, IComparable, IFormattable
        {
            /// <summary>
            /// Creates a new range [minimum, maximum].
            /// Any endpoint may be null for ±∞.
            /// If <paramref name="minimum"/> is null =&gt; -∞,
            /// if <paramref name="maximum"/> is null =&gt; +∞.
            /// </summary>
            public SimpleRange(T? minimum, T? maximum)
            {
                // Optionally, you could ensure min <= max if both non-null.
                // That's up to your usage scenario.
                Minimum = minimum;
                Maximum = maximum;
            }

            /// <summary>
            /// The inclusive lower bound of this range.
            /// A value of <c>null</c> =&gt; -∞.
            /// </summary>
            public T? Minimum { get; }

            /// <summary>
            /// The inclusive upper bound of this range.
            /// A value of <c>null</c> =&gt; +∞.
            /// </summary>
            public T? Maximum { get; }

            /// <summary>
            /// Returns true if this range is effectively infinite in both directions.
            /// </summary>
            public bool IsFullRange => Minimum is null && Maximum is null;

            #region Comparison / Sorting

            /// <summary>
            /// Compares two SimpleRanges by their lower bound, then upper bound.
            /// Null endpoints are considered -∞ if it's Minimum, +∞ if it's Maximum.
            /// 
            /// Order: 
            ///   (null minimum) &lt; any finite minimum
            ///   among finite mins =&gt; normal int comparison
            ///   if mins are equal =&gt; compare max similarly 
            ///   (finite max) &lt; (null max).
            /// </summary>
            public readonly int CompareTo(SimpleRange? other)
            {
                if (other is null) return 1; // Non-null > null by .NET convention

                // Compare Min
                int minCompare = CompareNullableInt(Minimum, other.Value.Minimum, isMin: true);
                if (minCompare != 0)
                    return minCompare;

                // If mins are equal or both ∞, compare Max
                int maxCompare = CompareNullableInt(Maximum, other.Value.Maximum, isMin: false);
                return maxCompare;
            }

            public int CompareTo(object? obj)
                => obj switch
                {
                    null => 1, // Non-null > null by .NET convention
                    SimpleRange r => CompareTo(r),
                    _ => throw new ArgumentException($"Object must be of type {nameof(SimpleRange)}.", nameof(obj))
                };


            /// <summary>
            /// Helper that compares two int? endpoints. 
            /// If 'isMin' is true =&gt; a null means -∞. 
            /// If 'isMin' is false =&gt; a null means +∞.
            /// 
            /// Returns negative if left &lt; right,
            /// zero if equal,
            /// positive if left &gt; right.
            /// </summary>
            private static int CompareNullableInt(T? left, T? right, bool isMin)
            {
                // If both are null, they're effectively the same "∞".
                if (!left.HasValue && !right.HasValue)
                {
                    // both -∞ or both +∞ => considered equal
                    return 0;
                }

                // If only one is null => check if isMin or not
                if (!left.HasValue)
                {
                    // left is ∞
                    // if isMin => left = -∞ => that is "less" than any finite
                    // if not isMin => left = +∞ => that is "greater" than any finite
                    return isMin ? -1 : 1;
                }
                if (!right.HasValue)
                {
                    // right is ∞
                    // if isMin => right = -∞ => left must be > right
                    // if not isMin => right = +∞ => left must be < right
                    return isMin ? 1 : -1;
                }

                // Both are finite => normal int comparison
                return left.Value.CompareTo(right.Value);
            }

            #endregion

            #region Set Operations: Union, Intersect, Except

            /// <summary>
            /// Checks if two ranges overlap or are adjacent (i.e., can be merged).
            /// If so, <see cref="Union"/> won't return null.
            /// </summary>
            public static bool CanUnion(SimpleRange? r1, SimpleRange? r2)
            {
                if (r1 is null || r2 is null) return false;

                // If r1 or r2 covers full range, they definitely can union
                if (r1.Value.IsFullRange || r2.Value.IsFullRange) return true;

                // They overlap or touch when each one starts no later than just after the end of the other.
                return StartsBeforeOrNextTo(r1.Value.Minimum, r2.Value.Maximum)
                    && StartsBeforeOrNextTo(r2.Value.Minimum, r1.Value.Maximum);
            }

            /// <summary>
            /// Determines whether a start point is at most one step after an end point.
            /// </summary>
            /// <param name="start">The start point; <see langword="null"/> is -∞.</param>
            /// <param name="end">The end point; <see langword="null"/> is +∞.</param>
            /// <returns><see langword="true"/> if no value lies strictly between the end point and the start point.</returns>
            private static bool StartsBeforeOrNextTo(T? start, T? end)
            {
                if (start is not T startValue || end is not T endValue) return true;

                // The first test also avoids the overflow of the increment when the end is the largest value.
                return startValue <= endValue || startValue == endValue + T.One;
            }

            /// <summary>
            /// Returns the union of two overlapping or adjacent ranges,
            /// or <c>null</c> if disjoint.
            /// </summary>
            public static SimpleRange? Union(SimpleRange? r1, SimpleRange? r2)
            {
                if (r1 is null) return r2;
                if (r2 is null) return r1;

                if (!CanUnion(r1, r2)) return null;

                // The union is simply min of both minima, max of both maxima
                var newMin = NullableIntEx.MinStartpoint(r1.Value.Minimum, r2.Value.Minimum);
                var newMax = NullableIntEx.MaxEndpoint(r1.Value.Maximum, r2.Value.Maximum);
                return new SimpleRange(newMin, newMax);
            }

            /// <summary>
            /// Returns the intersection of two ranges, or <c>null</c> if no overlap.
            /// </summary>
            public static SimpleRange? Intersect(SimpleRange? r1, SimpleRange? r2)
            {
                if (r1 is null || r2 is null) return null;

                // Intersection => [max of minima, min of maxima]
                var start = NullableIntEx.MaxStartpoint(r1.Value.Minimum, r2.Value.Minimum);
                var end = NullableIntEx.MinEndpoint(r1.Value.Maximum, r2.Value.Maximum);

                // If start > end => no intersection.
                // start-null = -∞ (always ≤ anything); end-null = +∞ (always ≥ anything).
                // Invalid only when both bounds are finite and start > end.
                if (start.HasValue && end.HasValue && start.Value.CompareTo(end.Value) > 0)
                    return null;

                return new SimpleRange(start, end);
            }

            /// <summary>
            /// Subtracts <paramref name="r2"/> from <paramref name="r1"/>, which must overlap.
            /// </summary>
            /// <param name="r1">The interval to subtract from.</param>
            /// <param name="r2">The interval to remove.</param>
            /// <returns>
            /// The part of <paramref name="r1"/> before <paramref name="r2"/> and the part after it,
            /// each <see langword="null"/> when it is empty.
            /// </returns>
            public static (SimpleRange? Before, SimpleRange? After) Except(SimpleRange r1, SimpleRange r2)
            {
                SimpleRange? before = null;
                SimpleRange? after = null;

                // No value of the type lies before MinValue or after MaxValue, even when r1 is unbounded.
                if (r2.Minimum is T start && start != T.MinValue
                    && NullableIntEx.CompareStartpoint(r1.Minimum, r2.Minimum) < 0)
                {
                    before = new SimpleRange(r1.Minimum, start - T.One);
                }
                if (r2.Maximum is T end && end != T.MaxValue
                    && NullableIntEx.CompareEndpoint(r2.Maximum, r1.Maximum) < 0)
                {
                    after = new SimpleRange(end + T.One, r1.Maximum);
                }

                return (before, after);
            }

            #endregion

            #region Formatting

            public override readonly string ToString() => ToString(string.Empty, null);
            public readonly string ToString(string? format) => ToString(format, null);
            public readonly string ToString(IFormatProvider? formatProvider) => ToString(string.Empty, formatProvider);

            /// <summary>
            /// If both endpoints are null =&gt; "∞-∞",
            /// if only Minimum is null =&gt; "∞-X",
            /// if only Maximum is null =&gt; "X-∞",
            /// else "X-Y".
            /// If X == Y =&gt; still prints "X-Y" (you could special-case a single value).
            /// </summary>
            public readonly string ToString(string? format, IFormatProvider? formatProvider)
            {
                var fp = formatProvider as CultureInfo ?? CultureInfo.CurrentCulture;
                var minStr = Minimum.HasValue
                    ? Minimum.Value.ToString(format, fp)
                    : "∞"; // -∞
                var maxStr = Maximum.HasValue
                    ? Maximum.Value.ToString(format, fp)
                    : "∞"; // +∞
                if (minStr != "∞" && minStr == maxStr) return minStr;
                return $"{minStr}-{maxStr}";
            }

            #endregion

            public readonly bool EndsBefore(SimpleRange? b)
            {
                // a.Max < b.Min
                if (Maximum.HasValue && b.HasValue && b.Value.Minimum.HasValue)
                    return Maximum.Value.CompareTo(b.Value.Minimum.Value) < 0;
                return false;
            }
            public readonly bool StartsAfter(SimpleRange? b)
            {
                // a.Min > b.Max
                if (Minimum.HasValue && b.HasValue && b.Value.Maximum.HasValue)
                    return Minimum.Value.CompareTo(b.Value.Maximum.Value) > 0;
                return false;
            }

        }

        #endregion

        #region Fields & Constructors

        private readonly SortedSet<SimpleRange> _ranges = [];

        /// <summary>
        /// Separators of the intervals when none is given.
        /// </summary>
        private static readonly string[] DefaultSeparators = [",", ";", "|"];

        /// <summary>Creates an empty set of intervals.</summary>
        public IntRange() { }

        /// <summary>
        /// Creates a set of intervals from a string. 
        /// Expects forms like:
        ///   "∞-∞" =&gt; all integers
        ///   "∞-5" =&gt; [-∞..5]
        ///   "5-∞" =&gt; [5..+∞]
        ///   "2-5" =&gt; [2..5]
        ///   "42"  =&gt; single value [42..42]
        ///   "-5--1" or "(-5)-(-1)" =&gt; [-5..-1]
        /// And possibly multiple intervals separated by commas or semicolons, e.g. "∞-0, 5-10, 42".
        /// </summary>
        public IntRange(string input, TextInfo textInfo) : this(input, textInfo.ListSeparator) { }

        /// <summary>
        /// Creates a set of intervals from a string. 
        /// Expects forms like:
        ///   "∞-∞" =&gt; all integers
        ///   "∞-5" =&gt; [-∞..5]
        ///   "5-∞" =&gt; [5..+∞]
        ///   "2-5" =&gt; [2..5]
        ///   "42"  =&gt; single value [42..42]
        ///   "-5--1" or "(-5)-(-1)" =&gt; [-5..-1]
        /// And possibly multiple intervals separated by commas or semicolons, e.g. "∞-0, 5-10, 42".
        /// </summary>
        public IntRange(string input, CultureInfo cultureInfo) : this(input, cultureInfo.TextInfo.ListSeparator) { }

        /// <summary>
        /// Creates a set of intervals from a string. 
        /// Expects forms like:
        ///   "∞-∞" =&gt; all integers
        ///   "∞-5" =&gt; [-∞..5]
        ///   "5-∞" =&gt; [5..+∞]
        ///   "2-5" =&gt; [2..5]
        ///   "42"  =&gt; single value [42..42]
        ///   "-5--1" or "(-5)-(-1)" =&gt; [-5..-1]
        /// And possibly multiple intervals separated by commas or semicolons, e.g. "∞-0, 5-10, 42".
        /// </summary>
        public IntRange(string input, params string[] separators)
        {
            if (string.IsNullOrWhiteSpace(input))
                throw new ArgumentNullException(nameof(input), "Input cannot be null or empty.");

            if (separators == null || separators.Length == 0)
            {
                separators = DefaultSeparators;
            }

            var sepPattern = string.Join("|", separators.Select(Regex.Escape));
            // A bound may be written between parentheses: (-5)-(-1) is -5--1.
            const string bound = @"inf|∞|-?\d+";
            static string Bound(string name) => $@"((?<{name}>{bound})|\(\s*(?<{name}>{bound})\s*\))";

            // Single value => a bound; range => two bounds separated by "-"
            var pattern = $@"({Bound("singleValue")}|{Bound("start")}-{Bound("end")})({sepPattern}|$)";

            var matches = Regex.Matches(input, pattern, RegexOptions.Compiled | RegexOptions.ExplicitCapture);
            var list = new List<SimpleRange>();

            foreach (Match m in matches)
            {
                if (m.Groups["singleValue"].Success && !m.Groups["start"].Success)
                {
                    // single value => "[X..X]"
                    T? val = NullableIntEx.Parse<T>(m.Groups["singleValue"].Value);
                    list.Add(new SimpleRange(val, val));
                }
                else
                {
                    // range
                    var sVal = m.Groups["start"].Value;
                    var eVal = m.Groups["end"].Value;
                    T? start = NullableIntEx.Parse<T>(sVal);
                    T? end = NullableIntEx.Parse<T>(eVal);
                    list.Add(new SimpleRange(start, end));
                }
            }

            InitRanges(list);
        }


        #endregion

        #region Strict Parsing

        /// <summary>
        /// Tries to parse a set of intervals separated by <c>,</c>, <c>;</c> or <c>|</c>.
        /// </summary>
        /// <param name="input">The text to parse, e.g. <c>"∞--10, 1 - 5, 42"</c>.</param>
        /// <param name="result">The intervals, or <see langword="null"/> when the text is not valid.</param>
        /// <returns><see langword="true"/> when the whole text is valid.</returns>
        /// <remarks>
        /// The constructors skip what they do not recognize; this method refuses the text instead. It returns
        /// <see langword="false"/> for a missing or blank text, an empty item (<c>"1;;3"</c>, <c>"1;"</c>), an unknown
        /// character, a bound that <typeparamref name="T"/> cannot hold, an interval whose start is after its end, and
        /// an infinity that is not a bound of an interval (<c>"∞"</c>). An infinity is written <c>∞</c> or <c>inf</c>.
        /// White space is allowed around the items and the bounds. A bound may be written between parentheses:
        /// <c>"(-5)-(-1)"</c> is <c>"-5--1"</c>.
        /// </remarks>
        public static bool TryParse(string? input, [NotNullWhen(true)] out IntRange<T>? result)
            => TryParse(input, DefaultSeparators, NumberFormatInfo.InvariantInfo.NegativeSign, out result);

        /// <summary>
        /// Tries to parse a set of intervals written with the list separator and the negative sign of a culture, as
        /// <see cref="ToString(IFormatProvider)"/> writes them. The <c>-</c> sign is accepted for every culture.
        /// </summary>
        /// <param name="input">The text to parse.</param>
        /// <param name="cultureInfo">The culture that gives the list separator and the negative sign.</param>
        /// <param name="result">The intervals, or <see langword="null"/> when the text is not valid.</param>
        /// <returns><see langword="true"/> when the whole text is valid.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="cultureInfo"/> is <see langword="null"/>.</exception>
        /// <remarks>
        /// The rules are those of <see cref="TryParse(string, out IntRange{T})"/>. The text of an empty set is empty, so
        /// it is refused.
        /// </remarks>
        public static bool TryParse(string? input, CultureInfo cultureInfo, [NotNullWhen(true)] out IntRange<T>? result)
        {
            ArgumentNullException.ThrowIfNull(cultureInfo);
            return TryParse(input, [cultureInfo.TextInfo.ListSeparator], cultureInfo.NumberFormat.NegativeSign, out result);
        }

        /// <summary>
        /// Tries to parse a set of intervals.
        /// </summary>
        /// <param name="input">The text to parse.</param>
        /// <param name="separators">The separators of the intervals.</param>
        /// <param name="negativeSign">The negative sign accepted in addition to <c>-</c>.</param>
        /// <param name="result">The intervals, or <see langword="null"/> when the text is not valid.</param>
        /// <returns><see langword="true"/> when the whole text is valid.</returns>
        private static bool TryParse(string? input, string[] separators, string negativeSign, [NotNullWhen(true)] out IntRange<T>? result)
        {
            result = null;
            if (string.IsNullOrWhiteSpace(input)) return false;

            var intervals = new List<SimpleRange>();
            foreach (string item in input.Split(separators, StringSplitOptions.None))
            {
                if (!TryParseInterval(item, negativeSign, out SimpleRange interval)) return false;
                intervals.Add(interval);
            }

            result = new IntRange<T>();
            result.InitRanges(intervals);
            return true;
        }

        /// <summary>
        /// Tries to parse a single value or a single interval.
        /// </summary>
        /// <param name="text">The text to parse.</param>
        /// <param name="negativeSign">The negative sign accepted in addition to <c>-</c>.</param>
        /// <param name="interval">The interval when the text is valid.</param>
        /// <returns><see langword="true"/> when the whole text is valid.</returns>
        private static bool TryParseInterval(ReadOnlySpan<char> text, string negativeSign, out SimpleRange interval)
        {
            interval = default;
            text = text.Trim();
            if (!TryReadBound(ref text, negativeSign, out T? start)) return false;

            text = text.TrimStart();
            if (text.IsEmpty)
            {
                // An infinity alone does not tell which side is open.
                interval = new SimpleRange(start, start);
                return start.HasValue;
            }

            if (text[0] != '-') return false;
            text = text[1..].TrimStart();
            if (!TryReadBound(ref text, negativeSign, out T? end) || !text.IsEmpty) return false;

            interval = new SimpleRange(start, end);
            return start is not T startValue || end is not T endValue || startValue <= endValue;
        }

        /// <summary>
        /// Tries to read a bound, which may be between parentheses, at the beginning of a text.
        /// </summary>
        /// <param name="text">The text to read; the bound is removed from it.</param>
        /// <param name="negativeSign">The negative sign accepted in addition to <c>-</c>.</param>
        /// <param name="bound">The bound, <see langword="null"/> for an infinity.</param>
        /// <returns><see langword="true"/> when the text begins with a bound that <typeparamref name="T"/> can hold.</returns>
        private static bool TryReadBound(ref ReadOnlySpan<char> text, string negativeSign, out T? bound)
        {
            bool parenthesized = text.StartsWith("(", StringComparison.Ordinal);
            if (parenthesized) text = text[1..].TrimStart();
            if (!TryReadBareBound(ref text, negativeSign, out bound)) return false;
            if (!parenthesized) return true;

            text = text.TrimStart();
            if (!text.StartsWith(")", StringComparison.Ordinal)) return false;
            text = text[1..];
            return true;
        }

        /// <summary>
        /// Tries to read a bound without parentheses at the beginning of a text.
        /// </summary>
        /// <param name="text">The text to read; the bound is removed from it.</param>
        /// <param name="negativeSign">The negative sign accepted in addition to <c>-</c>.</param>
        /// <param name="bound">The bound, <see langword="null"/> for an infinity.</param>
        /// <returns><see langword="true"/> when the text begins with a bound that <typeparamref name="T"/> can hold.</returns>
        private static bool TryReadBareBound(ref ReadOnlySpan<char> text, string negativeSign, out T? bound)
        {
            bound = null;
            foreach (string infinity in (ReadOnlySpan<string>)["∞", "inf"])
            {
                if (text.StartsWith(infinity, StringComparison.Ordinal))
                {
                    text = text[infinity.Length..];
                    return true;
                }
            }

            // The sign of the culture comes first: it can itself start with a hyphen.
            int signLength = negativeSign.Length > 0 && text.StartsWith(negativeSign, StringComparison.Ordinal) ? negativeSign.Length
                : text.StartsWith("-", StringComparison.Ordinal) ? 1
                : 0;
            int end = signLength;
            while (end < text.Length && char.IsAsciiDigit(text[end])) end++;
            if (end == signLength) return false;

            // The sign is parsed with the digits: the smallest value of a type has no opposite.
            string number = string.Concat(signLength > 0 ? "-" : "", text[signLength..end]);
            if (!T.TryParse(number, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out T value)) return false;

            text = text[end..];
            bound = value;
            return true;
        }

        #endregion

        #region Internal Range Normalization

        /// <summary>
        /// Takes a collection of possibly overlapping/adjacent ranges, merges them, 
        /// and stores as a sorted set of disjoint intervals.
        /// </summary>
        private void InitRanges(IEnumerable<SimpleRange> intervals)
        {
            SimpleRange? current = null;

            // Sort the intervals by CompareTo
            foreach (var range in intervals.OrderBy(r => r))
            {
                var merged = SimpleRange.Union(current, range);
                if (merged == null)
                {
                    // not mergeable => store current, move on
                    if (current != null)
                        _ranges.Add(current.Value);
                    current = range;
                }
                else
                {
                    // update current to the union
                    current = merged;
                }
            }
            if (current != null)
                _ranges.Add(current.Value);
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Returns an IntRange representing all integers from -∞ to +∞.
        /// (A single interval with null-min, null-max).
        /// </summary>
        public static IntRange<T> FullRange
        {
            get
            {
                var r = new IntRange<T>();
                r._ranges.Add(new SimpleRange(null, null)); // [∞..∞]
                return r;
            }
        }

        /// <summary>
        /// Checks whether an integer value is contained in any of the intervals.
        /// </summary>
        public bool Contains(T value)
        {
            // Because we store sorted intervals,
            // we can break early once we pass possible intervals.
            foreach (var range in _ranges)
            {
                // If rng.Minimum is null => -∞ => definitely <= value
                // If rng.Maximum is null => +∞ => definitely >= value
                // We'll do a small function that checks membership
                if (InRange(range, value))
                    return true;

                // If the value is less than rng.Minimum, no further intervals can contain it
                if (range.Minimum is T minimum && value < minimum)
                    return false;
            }
            return false;

            static bool InRange(SimpleRange r, T val)
            {
                // r.Min <= val <= r.Max
                if (r.Minimum.HasValue && val.CompareTo(r.Minimum.Value) < 0) return false;
                if (r.Maximum.HasValue && val.CompareTo(r.Maximum.Value) > 0) return false;
                return true;
            }

        }

        /// <summary>
        /// Checks whether a <see cref="BigInteger"/> value is contained in any of the intervals.
        /// Converts each finite bound to <see cref="BigInteger"/> for an exact comparison, so values
        /// outside the range of <typeparamref name="T"/> (e.g. above <see cref="long.MaxValue"/>) are
        /// evaluated correctly against open or closed bounds.
        /// </summary>
        public bool Contains(BigInteger value)
        {
            foreach (var range in _ranges)
            {
                BigInteger? min = range.Minimum.HasValue
                    ? BigInteger.CreateChecked(range.Minimum.Value)
                    : null;
                BigInteger? max = range.Maximum.HasValue
                    ? BigInteger.CreateChecked(range.Maximum.Value)
                    : null;

                bool aboveMin = min is null || value >= min.Value;
                bool belowMax = max is null || value <= max.Value;

                if (aboveMin && belowMax)
                    return true;

                // Ranges are sorted by minimum: once value < this range's minimum,
                // no subsequent range can match.
                if (min.HasValue && value < min.Value)
                    return false;
            }
            return false;
        }

        /// <summary>
        /// Produces the union of two IntRange sets (|).
        /// </summary>
        public static IntRange<T> Union(IntRange<T> left, IntRange<T> right)
        {
            var list = new List<SimpleRange>();
            // merge-lists approach
            using var e1 = left._ranges.GetEnumerator();
            using var e2 = right._ranges.GetEnumerator();

            bool has1 = e1.MoveNext();
            bool has2 = e2.MoveNext();

            while (has1 && has2)
            {
                if (e1.Current.CompareTo(e2.Current) < 0)
                {
                    list.Add(e1.Current);
                    has1 = e1.MoveNext();
                }
                else
                {
                    list.Add(e2.Current);
                    has2 = e2.MoveNext();
                }
            }
            while (has1)
            {
                list.Add(e1.Current);
                has1 = e1.MoveNext();
            }
            while (has2)
            {
                list.Add(e2.Current);
                has2 = e2.MoveNext();
            }

            var result = new IntRange<T>();
            result.InitRanges(list);
            return result;
        }

        /// <summary>
        /// Produces the intersection of two IntRange sets (&amp;).
        /// </summary>
        public static IntRange<T> Intersect(IntRange<T> left, IntRange<T> right)
        {
            var output = new List<SimpleRange>();
            using var e2 = right._ranges.GetEnumerator();
            bool has2 = e2.MoveNext();

            foreach (var r1 in left._ranges)
            {
                var current = r1;

                while (has2)
                {
                    // skip e2's that end before r1 starts
                    if (EndsBefore(e2.Current, current))
                    {
                        has2 = e2.MoveNext();
                        continue;
                    }
                    // if e2 starts after r1 ends => no overlap
                    if (StartsAfter(e2.Current, current))
                    {
                        break;
                    }

                    // try intersect
                    var intersection = SimpleRange.Intersect(current, e2.Current);
                    if (intersection != null)
                        output.Add(intersection.Value);

                    // if e2 extends beyond current => done with this r1
                    // else move e2
                    if (ExtentGreater(e2.Current, current)) break;
                    has2 = e2.MoveNext();
                }
            }

            var ret = new IntRange<T>();
            ret.InitRanges(output);
            return ret;

            static bool EndsBefore(SimpleRange a, SimpleRange b)
            {
                // a.Max < b.Min
                // if a.Max is finite, b.Min is finite
                if (a.Maximum.HasValue && b.Minimum.HasValue)
                    return a.Maximum.Value < b.Minimum.Value;
                // if a.Max is null => +∞ => not "ends before"
                // if b.Min is null => -∞ => "endsBefore"? 
                //   Actually that means b starts at -∞ => a never ends before that 
                return false;
            }

            static bool StartsAfter(SimpleRange a, SimpleRange b)
            {
                // a.Min > b.Max
                if (a.Minimum.HasValue && b.Maximum.HasValue)
                    return a.Minimum.Value > b.Maximum.Value;
                // if a.Min is null => -∞ => can't start after 
                return false;
            }

            static bool ExtentGreater(SimpleRange a, SimpleRange b)
            {
                // a.Maximum >= b.Maximum
                // if a.Max is null => +∞ => definitely >= 
                // else compare 
                if (!a.Maximum.HasValue)
                    return true;
                if (!b.Maximum.HasValue)
                    return false;
                return a.Maximum.Value >= b.Maximum.Value;
            }
        }

        /// <summary>
        /// Produces the difference of two sets: all values in <paramref name="left"/> that are not in <paramref name="right"/>.
        /// </summary>
        public static IntRange<T> Except(IntRange<T> left, IntRange<T> right)
        {
            var diffList = new List<SimpleRange>();
            using var e2 = right._ranges.GetEnumerator();
            bool has2 = e2.MoveNext();

            foreach (var r1 in left._ranges)
            {
                SimpleRange? current = r1;

                while (has2)
                {
                    // skip right ranges that end before 'current' starts
                    if (e2.Current.EndsBefore(current))
                    {
                        has2 = e2.MoveNext();
                        continue;
                    }
                    // if right starts after 'current' ends => done with this
                    if (e2.Current.StartsAfter(current))
                    {
                        break;
                    }

                    var (before, after) = SimpleRange.Except(current.Value, e2.Current);
                    if (before is not null) diffList.Add(before.Value);

                    // The next right ranges can only remove values from the part after this one.
                    current = after;
                    if (current is null) break;
                }
                if (current is not null) diffList.Add(current.Value);
            }

            var ret = new IntRange<T>();
            ret.InitRanges(diffList);
            return ret;

        }

        /// <summary>
        /// Symmetric difference =&gt; (A \ B) ∪ (B \ A).
        /// </summary>
        public static IntRange<T> SymmetricDifference(IntRange<T> left, IntRange<T> right)
        {
            return Union(Except(left, right), Except(right, left));
        }

        /// <summary>
        /// Computes the complement with respect to the full integer domain (-∞ to +∞).
        /// That is, all values in [-∞..+∞] that are *not* in this <see cref="IntRange{T}"/>.
        /// </summary>
        public IntRange<T> Complement()
        {
            // FullRange = [∞..∞] => entire domain
            return Except(FullRange, this);
        }

        #endregion

        #region Operators (|, &, ^, ~)

        /// <summary>Bitwise OR =&gt; Union</summary>
        public static IntRange<T> operator |(IntRange<T> left, IntRange<T> right)
            => Union(left, right);

        /// <summary>Bitwise AND =&gt; Intersection</summary>
        public static IntRange<T> operator &(IntRange<T> left, IntRange<T> right)
            => Intersect(left, right);

        /// <summary>Bitwise XOR =&gt; Symmetric Difference</summary>
        public static IntRange<T> operator ^(IntRange<T> left, IntRange<T> right)
            => SymmetricDifference(left, right);

        /// <summary>Substraction =&gt; Except</summary>
        public static IntRange<T> operator -(IntRange<T> left, IntRange<T> right)
            => Except(left, right);

        /// <summary>Bitwise NOT =&gt; Complement (everything in [-∞..+∞] not in this range).</summary>
        public static IntRange<T> operator ~(IntRange<T> range)
            => range.Complement();

        #endregion

        #region IEnumerable<int>, IFormattable

        /// <summary>
        /// Enumerates *all integers* in the stored intervals.
        /// If you have intervals that go to ±∞, enumerating them is infinite!
        /// For safety, you might want to throw if the range is unbounded.
        /// </summary>
        public IEnumerator<T> GetEnumerator()
        {
            foreach (var rng in _ranges)
            {
                // If unbounded on the left => infinite sequence
                if (!rng.Minimum.HasValue)
                    throw new InvalidOperationException("Cannot enumerate from -∞.");

                var start = rng.Minimum.Value;

                // If unbounded on the right => infinite loop
                if (!rng.Maximum.HasValue)
                    throw new InvalidOperationException("Cannot enumerate to +∞.");

                var end = rng.Maximum.Value;
                if (start > end) continue;

                // The end is returned apart: after the largest value of the type, the increment restarts from the smallest.
                for (T i = start; i < end; i++)
                {
                    yield return i;
                }
                yield return end;
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        /// <summary>
        /// Converts the current <see cref="IntRange{T}"/> to its string representation using default formatting.
        /// </summary>
        /// <returns>A string that represents the current range.</returns>
        public override string ToString() => ToString(null, null);

        /// <summary>
        /// Converts the current <see cref="IntRange{T}"/> to its string representation using the provided format string.
        /// </summary>
        /// <param name="format">Custom format applied to the numeric boundaries.</param>
        /// <returns>A string that represents the current range.</returns>
        public string ToString(string? format) => ToString(format, null);

        /// <summary>
        /// Converts the current <see cref="IntRange{T}"/> to its string representation using the provided format provider.
        /// </summary>
        /// <param name="formatProvider">Culture used when formatting the numeric boundaries.</param>
        /// <returns>A string that represents the current range.</returns>
        public string ToString(IFormatProvider formatProvider) => ToString(null, formatProvider);

        /// <summary>
        /// Joins each range with the current culture's list separator (or the formatProvider's culture).
        /// Each range is printed as "∞-∞", "∞-5", "5-∞", etc.
        /// </summary>
        public string ToString(string? format, IFormatProvider? formatProvider)
        {
            var culture = formatProvider as CultureInfo ?? CultureInfo.CurrentCulture;
            var sep = culture.TextInfo.ListSeparator;
            return string.Join(sep, _ranges.Select(r => r.ToString(format, culture)));
        }

        #endregion
    }
}
