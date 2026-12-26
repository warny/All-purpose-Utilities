using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Utils.Collections;
using Utils.Range;

namespace UtilsTest.Objects
{
    [TestClass]
    public class IntRangeTests
    {
        /// <summary>
        /// Culture whose list separator is <c>;</c>, used to format the ranges.
        /// </summary>
        private static readonly CultureInfo FrenchCulture = CultureInfo.GetCultureInfo("fr-FR");

        [TestMethod]
        public void IntRangeParseTest()
        {
            var tests = new (string test, string result)[] {
                ("1;2;3", "1-3"),
                ("3;2;1", "1-3"),
                ("1;3", "1;3"),
                ("1-3", "1-3"),
                ("1-3;5", "1-3;5"),
                ("5;1-3", "1-3;5"),
                ("1-3;4", "1-4"),
                ("1-3;4-6", "1-6"),
                ("4-6;1-3;", "1-6"),
                ("1-4;3-6", "1-6"),
                ("3;1-4;3-6", "1-6"),
            };

            foreach (var test in tests)
            {
                var intRange = new IntRange<int>(test.test, CultureInfo.GetCultureInfo("fr-FR"));
                Assert.AreEqual(test.result, intRange.ToString(CultureInfo.GetCultureInfo("fr-FR")));
            }
        }

        [TestMethod]
        public void IntRangeUnionTest()
        {
            var tests = new (string test1, string test2, string result)[] {
                ("1", "3", "1;3"),
                ("1", "2", "1-2"),
                ("1-2", "3", "1-3"),
                ("1", "2-3", "1-3"),
                ("1-2", "4-5", "1-2;4-5"),
                ("1-2;7-9", "4-5", "1-2;4-5;7-9"),
                ("1-3", "4-5", "1-5"),
                ("1-3;7-9", "4-6", "1-9"),
                ("1-3;5-9", "4", "1-9"),
                ("1-3;5-9", "2-6", "1-9"),
            };

            void doTest(string test1, string test2, string expected)
            {
                var range1 = new IntRange<int>(test1, CultureInfo.GetCultureInfo("fr-FR"));
                var range2 = new IntRange<int>(test2, CultureInfo.GetCultureInfo("fr-FR"));
                var result = range1 | range2;
                Assert.AreEqual(expected, result.ToString(CultureInfo.GetCultureInfo("fr-FR")));
            }

            foreach (var test in tests)
            {
                doTest(test.test1, test.test2, test.result);
                doTest(test.test2, test.test1, test.result);
            }
        }

        [TestMethod]
        public void IntRangeIntersectTest()
        {
            // Each tuple: (range1 string, range2 string, expected intersection)
            // An empty string "" indicates that the intersection is empty (no intervals).
            var tests = new (string test1, string test2, string result)[]
            {
                // Disjoint single values => no intersection
                ("1",        "3",         ""),
                // Same single value => intersection is that value
                ("1",        "1",         "1"),
                // Simple overlapping intervals => "1-3" and "2-4" => intersection is "2-3"
                ("1-3",      "2-4",       "2-3"),
                // One overlaps the end of the other => "1-4" and "4-8" => intersection is "4"
                ("1-4",      "4-8",       "4"),
                // Multiple intervals vs single interval => "1-2;5-7" & "2-5" => intersection is "2;5"
                ("1-2;5-7",  "2-5",       "2;5"),
                // Slightly more complex intervals => "1-4;6-8" & "4-6" => intersection is "4;6"
                ("1-4;6-8",  "4-6",       "4;6"),
                // Contained intervals => "1-9" & "2-3;5-7" => intersection is exactly "2-3;5-7"
                ("1-9",      "2-3;5-7",   "2-3;5-7"),
                // Edge overlap => "1-9" & "9-10" => intersection is "9"
                ("1-9",      "9-10",      "9"),
                // Single points vs intervals => "2;4;6" & "3-5;6-7" => intersection is "4;6"
                ("2;4;6",    "3-5;6-7",   "4;6"),
            };

            void doTest(string test1, string test2, string expected)
            {
                var range1 = new IntRange<int>(test1, CultureInfo.GetCultureInfo("fr-FR"));
                var range2 = new IntRange<int>(test2, CultureInfo.GetCultureInfo("fr-FR"));

                // Intersect using the bitwise AND operator '&'
                var result = range1 & range2;

                // Convert the result back to string and compare
                Assert.AreEqual(expected, result.ToString(CultureInfo.GetCultureInfo("fr-FR")));
            }

            // Run each test in both directions, 
            // since intersection is commutative (A & B == B & A).
            foreach (var test in tests)
            {
                doTest(test.test1, test.test2, test.result);
                doTest(test.test2, test.test1, test.result);
            }
        }


