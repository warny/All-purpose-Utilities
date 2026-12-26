using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Net.DNS;
using Utils.Net.DNS.RFC1035;
using Utils.Net.DNS.RFC4034;

namespace UtilsTest.Net;

/// <summary>
/// Tests for <see cref="DNSElementsComparer"/>.
/// </summary>
[TestClass]
public class DNSElementsComparerTests
{
    /// <summary>
    /// Verifies that a difference in a member declared before an array is not forgotten when the arrays are equal.
    /// </summary>
    [TestMethod]
    public void Equals_DifferenceBeforeAnArray_IsDetected()
    {
        var first = new DS { KeyTag = 1, Digest = [1, 2, 3] };
        var second = new DS { KeyTag = 2, Digest = [1, 2, 3] };

        Assert.IsFalse(DNSElementsComparer.Default.Equals(first, second));
    }

    /// <summary>
    /// Verifies that arrays are compared by content and length.
    /// </summary>
    [TestMethod]
    public void Equals_Arrays_ComparesContent()
    {
        var reference = new DS { KeyTag = 1, Digest = [1, 2, 3] };

        Assert.IsTrue(DNSElementsComparer.Default.Equals(reference, new DS { KeyTag = 1, Digest = [1, 2, 3] }));
        Assert.IsFalse(DNSElementsComparer.Default.Equals(reference, new DS { KeyTag = 1, Digest = [1, 2, 4] }));
        Assert.IsFalse(DNSElementsComparer.Default.Equals(reference, new DS { KeyTag = 1, Digest = [1, 2] }));
        Assert.IsFalse(DNSElementsComparer.Default.Equals(reference, new DS { KeyTag = 1 }));
    }

    /// <summary>
    /// Verifies that equal elements holding an array have the same hash code.
    /// </summary>
    [TestMethod]
    public void GetHashCode_WithArray_IsConsistentWithEquals()
    {
        var comparer = DNSElementsComparer.Default;
        int expected = comparer.GetHashCode(new DS { KeyTag = 1, Digest = [1, 2, 3] });

        Assert.AreEqual(expected, comparer.GetHashCode(new DS { KeyTag = 1, Digest = [1, 2, 3] }));
        Assert.AreNotEqual(expected, comparer.GetHashCode(new DS { KeyTag = 1, Digest = [1, 2, 4] }));
    }

    /// <summary>
    /// Verifies that members left unset are equal and can be hashed.
    /// </summary>
    [TestMethod]
    public void UnsetMembers_AreEqualAndHashable()
    {
        var comparer = DNSElementsComparer.Default;

        Assert.IsTrue(comparer.Equals(new DS(), new DS()));
        Assert.AreEqual(comparer.GetHashCode(new DS()), comparer.GetHashCode(new DS()));
        Assert.AreEqual(comparer.GetHashCode(new TXT()), comparer.GetHashCode(new TXT()));
    }
}
