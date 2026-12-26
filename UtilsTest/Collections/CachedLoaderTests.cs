using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Collections;

namespace UtilsTest.Collections;

/// <summary>
/// Tests for <see cref="CachedLoader{TKey, TValue}"/>.
/// </summary>
[TestClass]
public class CachedLoaderTests
{
    /// <summary>
    /// Verifies that a cache without a loader reports a missing key every time and stores nothing for it.
    /// </summary>
    [TestMethod]
    public void WithoutLoader_MissingKey_IsReportedAsNotFound()
    {
        var cache = new CachedLoader<string, string>();

        Assert.IsFalse(cache.TryGetValue("missing", out _));
        Assert.IsFalse(cache.TryGetValue("missing", out _));
        Assert.ThrowsExactly<KeyNotFoundException>(() => _ = cache["missing"]);
        Assert.AreEqual(0, cache.Count);
    }

    /// <summary>
    /// Verifies that a cache without a loader returns the values that were stored explicitly.
    /// </summary>
    [TestMethod]
    public void WithoutLoader_StoredKey_IsReturned()
    {
        var cache = new CachedLoader<string, string>();
        cache["key"] = "value";

        Assert.AreEqual("value", cache["key"]);
    }

    /// <summary>
    /// Verifies that a loader is called once per key.
    /// </summary>
    [TestMethod]
    public void WithLoader_MissingKey_IsLoadedOnce()
    {
        int calls = 0;
        var cache = new CachedLoader<int, string>((int key, out string value) => { calls++; value = key.ToString(); return true; });

        Assert.AreEqual("4", cache[4]);
        Assert.AreEqual("4", cache[4]);
        Assert.AreEqual(1, calls);
    }

    /// <summary>
    /// Verifies that a failed load is reported every time and leaves nothing in the cache.
    /// </summary>
    [TestMethod]
    public void WithLoader_FailedLoad_IsNotCached()
    {
        var cache = new CachedLoader<int, string>((int key, out string value) => { value = null; return false; });

        Assert.IsFalse(cache.TryGetValue(4, out _));
        Assert.IsFalse(cache.TryGetValue(4, out _));
        Assert.AreEqual(0, cache.Count);
    }
}