        [TestMethod]
        public void IntRangeIntersectUnboundedTest()
        {
            // Verifies that intersection with null (∞) endpoints is handled correctly.
            // Before the NullableIntEx.Min/Max isMin/isMax fix, these returned "∞-∞".
            var culture = CultureInfo.GetCultureInfo("fr-FR");
            var tests = new (string test1, string test2, string result)[]
            {
                // (-∞,10] ∩ [5,+∞) = [5,10]
                ("∞-10", "5-∞", "5-10"),
                // (-∞,+∞) ∩ [3,7] = [3,7]
                ("∞-∞", "3-7", "3-7"),
                // (-∞,5] ∩ (-∞,10] = (-∞,5]
                ("∞-5", "∞-10", "∞-5"),
                // [3,+∞) ∩ [7,+∞) = [7,+∞)
                ("3-∞", "7-∞", "7-∞"),
            };

            foreach (var test in tests)
            {
                var r1 = new IntRange<int>(test.test1, culture);
                var r2 = new IntRange<int>(test.test2, culture);
                Assert.AreEqual(test.result, (r1 & r2).ToString(culture), $"({test.test1}) & ({test.test2})");
                Assert.AreEqual(test.result, (r2 & r1).ToString(culture), $"({test.test2}) & ({test.test1}) (commuted)");
            }
        }

        [TestMethod]
        public void IntRangeExceptTest()
        {
            var tests = new (string test1, string test2, string result)[] {
                ("1", "3", "1"),
                ("1", "2", "1"),
                ("1", "1", ""),
                ("1-2", "3", "1-2"),
                ("1-2", "3-4", "1-2"),
                ("1-5", "3", "1-2;4-5"),
                ("1-5", "3-5", "1-2"),
                ("1-5", "2;4", "1;3;5"),
                ("1-5;7-9", "2;4;8", "1;3;5;7;9"),
                ("1-5;7-9", "4-7", "1-3;8-9"),
                ("1-5;7-9", "4-9", "1-3"),
                ("1-5;7-9", "1-7", "8-9"),
            };

            foreach (var test in tests)
            {
                var range1 = new IntRange<int>(test.test1, CultureInfo.GetCultureInfo("fr-FR"));
                var range2 = new IntRange<int>(test.test2, CultureInfo.GetCultureInfo("fr-FR"));
                var result = range1 - range2;
                Assert.AreEqual(test.result, result.ToString(CultureInfo.GetCultureInfo("fr-FR")));
            }
        }

