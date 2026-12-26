using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Utils.Collections;
using Utils.Randomization;

namespace UtilsTest.Lists
{
    [TestClass]
    public class SkipListTests
    {
        private static EnumerableEqualityComparer<int> Comparer { get; } = EnumerableEqualityComparer<int>.Default;

        private static void TestAdd(int threshold, int[] result)
        {
            SkipList<int> list = new SkipList<int>(threshold);
            for (int i = 0; i < result.Length; i++)
            {
                list.Add(result[i]);
            }
            System.Array.Sort(result);

            Assert.IsTrue(Comparer.Equals(result, list), string.Format($"[{string.Join(",", result)}] != [{string.Join(",", list)}]"));
        }

        [TestMethod]
        public void AddTest()
        {
            TestAdd(10, [2, 3, 1]);
        }

        /// <summary>
        /// Verifies that the default comparer rejects a duplicate without making the list unusable.
        /// </summary>
        [TestMethod]
        public void Add_DefaultComparer_RejectsDuplicateAndRemainsUsable()
        {
            SkipList<string> list = new();

            Assert.IsTrue(list.Add("value"));
            Assert.IsFalse(list.Add("value"));
            Assert.AreEqual(1, list.Count);
            CollectionAssert.AreEqual(new[] { "value" }, list.ToArray());
            Assert.IsTrue(list.Contains("value"));
            Assert.IsTrue(list.Remove("value"));
            Assert.AreEqual(0, list.Count);
        }

        /// <summary>
        /// Verifies that distinct values considered equal by a custom comparer are not inserted twice.
        /// </summary>
        [TestMethod]
        public void Add_CustomComparer_RejectsDistinctComparerEqualItem()
        {
            SkipList<string> list = new(StringComparer.OrdinalIgnoreCase);

            Assert.IsTrue(list.Add("abc"));
            Assert.IsFalse(list.Add("ABC"));
            Assert.AreEqual(1, list.Count);
            CollectionAssert.AreEqual(new[] { "abc" }, list.ToArray());
            Assert.IsTrue(list.Contains("ABC"));
            Assert.IsTrue(list.Remove("ABC"));
            Assert.AreEqual(0, list.Count);
        }

        /// <summary>
        /// Verifies that adding comparer-equal values through <see cref="ICollection{T}"/> preserves uniqueness.
        /// </summary>
        [TestMethod]
        public void ICollectionAdd_RejectsComparerEqualDuplicate()
        {
            SkipList<string> list = new(StringComparer.OrdinalIgnoreCase);
            ICollection<string> collection = list;

            collection.Add("abc");
            collection.Add("ABC");

            Assert.AreEqual(1, collection.Count);
            CollectionAssert.AreEqual(new[] { "abc" }, collection.ToArray());
        }

        [TestMethod]
        public void AddTestWithLevels()
        {
            TestAdd(3, [5, 6, 1, 2, 0, 3, 4, 7]);
        }

        /// <summary>
        /// Verifies insertion and ordering for a large, deterministically shuffled set of unique values.
        /// </summary>
        [TestMethod]
        public void AddTestLargeArray()
        {
            Random rng = new Random(0);
            int[] result = Enumerable.Range(0, 10000).OrderBy(_ => rng.Next()).ToArray();
            TestAdd(5, result);
        }

        private static void TestContains(int threshold, int[] result)
        {
            SkipList<int> list = new SkipList<int>(threshold);
            for (int i = 0; i < result.Length; i++)
            {
                list.Add(result[i]);
            }
            System.Array.Sort(result);

            foreach (var item in result)
            {
                bool test = list.Contains(item);
                if (!test) Debugger.Break();
                Assert.IsTrue(test, $"{item} was not found");
            }
        }


        [TestMethod]
        public void ContainsTest()
        {
            TestContains(10, [3, 1, 2]);
        }

        [TestMethod]
        public void ContainsTestWithLevels()
        {
            TestContains(3, [5, 6, 1, 2, 0, 3, 4, 7]);
        }


        [TestMethod]
        public void ContainsTestLargeArray()
        {
            const int ShuffleSeed = 20_260_914;
            Random rng = new Random(ShuffleSeed);
            int[] result = Enumerable.Range(0, 10_000).OrderBy(_ => rng.Next()).ToArray();
            TestContains(5, result);

        }

        private static void TestRemove(int threshold, int[] result)
        {
            SkipList<int> list = new SkipList<int>(threshold);
            for (int i = 0; i < result.Length; i++)
            {
                list.Add(result[i]);
            }

            foreach (var item in result)
            {
                Assert.IsTrue(list.Remove(item));
            }

            foreach (var item in result)
            {
                Assert.IsFalse(list.Contains(item));
            }
        }

        [TestMethod]
        public void RemoveTest()
        {
            TestRemove(10, [1, 2, 3]);
            TestRemove(10, [3, 2, 1]);
            TestRemove(10, [3, 1, 2]);
            TestRemove(10, [2, 1, 3]);
            TestRemove(10, [2, 3, 1]);
            TestRemove(10, [1, 3, 2]);
        }

        [TestMethod]
        public void RemoveTestWithLevels()
        {
            TestRemove(3, [5, 6, 1, 2, 0, 3, 4, 7]);
        }

        [TestMethod]
        public void RemoveTestLargeArray()
        {
            const int ShuffleSeed = 20_260_914;
            Random rng = new Random(ShuffleSeed);
            int[] result = Enumerable.Range(0, 1_000).OrderBy(_ => rng.Next()).ToArray();
            TestRemove(5, result);
        }

        [TestMethod]
        public void AddBeforeFirstWithLevels_MaintainsStructure()
        {
            SkipList<int> list = new(2);
            foreach (var v in new[] { 5, 6, 7, 8 }) list.Add(v);
            list.Add(1);
            list.Add(0);
            CollectionAssert.AreEqual(new[] { 0, 1, 5, 6, 7, 8 }, list.ToArray());
        }

        [TestMethod]
        public void RemoveFirstElementWithUpLinks_MaintainsStructure()
        {
            SkipList<int> list = new(2);
            foreach (var v in new[] { 1, 2, 3, 4, 5, 6 }) list.Add(v);
            Assert.IsTrue(list.Remove(1));
            Assert.AreEqual(5, list.Count);
            CollectionAssert.AreEqual(new[] { 2, 3, 4, 5, 6 }, list.ToArray());
            list.Add(0);
            Assert.IsTrue(list.Contains(0));
            CollectionAssert.AreEqual(new[] { 0, 2, 3, 4, 5, 6 }, list.ToArray());
        }

        [TestMethod]
        public void RemoveLastElementWithUpLinks_MaintainsStructure()
        {
            SkipList<int> list = new(2);
            foreach (var v in new[] { 1, 2, 3, 4, 5, 6 }) list.Add(v);
            Assert.IsTrue(list.Remove(6));
            Assert.AreEqual(5, list.Count);
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 5 }, list.ToArray());
            list.Add(7);
            Assert.IsTrue(list.Contains(7));
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 5, 7 }, list.ToArray());
        }

        [TestMethod]
        public void AddAndContains_WithSmallThreshold_NoSkipNodeBeyondEnd()
        {
            SkipList<int> list = new(2);
            int[] values = [10, 20, 30, 40, 50];
            foreach (var v in values) list.Add(v);
            foreach (var v in values) Assert.IsTrue(list.Contains(v));
            CollectionAssert.AreEqual(values, list.ToArray());
        }

    }
}
