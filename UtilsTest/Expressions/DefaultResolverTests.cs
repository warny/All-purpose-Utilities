using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Expressions.Resolvers;

namespace UtilsTest.Expressions;

/// <summary>
/// Tests for the type resolution of <see cref="DefaultResolver"/>.
/// </summary>
[TestClass]
public class DefaultResolverTests
{
    /// <summary>
    /// Verifies that an unknown type is reported as not found in every type syntax.
    /// </summary>
    /// <param name="name">The name to resolve.</param>
    [TestMethod]
    [DataRow("Unknown")]
    [DataRow("Unknown?")]
    [DataRow("Unknown[]")]
    [DataRow("Unknown[,]")]
    [DataRow("List<Unknown>")]
    public void ResolveType_UnknownType_ReturnsNull(string name)
    {
        Assert.IsNull(CreateResolver().ResolveType(name));
    }

    /// <summary>
    /// Verifies that known types are resolved in every type syntax.
    /// </summary>
    [TestMethod]
    public void ResolveType_KnownType_ReturnsType()
    {
        DefaultResolver resolver = CreateResolver();

        Assert.AreEqual(typeof(int?), resolver.ResolveType("int?"));
        Assert.AreEqual(typeof(int[]), resolver.ResolveType("int[]"));
        Assert.AreEqual(typeof(int[,]), resolver.ResolveType("int[,]"));
        Assert.AreEqual(typeof(List<int>), resolver.ResolveType("List<int>"));
    }

    /// <summary>
    /// Creates a resolver that knows the types of the core library.
    /// </summary>
    /// <returns>The resolver.</returns>
    private static DefaultResolver CreateResolver()
        => new(new TypeFinder(new ParserOptions(), ["System", "System.Collections.Generic"], [typeof(int).Assembly]), null);
}
