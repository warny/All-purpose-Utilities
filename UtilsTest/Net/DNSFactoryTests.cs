using System;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Net.DNS;
using Utils.Net.DNS.RFC1035;

namespace UtilsTest.Net;

/// <summary>
/// Tests for the constructors of <see cref="DNSFactory"/>.
/// </summary>
[TestClass]
public class DNSFactoryTests
{
    /// <summary>
    /// Verifies that a factory built from types resolves the records they declare.
    /// </summary>
    [TestMethod]
    public void FromTypes_ResolvesRecords()
    {
        AssertResolvesMX(new DNSFactory(new Type[] { typeof(MX), typeof(MX) }));
    }

    /// <summary>
    /// Verifies that a factory built from assemblies resolves the records they declare.
    /// </summary>
    [TestMethod]
    public void FromAssemblies_ResolvesRecords()
    {
        AssertResolvesMX(new DNSFactory(new Assembly[] { typeof(MX).Assembly }));
    }

    /// <summary>
    /// Verifies that combined factories keep the types and the records of each of them.
    /// </summary>
    [TestMethod]
    public void Combined_KeepsTypesAndRecords()
    {
        var factory = new DNSFactory(new Type[] { typeof(MX) }) + new DNSFactory(new Type[] { typeof(TXT) });

        AssertResolvesMX(factory);
        CollectionAssert.AreEquivalent(new[] { typeof(MX), typeof(TXT) }, new System.Collections.Generic.List<Type>(factory.DNSTypes));
    }

    /// <summary>
    /// Asserts that the MX record is found by name and by identifier.
    /// </summary>
    /// <param name="factory">The factory to check.</param>
    private static void AssertResolvesMX(DNSFactory factory)
    {
        ushort id = factory.GetClassId(DNSClassId.IN, "MX");

        Assert.AreEqual(typeof(MX), factory.GetDNSType(DNSClassId.IN, id));
        Assert.AreEqual("MX", factory.GetClassName(DNSClassId.IN, id));
    }
}
