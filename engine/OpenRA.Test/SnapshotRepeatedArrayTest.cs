using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using NUnit.Framework;
using OpenRA.Saves;

namespace OpenRA.Test
{
	[TestFixture]
	public class SnapshotRepeatedArrayTest
	{
		enum Phase : byte { Empty, Ready }
		struct Detail { public string Text; public Phase Phase; }
		struct Cell { public Detail Detail; public State Reference; public int Count; }
		sealed class State
		{
			public int Count;
			public override bool Equals(object other) => other is State state && state.Count == Count;
			public override int GetHashCode() => Count;
		}

		sealed class Binding : ISnapshotExternalReferences
		{
			public readonly State Original = new State { Count = 17 };
			public readonly State Replacement = new State { Count = 42 };
			public bool TryGetKey(object value, out string key)
			{
				key = ReferenceEquals(value, Original) ? "state" : null;
				return key != null;
			}
			public object Resolve(string key) => key == "state" ? Replacement : throw new InvalidOperationException();
		}

		static SnapshotField[] Fields(Type type) => type.GetFields(BindingFlags.Instance | BindingFlags.Public)
			.Select(field => new SnapshotField(field.Name, field)).ToArray();

		static SnapshotTypeRegistry Registry(Action allocate = null)
		{
			var registry = new SnapshotTypeRegistry();
			registry.RegisterEnum(typeof(Phase), "phase");
			registry.RegisterStruct(typeof(Detail), "detail", 1, Fields(typeof(Detail)));
			registry.RegisterStruct(typeof(Cell), "cell", 1, Fields(typeof(Cell)));
			registry.RegisterObject(typeof(State), "state", 1, Fields(typeof(State)));
			registry.RegisterArray(typeof(Cell[]), "cells", 1, (lengths, lower) =>
			{
				allocate?.Invoke();
				return new Cell[lengths[0]];
			});
			registry.RegisterArray<State>("states");
			registry.RegisterArray<object>("objects");
			registry.RegisterArray<string>("strings");
			return registry;
		}

		static Dictionary<string, object> Roots(object value) => new Dictionary<string, object> { ["world"] = value };

		[Test]
		public void RepeatedInlineStructsPreserveEveryFieldAndSharedReference()
		{
			var shared = new State { Count = 71 };
			var original = Enumerable.Range(0, 128).Select(index => new Cell
			{
				Detail = new Detail { Text = index < 64 ? "矿石" : "资源", Phase = Phase.Ready },
				Reference = shared,
				Count = index < 64 ? 13 : 29
			}).ToArray();
			var codec = new SnapshotGraphCodec(Registry());
			var bytes = codec.Capture(Roots(original));
			var record = SnapshotWireTestFormat.Parse(bytes)["objects"][0];
			Assert.That(record["runs"].AsArray().Count, Is.EqualTo(2));
			Assert.That(record["items"], Is.Null);
			var restored = (Cell[])codec.Restore(bytes)["world"];
			Assert.That(restored, Is.EqualTo(original));
			Assert.That(restored.All(value => ReferenceEquals(value.Reference, restored[0].Reference)), Is.True);
			Assert.That(restored[0].Reference, Is.Not.SameAs(shared));
			restored[0].Detail.Text = "changed";
			Assert.That(restored[1].Detail.Text, Is.EqualTo("矿石"));
		}

		[Test]
		public void RuntimeEqualityDoesNotMergeDistinctObjectIdentities()
		{
			var first = new State { Count = 17 };
			var second = new State { Count = 17 };
			var original = Enumerable.Repeat(first, 32).Concat(Enumerable.Repeat(second, 32)).ToArray();
			var codec = new SnapshotGraphCodec(Registry());
			var bytes = codec.Capture(Roots(original));
			Assert.That(SnapshotWireTestFormat.Parse(bytes)["objects"][0]["runs"].AsArray().Count, Is.EqualTo(2));
			var restored = (State[])codec.Restore(bytes)["world"];
			Assert.That(restored[0], Is.SameAs(restored[31]));
			Assert.That(restored[32], Is.SameAs(restored[63]));
			Assert.That(restored[0], Is.Not.SameAs(restored[32]));
		}

		[Test]
		public void RepeatedReferencesRetainCyclesAndExternalBindings()
		{
			var original = new object[64];
			var binding = new Binding();
			for (var index = 0; index < 32; index++)
				original[index] = original;
			for (var index = 32; index < 64; index++)
				original[index] = binding.Original;
			var codec = new SnapshotGraphCodec(Registry());
			var restored = (object[])codec.Restore(codec.Capture(Roots(original), binding), binding)["world"];
			Assert.That(restored.Take(32).All(value => ReferenceEquals(value, restored)), Is.True);
			Assert.That(restored.Skip(32).All(value => ReferenceEquals(value, binding.Replacement)), Is.True);
		}

		[Test]
		public void RunsPreserveSignedZeroAndNanPayloads()
		{
			var bits = new[] { 0L, long.MinValue, unchecked((long)0xfff8000000000037) };
			var original = bits.SelectMany(value => Enumerable.Repeat((object)BitConverter.Int64BitsToDouble(value), 32)).ToArray();
			var codec = new SnapshotGraphCodec(Registry());
			var bytes = codec.Capture(Roots(original));
			Assert.That(SnapshotWireTestFormat.Parse(bytes)["objects"][0]["runs"].AsArray().Count, Is.EqualTo(3));
			var restored = (object[])codec.Restore(bytes)["world"];
			Assert.That(restored.Select(value => BitConverter.DoubleToInt64Bits((double)value)),
				Is.EqualTo(bits.SelectMany(value => Enumerable.Repeat(value, 32))));
		}

