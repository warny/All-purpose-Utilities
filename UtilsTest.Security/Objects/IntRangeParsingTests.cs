using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Range;

namespace UtilsTest.Security.Objects;

/// <summary>
/// Verifies that the strict parsing of <see cref="IntRange{T}"/> refuses malformed input and gives no partial result.
/// </summary>
[TestClass]
public class IntRangeParsingTests
{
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
    public void TryParseInvalidTest(string? input)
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
}
