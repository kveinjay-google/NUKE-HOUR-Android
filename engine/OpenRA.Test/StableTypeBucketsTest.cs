using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class StableTypeBucketsTest
	{
		sealed class First { }
		sealed class Second { }
		static object Create()
		{
			var type = typeof(Game).Assembly.GetType("OpenRA.Support.StableTypeBuckets`1");
			Assert.That(type, Is.Not.Null, "The reusable grouping implementation must exist before integration.");
			return Activator.CreateInstance(type.MakeGenericType(typeof(object)));
		}

		static IReadOnlyList<List<object>> Build(object buckets, IReadOnlyList<object> input) =>
			(IReadOnlyList<List<object>>)buckets.GetType().GetMethod("Build").Invoke(buckets,
				new object[] { input, (Func<object, Type>)(item => item.GetType()) });

		[Test]
		public void MatchesLinqFirstSeenTypeOrderAndWithinTypeOrder()
		{
			var a = new First(); var b = new Second(); var c = new First();
			var d = new object(); var e = new Second();
			var input = new object[] { a, b, c, d, e };
			var buckets = Create();
			Assert.That(Build(buckets, input).SelectMany(group => group),
				Is.EqualTo(input.GroupBy(item => item.GetType()).SelectMany(group => group)));
			Assert.That(Build(buckets, input.Reverse().ToArray()).SelectMany(group => group),
				Is.EqualTo(input.Reverse().GroupBy(item => item.GetType()).SelectMany(group => group)));
		}

		[Test]
		public void EmptyRebuildClearsOldGroupsAndCanIntroduceNewTypes()
		{
			var buckets = Create();
			Build(buckets, new object[] { new First(), new Second() });
			Assert.That(Build(buckets, Array.Empty<object>()), Is.Empty);
			Assert.That(Build(buckets, new object[] { "new", new object() }).Count, Is.EqualTo(2));
		}

		[Test]
		public void ClearReleasesItemsFromRetainedBuckets()
		{
			var buckets = Create();
			var groups = Build(buckets, new object[] { new First(), new Second() });
			var retained = groups.ToArray();
			buckets.GetType().GetMethod("Clear").Invoke(buckets, null);
			Assert.That(groups, Is.Empty);
			Assert.That(retained.All(group => group.Count == 0), Is.True);
		}

		[Test]
		public void SelectorFailureClearsPartiallyBuiltGroupsAndAllowsReuse()
		{
			var buckets = Create();
			var prior = Build(buckets, new object[] { new First(), new Second() }).ToArray();
			Func<object, Type> throwing = item => item is Second ? throw new InvalidOperationException("fixture") : item.GetType();
			Assert.That(() => buckets.GetType().GetMethod("Build").Invoke(buckets,
				new object[] { new object[] { new First(), new Second() }, throwing }), Throws.TypeOf<TargetInvocationException>());
			Assert.That(prior.All(group => group.Count == 0), Is.True);
			Assert.That(Build(buckets, new object[] { new Second() }).Count, Is.EqualTo(1));
		}

		[Test]
		public void WarmBuildAndClearDoNotAllocatePerFrame()
		{
			var buckets = Create();
			var build = (Func<IReadOnlyList<object>, Func<object, Type>, IReadOnlyList<List<object>>>)
				buckets.GetType().GetMethod("Build").CreateDelegate(typeof(Func<IReadOnlyList<object>, Func<object, Type>, IReadOnlyList<List<object>>>), buckets);
			var clear = (Action)buckets.GetType().GetMethod("Clear").CreateDelegate(typeof(Action), buckets);
			var input = Enumerable.Range(0, 128).Select(i => i % 2 == 0 ? (object)new First() : new Second()).ToArray();
			Func<object, Type> selector = item => item.GetType();
			for (var i = 0; i < 200; i++) { build(input, selector); clear(); }
			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 1000; i++) { build(input, selector); clear(); }
			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			TestContext.Progress.WriteLine($"Warm grouping: {allocated} bytes / 1000 frames.");
			Assert.That(allocated, Is.EqualTo(0));
		}
	}
}