		[Test]
		public void RepeatedMatrixRetainsNegativeAndNonzeroLowerBounds()
		{
			var registry = Registry();
			registry.RegisterArray(typeof(string[,]), "matrix", 1, (lengths, lower) => Array.CreateInstance(typeof(string), lengths, lower));
			var original = Array.CreateInstance(typeof(string), new[] { 8, 8 }, new[] { -4, 7 });
			for (var row = -4; row < 4; row++)
				for (var column = 7; column < 15; column++)
					original.SetValue(row < 0 ? "upper" : "lower", row, column);
			var codec = new SnapshotGraphCodec(registry);
			var bytes = codec.Capture(Roots(original));
			Assert.That(SnapshotWireTestFormat.Parse(bytes)["objects"][0]["runs"].AsArray().Count, Is.EqualTo(2));
			var restored = (Array)codec.Restore(bytes)["world"];
			Assert.That(restored.GetLowerBound(0), Is.EqualTo(-4));
			Assert.That(restored.GetLowerBound(1), Is.EqualTo(7));
			Assert.That(restored, Is.EqualTo(original));
		}

		[Test]
		public void ArraysWithoutUsefulRunsKeepOrdinaryItems()
		{
			var original = Enumerable.Range(0, 64).Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray();
			var codec = new SnapshotGraphCodec(Registry());
			var bytes = codec.Capture(Roots(original));
			Assert.That(SnapshotWireTestFormat.Parse(bytes)["objects"][0]["items"].AsArray().Count, Is.EqualTo(64));
			Assert.That((string[])codec.Restore(bytes)["world"], Is.EqualTo(original));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void LegacyItemsRemainReadableInBothStorageEncodings(bool legacyJson)
		{
			var codec = new SnapshotGraphCodec(Registry());
			var document = SnapshotWireTestFormat.Parse(codec.Capture(Roots(new string[1])));
			var record = document["objects"][0];
			record["lengths"][0] = 64;
			var items = new JsonArray();
			for (var index = 0; index < 64; index++)
				items.Add(new JsonObject { ["kind"] = "null" });
			record["items"] = items;
			var bytes = legacyJson ? Encoding.UTF8.GetBytes(document.ToJsonString()) : SnapshotWireTestFormat.Write(document);
			Assert.That((string[])codec.Restore(bytes)["world"], Is.EqualTo(new string[64]));
		}

		[Test]
		public void CompressedRunsStillChargeEveryNestedValueBeforeFactories()
		{
			var allocations = 0;
			var registry = Registry(() => allocations++);
			var original = new Cell[64];
			var limits = new SnapshotLimits { MaxValues = 449, MaxJsonTokens = 300, MaxDepth = 4 };
			var codec = new SnapshotGraphCodec(registry, limits);
			var bytes = codec.Capture(Roots(original));
			Assert.That((Cell[])codec.Restore(bytes)["world"], Is.EqualTo(original));
			allocations = 0;
			foreach (var bounded in new[]
			{
				new SnapshotLimits { MaxValues = 448 },
				new SnapshotLimits { MaxDepth = 3 },
				new SnapshotLimits { MaxCollectionItems = 63 },
				new SnapshotLimits { MaxTotalItems = 63 }
			})
			{
				Assert.Throws<InvalidDataException>(() => new SnapshotGraphCodec(registry, bounded).Capture(Roots(original)));
				Assert.Throws<InvalidDataException>(() => new SnapshotGraphCodec(registry, bounded).Restore(bytes));
			}
			Assert.That(allocations, Is.Zero);
		}

		[TestCase("zero")]
		[TestCase("negative")]
		[TestCase("overflow")]
		[TestCase("incomplete")]
		[TestCase("missing-value")]
		[TestCase("extra-value")]
		[TestCase("wrong-shape")]
		[TestCase("wrong-count-type")]
		[TestCase("mixed-items")]
		[TestCase("mixed-packed")]
		[TestCase("unknown-kind")]
		public void MalformedRunsFailBeforeArrayFactories(string mutation)
		{
			var allocations = 0;
			var codec = new SnapshotGraphCodec(Registry(() => allocations++));
			var document = SnapshotWireTestFormat.Parse(codec.Capture(Roots(new Cell[64])));
			var record = document["objects"][0];
			var run = record["runs"][0].AsArray();
			switch (mutation)
			{
				case "zero": run[0] = 0; break;
				case "negative": run[0] = -1; break;
				case "overflow": run[0] = int.MaxValue; break;
				case "incomplete": run[0] = 63; break;
				case "missing-value": run.RemoveAt(1); break;
				case "extra-value": run.Add(null); break;
				case "wrong-shape": record["runs"][0] = new JsonObject(); break;
				case "wrong-count-type": run[0] = "64"; break;
				case "mixed-items": record["items"] = new JsonArray(); break;
				case "mixed-packed": record["packed"] = new JsonObject(); break;
				case "unknown-kind": run[1]["kind"] = "unknown"; break;
			}
			Assert.Throws<InvalidDataException>(() => codec.Restore(SnapshotWireTestFormat.Write(document)));
			Assert.That(allocations, Is.Zero);
		}
	}
}