        [TestMethod]
        public void IntRangeContainsTest()
        {
            var tests = new (string range, int[] values, bool result)[] {
                ("1", new [] { 1 }, true),
                ("1", new [] { 0, 2 }, false),
                ("1-3", new [] { 1, 2, 3 }, true),
                ("1-3", new [] { 0, 4 }, false),
                ("1-3; 5-7", new [] { 1, 2, 3, 5, 6, 7 }, true),
                ("1-3; 5-7", new [] { 0, 4, 8 }, false),
                ("1; 5-7", new [] { 1, 5, 6, 7 }, true),
                ("1; 5-7", new [] { 0, 2,3, 4, 8 }, false),
            };

            foreach (var test in tests)
            {
                var range = new IntRange<int>(test.range, CultureInfo.GetCultureInfo("fr-FR"));
                foreach (var value in test.values)
                {
                    Assert.AreEqual(test.result, range.Contains(value), $"{value} {(test.result ? "n'a pas" : "a")} été trouvé dans {range}");
                }
            }
        }

        [TestMethod]
        public void IntRangeToArrayTest()
        {
            var comparer = EnumerableEqualityComparer<int>.Default;

            var tests = new (string range, int[] result)[] {
                ("1", new [] { 1 }),
                ("1-3", new [] { 1, 2, 3 }),
                ("1-3; 5-7", new [] { 1, 2, 3, 5, 6, 7 }),
                ("1; 5-7", new [] { 1, 5, 6, 7 }),
            };

            foreach (var test in tests)
            {
                var range = new IntRange<int>(test.range, CultureInfo.GetCultureInfo("fr-FR"));
                var result = range.ToArray();
                Assert.IsTrue(comparer.Equals(test.result, result), $"{{{string.Join(",", result)}}} est différent de {{{string.Join(",", test.result)}}}");
            }
        }

        [TestMethod]
        public void SimpleRangeCompareToObjectFollowsIComparableContractTest()
        {
            // SimpleRange is a private nested type; reach it via reflection to verify its
            // non-generic IComparable.CompareTo(object) follows the standard .NET contract
            // (positive for null, ArgumentException for an incompatible type) instead of
            // throwing NotImplementedException.
            var nestedOpen = typeof(IntRange<>).GetNestedType("SimpleRange", BindingFlags.NonPublic);
            var simpleRangeType = nestedOpen.MakeGenericType(typeof(int));
            var ctor = simpleRangeType.GetConstructor(new[] { typeof(int?), typeof(int?) });
            var compareTo = simpleRangeType.GetMethod("CompareTo", new[] { typeof(object) });

            object range = ctor.Invoke(new object[] { 1, 5 });

            int nullResult = (int)compareTo.Invoke(range, new object[] { null })!;
            Assert.IsTrue(nullResult > 0, "Comparing to null should return a positive value.");

            var thrown = Assert.ThrowsExactly<TargetInvocationException>(() => compareTo.Invoke(range, new object[] { "not a range" }));
            Assert.IsInstanceOfType(thrown.InnerException, typeof(ArgumentException));

            object smaller = ctor.Invoke(new object[] { 0, 5 });
            int sameTypeResult = (int)compareTo.Invoke(range, new object[] { smaller })!;
            Assert.IsTrue(sameTypeResult > 0, "Comparing to a smaller SimpleRange should return a positive value.");
        }

        /// <summary>
        /// Verifies the parsing and the formatting of negative bounds.
        /// </summary>
        /// <param name="input">The text to parse.</param>
        /// <param name="expected">The expected canonical text.</param>
        [TestMethod]
        [DataRow("-5", "-5")]
        [DataRow("-5--1", "-5--1")]
        [DataRow("-5-3", "-5-3")]
        [DataRow("∞--1", "∞--1")]
        [DataRow("-3-∞", "-3-∞")]
        [DataRow("3;-5--1;0", "-5-0;3")]
        [DataRow("(-5)-(-1)", "-5--1")]
        [DataRow("(-5)--1;(3)", "-5--1;3")]
        [DataRow("-5-( -1 )", "-5--1")]
        [DataRow("(∞)-(-1)", "∞--1")]
        public void IntRangeNegativeBoundsTest(string input, string expected)
        {
            Assert.AreEqual(expected, Parse(input).ToString(FrenchCulture));
        }

        /// <summary>
        /// Verifies the difference with open bounds and with several intervals to remove.
        /// </summary>
        /// <param name="left">The range to subtract from.</param>
        /// <param name="right">The range to remove.</param>
        /// <param name="expected">The expected canonical text.</param>
        [TestMethod]
        [DataRow("∞-5", "0-∞", "∞--1")]
        [DataRow("∞-∞", "5", "∞-4;6-∞")]
        [DataRow("∞-∞", "∞-5", "6-∞")]
        [DataRow("∞-5", "∞-3", "4-5")]
        [DataRow("∞-5", "∞-∞", "")]
        [DataRow("1-∞", "3-∞", "1-2")]
        [DataRow("1-10", "0-2;5", "3-4;6-10")]
        [DataRow("1-10;20-30", "0-2;5;8-22;25", "3-4;6-7;23-24;26-30")]
        public void IntRangeExceptUnboundedTest(string left, string right, string expected)
        {
            Assert.AreEqual(expected, (Parse(left) - Parse(right)).ToString(FrenchCulture));
        }

        /// <summary>
        /// Verifies the complement, and that applying it twice gives the original range.
        /// </summary>
        /// <param name="input">The range to complement.</param>
        /// <param name="expected">The expected canonical text.</param>
        [TestMethod]
        [DataRow("0-∞", "∞--1")]
        [DataRow("∞-5", "6-∞")]
        [DataRow("5", "∞-4;6-∞")]
        [DataRow("0-2;5", "∞--1;3-4;6-∞")]
        [DataRow("∞-∞", "")]
        public void IntRangeComplementTest(string input, string expected)
        {
            IntRange<long> range = Parse(input);

            Assert.AreEqual(expected, (~range).ToString(FrenchCulture));
            Assert.AreEqual(input, (~~range).ToString(FrenchCulture));
        }

        /// <summary>
        /// Verifies that intervals with an open bound are merged with the intervals they touch.
        /// </summary>
        /// <param name="left">The first range.</param>
        /// <param name="right">The second range.</param>
        /// <param name="expected">The expected canonical text.</param>
        [TestMethod]
        [DataRow("∞-5", "6-9", "∞-9")]
        [DataRow("∞-5", "3-∞", "∞-∞")]
        [DataRow("∞-5", "7-9", "∞-5;7-9")]
        [DataRow("6-∞", "1-5", "1-∞")]
        public void IntRangeUnionUnboundedTest(string left, string right, string expected)
        {
            Assert.AreEqual(expected, (Parse(left) | Parse(right)).ToString(FrenchCulture));
            Assert.AreEqual(expected, (Parse(right) | Parse(left)).ToString(FrenchCulture));
        }

        /// <summary>
        /// Verifies that a value after an interval open on the left is searched in the next intervals.
        /// </summary>
        [TestMethod]
        public void IntRangeContainsAfterOpenIntervalTest()
        {
            IntRange<long> range = Parse("∞-5;10-∞");

            Assert.IsTrue(range.Contains(-3));
            Assert.IsFalse(range.Contains(7));
            Assert.IsTrue(range.Contains(12));
        }

        /// <summary>
        /// Verifies the operations at the limits of the type; removing the largest value from an open interval
        /// used to loop forever.
        /// </summary>
        [TestMethod]
        public void IntRangeTypeLimitsTest()
        {
            CultureInfo culture = FrenchCulture;

            Assert.AreEqual("250-254", (new IntRange<byte>("250-∞") - new IntRange<byte>("255")).ToString(culture));
            Assert.AreEqual("1-5", (new IntRange<byte>("∞-5") - new IntRange<byte>("0")).ToString(culture));
            Assert.AreEqual("", (~new IntRange<byte>("0-255")).ToString(culture));
            Assert.AreEqual("0-255", (new IntRange<byte>("0-255") | new IntRange<byte>("3")).ToString(culture));
        }

        /// <summary>
        /// Compares every operation with the same operation on sets of values, for reproducible random ranges
        /// that use open bounds and the limits of the type.
        /// </summary>
        [TestMethod]
        public void IntRangeOperationsMatchSetsTest()
        {
            var random = new Random(20261226);
            for (int i = 0; i < 1000; i++)
            {
                (IntRange<sbyte> left, bool[] leftValues) = NextRange(random);
                (IntRange<sbyte> right, bool[] rightValues) = NextRange(random);

                AssertValues(left, v => leftValues[v], "parse");
                AssertValues(left - right, v => leftValues[v] && !rightValues[v], $"{left} minus {right}");
                AssertValues(left | right, v => leftValues[v] || rightValues[v], $"{left} or {right}");
                AssertValues(left & right, v => leftValues[v] && rightValues[v], $"{left} and {right}");
                AssertValues(left ^ right, v => leftValues[v] != rightValues[v], $"{left} xor {right}");
                AssertValues(~left, v => !leftValues[v], $"not {left}");
            }
        }

        /// <summary>
        /// Verifies that the enumeration ends after the largest value of the type.
        /// </summary>
        [TestMethod]
        public void IntRangeEnumerationAtTypeLimitTest()
        {
            CollectionAssert.AreEqual(new byte[] { 0, 253, 254, 255 }, new IntRange<byte>("0;253-255").Take(10).ToArray());
        }

        /// <summary>
        /// Verifies the example of the documentation.
        /// </summary>
        [TestMethod]
        public void TryParseDocumentationExampleTest()
        {
            Assert.IsTrue(IntRange<int>.TryParse("∞-0, 5 - 10, 42", out IntRange<int> range));
            Assert.IsTrue(range.Contains(-3));
            Assert.AreEqual("1-4,11-41,43-∞", (~range).ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// Verifies the texts accepted by the strict parsing.
        /// </summary>
        /// <param name="input">The text to parse.</param>
        /// <param name="expected">The expected canonical text.</param>
        [TestMethod]
        [DataRow("42", "42")]
        [DataRow("-5", "-5")]
        [DataRow("1-5", "1-5")]
        [DataRow("1 - 5", "1-5")]
        [DataRow("  1-5 ; 7 ", "1-5;7")]
        [DataRow("-5--1", "-5--1")]
        [DataRow("-5 - -1", "-5--1")]
        [DataRow("∞--1", "∞--1")]
        [DataRow("inf-inf", "∞-∞")]
        [DataRow("(-5)-(-1)", "-5--1")]
        [DataRow("-5-(-1)", "-5--1")]
        [DataRow("( -5 ) - ( -1 ) ; (3)", "-5--1;3")]
        [DataRow("(∞)-(-1)", "∞--1")]
        [DataRow("5-∞", "5-∞")]
        [DataRow("3,1|2;10-12", "1-3;10-12")]
        [DataRow("-9223372036854775808-9223372036854775807", "-9223372036854775808-9223372036854775807")]
        public void TryParseValidTest(string input, string expected)
        {
            Assert.IsTrue(IntRange<long>.TryParse(input, out IntRange<long> range));
            Assert.AreEqual(expected, range.ToString(FrenchCulture));
        }

        /// <summary>
        /// Verifies that the strict parsing refuses a text that is not entirely valid.
        /// </summary>
        /// <param name="input">The text to parse.</param>
        [TestMethod]
        [DataRow(null)]
        [DataRow("")]
        [DataRow("  ")]
        [DataRow("abc")]
        [DataRow("1;x;3")]
        [DataRow("1-5x")]
        [DataRow("1;;3")]
        [DataRow("1;")]
        [DataRow(";1")]
        [DataRow("1-")]
        [DataRow("- 5")]
        [DataRow("--5")]
        [DataRow("+5")]
        [DataRow("1 5")]
        [DataRow("1-2-3")]
        [DataRow("5-1")]
        [DataRow("1--5")]
        [DataRow("∞")]
        [DataRow("-∞-5")]
        [DataRow("1.5")]
        [DataRow("(")]
        [DataRow("()")]
        [DataRow("(5")]
        [DataRow("5)")]
        [DataRow("((5))")]
        [DataRow("(1-5)")]
        [DataRow("-(5)")]
        [DataRow("(1)(5)")]
        [DataRow("(∞)")]
        [DataRow("\u0661")]
        [DataRow("9223372036854775808")]
        public void TryParseInvalidTest(string input)
        {
            Assert.IsFalse(IntRange<long>.TryParse(input, out IntRange<long> range));
            Assert.IsNull(range);
        }

        /// <summary>
        /// Verifies that a bound that the type cannot hold is refused.
        /// </summary>
        [TestMethod]
        public void TryParseBoundOutsideTypeTest()
        {
            Assert.IsTrue(IntRange<byte>.TryParse("0-255", out _));
            Assert.IsFalse(IntRange<byte>.TryParse("0-256", out _));
            Assert.IsFalse(IntRange<byte>.TryParse("-1", out _));
        }

        /// <summary>
        /// Verifies that the parsing with a culture reads the text written with this culture, and only its separator.
        /// </summary>
        /// <param name="negativeSign">The negative sign of the culture.</param>
        [TestMethod]
        [DataRow("-")]
        [DataRow("\u2212")]
        [DataRow("\u200E-")]
        public void TryParseCultureTest(string negativeSign)
        {
            var culture = (CultureInfo)FrenchCulture.Clone();
            culture.NumberFormat.NegativeSign = negativeSign;
            string text = Parse("∞--10;-5--1;3;7-∞").ToString(culture);

            Assert.IsTrue(IntRange<long>.TryParse(text, culture, out IntRange<long> range), text);
            Assert.AreEqual(text, range.ToString(culture));
            Assert.IsTrue(IntRange<long>.TryParse("-5--1", culture, out _));
            Assert.IsFalse(IntRange<long>.TryParse("1,2", culture, out _));
            Assert.ThrowsExactly<ArgumentNullException>(() => IntRange<long>.TryParse("1", null, out _));
        }

        /// <summary>
        /// Parses a range of <see cref="long"/> values with the default separators.
        /// </summary>
        /// <param name="input">The text to parse.</param>
        /// <returns>The range.</returns>
        private static IntRange<long> Parse(string input) => new(input);

        /// <summary>
        /// Creates a random range and the values it must contain.
        /// </summary>
        /// <param name="random">The source of random numbers.</param>
        /// <returns>The range and, at the index <c>value - sbyte.MinValue</c>, whether each value is in it.</returns>
        private static (IntRange<sbyte> Range, bool[] Values) NextRange(Random random)
        {
            var values = new bool[256];
            var intervals = new string[random.Next(1, 5)];
            for (int i = 0; i < intervals.Length; i++)
            {
                int first = random.Next(-128, 128);
                int last = random.Next(first, 128);
                bool openStart = random.Next(6) == 0;
                bool openEnd = random.Next(6) == 0;
                if (openStart || random.Next(6) == 0) first = sbyte.MinValue;
                if (openEnd || random.Next(6) == 0) last = sbyte.MaxValue;

                string start = openStart ? "∞" : first.ToString(CultureInfo.InvariantCulture);
                string end = openEnd ? "∞" : last.ToString(CultureInfo.InvariantCulture);
                intervals[i] = $"{start}-{end}";
                System.Array.Fill(values, true, first - sbyte.MinValue, last - first + 1);
            }
            return (new IntRange<sbyte>(string.Join(";", intervals)), values);
        }

        /// <summary>
        /// Asserts that a range contains exactly the expected values.
        /// </summary>
        /// <param name="range">The range to check.</param>
        /// <param name="isExpected">Tells whether the value at the index <c>value - sbyte.MinValue</c> is expected.</param>
        /// <param name="operation">The operation, for the failure message.</param>
        private static void AssertValues(IntRange<sbyte> range, Func<int, bool> isExpected, string operation)
        {
            for (int value = sbyte.MinValue; value <= sbyte.MaxValue; value++)
            {
                bool expected = isExpected(value - sbyte.MinValue);
                Assert.AreEqual(expected, range.Contains((sbyte)value), $"{operation}: {value} in {range}");
                Assert.AreEqual(expected, range.Contains(new System.Numerics.BigInteger(value)), $"{operation}: {value} in {range} (BigInteger)");
            }
        }
    }
}
