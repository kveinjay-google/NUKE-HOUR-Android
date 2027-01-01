using System;
using System.Collections.Generic;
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
	public class SnapshotPackedArrayTest
	{
		struct Mask { public ulong Bits; }
		enum Flags : byte { Empty, Occupied = 128 }
		struct CellCache { public Mask Immovable; public Mask Crushable; public Flags Flags; }
		struct Numbers { public double Double; public float Single; public decimal Decimal; public bool Boolean; public char Character; }
		sealed class ValueBinding : ISnapshotExternalReferences
		{
			readonly Predicate<object> matches;
			readonly object replacement;
			public ValueBinding(Predicate<object> matches, object replacement)
			{
				this.matches = matches;
				this.replacement = replacement;
			}
			public bool TryGetKey(object value, out string key)
			{
				key = matches(value) ? "bound-value" : null;
				return key != null;
			}
			public object Resolve(string key) => key == "bound-value" ? replacement : throw new InvalidOperationException();
		}

		static SnapshotField[] Fields(Type type) => type.GetFields(BindingFlags.Instance | BindingFlags.Public)
			.Select(field => new SnapshotField("field-identity-000000000000-" + field.Name, field)).ToArray();

		static SnapshotTypeRegistry Registry()
		{
			var registry = new SnapshotTypeRegistry();
			registry.RegisterStruct(typeof(Mask), "mask-identity-000000000000", 1, Fields(typeof(Mask)));
			registry.RegisterStruct(typeof(CellCache), "cache-identity-000000000000", 1, Fields(typeof(CellCache)));
			registry.RegisterEnum(typeof(Flags), "flags-identity-000000000000");
			registry.RegisterStruct(typeof(Numbers), "numbers", 1, Fields(typeof(Numbers)));
			registry.RegisterArray<CellCache>("cell-cache-array");
			registry.RegisterArray<Numbers?>("nullable-numbers-array");
			registry.RegisterArray<object>("object-array");
			return registry;
		}

		static Dictionary<string, object> Roots(object value) => new Dictionary<string, object> { ["world"] = value };

		[TestCase(false)]
		[TestCase(true)]
		public void RepeatedPackedTypeStillChecksEveryNestedLayout(bool legacy)
		{
			var codec = new SnapshotGraphCodec(Registry());
			var original = new object[] { new CellCache[1], new CellCache[2] };
			var json = SnapshotWireTestFormat.Parse(codec.Capture(Roots(original)));
			var records = json["objects"].AsArray().Where(record => record["packed"] != null).ToArray();
			Assert.That(records.Length, Is.EqualTo(2));
			byte[] Encode() => legacy ? Encoding.UTF8.GetBytes(json.ToJsonString()) : SnapshotWireTestFormat.Write(json);
			Assert.That(codec.Restore(Encode())["world"], Is.EqualTo(original));

			// Keep the byte width and the entire first record intact. A cached
			// expectation must never cause the next input layout to be trusted.
			var mask = records[1]["packed"]["layout"]["fields"].AsArray().First(field => field["layout"]["fields"] != null);
			mask["layout"]["fields"][0]["layout"]["scalar"] = "i64";
			var corrupt = Encode();
			Assert.Throws<InvalidDataException>(() => codec.Restore(corrupt));
		}

		[Test]
		public void RepeatedPackedReadsAllocateOnlyOneLayoutSerializationPerRecord()
		{
			// Isolate the packed reader from parsing and world allocation. Measure
			// the mandatory input serialization on this runtime as a baseline.
			var registry = Registry();
			var limits = new SnapshotLimits();
			var data = new SnapshotGraphCodec(registry).Capture(Roots(new CellCache[1]));
			var packed = SnapshotWireTestFormat.Parse(data)["objects"][0]["packed"].AsObject();
			var assembly = typeof(SnapshotGraphCodec).Assembly;
			var type = assembly.GetType("OpenRA.Saves.SnapshotPackedArrays", true);
			var reader = Activator.CreateInstance(type, registry, limits);
			var budget = Activator.CreateInstance(assembly.GetType("OpenRA.Saves.SnapshotBudget", true), limits);
			var shape = type.GetMethod("TryShape").Invoke(reader, new object[] { typeof(CellCache), 0 });
			var read = type.GetMethod("Read");
			var args = new object[] { packed, shape, 1, budget, 1 };
			for (var i = 0; i < 8; i++)
				read.Invoke(reader, args);

			const int Iterations = 64;
			var layout = packed["layout"];
			var start = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < Iterations; i++)
				layout.ToJsonString();
			var inputBytes = GC.GetAllocatedBytesForCurrentThread() - start;
			start = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < Iterations; i++)
				read.Invoke(reader, args);
			var readBytes = GC.GetAllocatedBytesForCurrentThread() - start;
			// Allow for reflection, the decoded payload and chunk enumeration.
			Assert.That(readBytes, Is.LessThan(inputBytes + 1024L * Iterations));
		}

		[Test]
		public void KeepsFullMapMovementCachesWithinDefaultSnapshotBudgets()
		{
			var original = new object[20];
			for (var layer = 0; layer < original.Length; layer++)
				original[layer] = Enumerable.Range(0, 12672).Select(index => new CellCache
				{
					Immovable = new Mask { Bits = (ulong)index }, Crushable = new Mask { Bits = ulong.MaxValue - (ulong)index }, Flags = Flags.Occupied
				}).ToArray();
			var codec = new SnapshotGraphCodec(Registry());
			var bytes = codec.Capture(Roots(original));
			Assert.That(bytes.Length, Is.LessThan(8 * 1024 * 1024));
			var restored = (object[])codec.Restore(bytes)["world"];
			for (var layer = 0; layer < original.Length; layer++)
				Assert.That(restored[layer], Is.EqualTo(original[layer]));
		}

		[Test]
		public void PackedNullableValuesRetainNumericBitsAndNulls()
		{
			var original = new Numbers?[32];
			original[17] = new Numbers
			{
				Double = BitConverter.Int64BitsToDouble(unchecked((long)0xfff8000000000037)),
				Single = BitConverter.Int32BitsToSingle(unchecked((int)0x80000000)),
				Decimal = new decimal(1, 2, 3, true, 7), Boolean = true, Character = '\ud800'
			};
			var codec = new SnapshotGraphCodec(Registry());
			var bytes = codec.Capture(Roots(original));
			Assert.That(SnapshotWireTestFormat.Parse(bytes)["objects"][0]["packed"], Is.Not.Null);
			var restored = (Numbers?[])codec.Restore(bytes)["world"];
			Assert.That(restored[0], Is.Null);
			Assert.That(BitConverter.DoubleToInt64Bits(restored[17].Value.Double), Is.EqualTo(BitConverter.DoubleToInt64Bits(original[17].Value.Double)));
			Assert.That(BitConverter.SingleToInt32Bits(restored[17].Value.Single), Is.EqualTo(BitConverter.SingleToInt32Bits(original[17].Value.Single)));
			Assert.That(decimal.GetBits(restored[17].Value.Decimal), Is.EqualTo(decimal.GetBits(original[17].Value.Decimal)));
			Assert.That(restored[17].Value.Boolean, Is.True);
			Assert.That(restored[17].Value.Character, Is.EqualTo('\ud800'));
		}

		[Test]
		public void PackedMatrixRetainsNegativeAndNonzeroLowerBounds()
		{
			var registry = Registry();
			registry.RegisterArray(typeof(CellCache[,]), "matrix", 1,
				(lengths, lower) => Array.CreateInstance(typeof(CellCache), lengths, lower));
			var original = Array.CreateInstance(typeof(CellCache), new[] { 8, 8 }, new[] { -4, 7 });
			for (var row = -4; row < 4; row++)
				for (var column = 7; column < 15; column++)
					original.SetValue(new CellCache { Immovable = new Mask { Bits = (ulong)(row + 4) * 8 + (ulong)column } }, row, column);
			var codec = new SnapshotGraphCodec(registry);
			var bytes = codec.Capture(Roots(original));
			Assert.That(SnapshotWireTestFormat.Parse(bytes)["objects"][0]["packed"], Is.Not.Null);
			var restored = (Array)codec.Restore(bytes)["world"];
			Assert.That(restored.GetLowerBound(0), Is.EqualTo(-4));
			Assert.That(restored.GetLowerBound(1), Is.EqualTo(7));
			Assert.That(restored, Is.EqualTo(original));
		}

		[TestCase("struct")]
		[TestCase("nested-struct")]
		[TestCase("nested-scalar")]
		[TestCase("enum")]
		[TestCase("enum-underlying")]
		public void ValueBindingsWithinArraysRetainOrdinaryGraphSemantics(string kind)
		{
			var original = new CellCache[32];
			original[17] = new CellCache { Immovable = new Mask { Bits = 17 }, Flags = Flags.Occupied };
			var expected = original[17];
			ValueBinding binding;
			switch (kind)
			{
				case "struct":
					binding = new ValueBinding(value => value is CellCache cell && cell.Flags == Flags.Occupied, default(CellCache));
					expected = default;
					break;
				case "nested-struct":
					binding = new ValueBinding(value => value is Mask mask && mask.Bits == 17, default(Mask));
					expected.Immovable = default;
					break;
				case "nested-scalar":
					binding = new ValueBinding(value => value is ulong bits && bits == 17, 0UL);
					expected.Immovable = default;
					break;
				case "enum":
					binding = new ValueBinding(value => value is Flags flags && flags == Flags.Occupied, Flags.Empty);
					expected.Flags = Flags.Empty;
					break;
				default:
					binding = new ValueBinding(value => value is byte flags && flags == (byte)Flags.Occupied, (byte)Flags.Empty);
					expected.Flags = Flags.Empty;
					break;
			}
			var codec = new SnapshotGraphCodec(Registry());
			var bytes = codec.Capture(Roots(original), binding);
			Assert.That(SnapshotWireTestFormat.Parse(bytes)["objects"][0]["packed"], Is.Null);
			var restored = (CellCache[])codec.Restore(bytes, binding)["world"];
			Assert.That(restored[17], Is.EqualTo(expected));
		}

		[Test]
		public void ScalarArrayBindingsRemainExternal()
		{
			var registry = Registry();
			registry.RegisterArray<int>("integers");
			var original = Enumerable.Range(0, 32).ToArray();
			var binding = new ValueBinding(value => value is int number && number == 17, 42);
			var codec = new SnapshotGraphCodec(registry);
			var bytes = codec.Capture(Roots(original), binding);
			Assert.That(SnapshotWireTestFormat.Parse(bytes)["objects"][0]["packed"], Is.Null);
			Assert.That(((int[])codec.Restore(bytes, binding)["world"])[17], Is.EqualTo(42));
		}

		[Test]
		public void FieldProjectionsAreEvaluatedOncePerValue()
		{
			var reads = 0;
			var registry = new SnapshotTypeRegistry();
			registry.RegisterStruct(typeof(Mask), "mask", 1, new[]
			{
				new SnapshotField("bits", typeof(Mask).GetField(nameof(Mask.Bits)), value =>
				{
					reads++;
					return ((Mask)value).Bits + 1;
				})
			});
			registry.RegisterArray<Mask>("masks");
			var codec = new SnapshotGraphCodec(registry);
			var bytes = codec.Capture(Roots(new Mask[32]));
			Assert.That(reads, Is.EqualTo(32));
			Assert.That(SnapshotWireTestFormat.Parse(bytes)["objects"][0]["packed"], Is.Null);
			Assert.That(((Mask[])codec.Restore(bytes)["world"]).All(value => value.Bits == 1), Is.True);
		}

		[TestCase("boolean")]
		[TestCase("decimal-flags")]
		[TestCase("decimal-scale")]
		[TestCase("nullable-flag")]
		[TestCase("nullable-padding")]
		public void RejectsInvalidPackedScalarRepresentationsBeforeArrayAllocation(string mutation)
		{
			var allocations = 0;
			var registry = new SnapshotTypeRegistry();
			registry.RegisterStruct(typeof(Numbers), "numbers", 1, Fields(typeof(Numbers)));
			registry.RegisterArray(typeof(Numbers?[]), "numbers-array", 1, (lengths, lower) =>
				{
					allocations++;
					return new Numbers?[lengths[0]];
				});
			var original = new Numbers?[32];
			original[0] = new Numbers();
			var codec = new SnapshotGraphCodec(registry);
			var json = SnapshotWireTestFormat.Parse(codec.Capture(Roots(original)));
			var chunks = json["objects"][0]["packed"]["chunks"];
			var bytes = Convert.FromBase64String(chunks[0].GetValue<string>());
			switch (mutation)
			{
				case "boolean": bytes[29] = 2; break;
				case "decimal-flags": bytes[25] = 1; break;
				case "decimal-scale": bytes[27] = 29; break;
				case "nullable-flag": bytes[0] = 2; break;
				case "nullable-padding": bytes[33] = 1; break;
			}
			chunks[0] = Convert.ToBase64String(bytes);
			Assert.Throws<InvalidDataException>(() => codec.Restore(Encoding.UTF8.GetBytes(json.ToJsonString())));
			Assert.That(allocations, Is.Zero);
		}

		[TestCase("layout-field")]
		[TestCase("layout-version")]
		[TestCase("truncated-data")]
		[TestCase("extra-data")]
		[TestCase("invalid-base64")]
		[TestCase("bounds")]
		public void RejectsMalformedPackedArrayBeforeFactoryAllocation(string mutation)
		{
			var allocations = 0;
			var registry = Registry();
			registry.RegisterArray(typeof(CellCache[,]), "matrix", 1, (lengths, lower) =>
			{
				allocations++;
				return Array.CreateInstance(typeof(CellCache), lengths, lower);
			});
			var original = Array.CreateInstance(typeof(CellCache), new[] { 8, 8 }, new[] { -4, 7 });
			var codec = new SnapshotGraphCodec(registry);
			var json = SnapshotWireTestFormat.Parse(codec.Capture(Roots(original)));
			var record = json["objects"][0];
			var packed = record["packed"];
			Assert.That(packed, Is.Not.Null);
			switch (mutation)
			{
				case "layout-field": packed["layout"]["fields"][0]["id"] = "changed"; break;
				case "layout-version": packed["layout"]["version"] = 2; break;
				case "truncated-data": packed["chunks"][0] = ""; break;
				case "extra-data": packed["chunks"].AsArray().Add("AAAA"); break;
				case "invalid-base64": packed["chunks"][0] = "?"; break;
				case "bounds": record["lengths"][0] = int.MaxValue; break;
			}
			Assert.Throws<InvalidDataException>(() => codec.Restore(Encoding.UTF8.GetBytes(json.ToJsonString())));
			Assert.That(allocations, Is.Zero);
		}
	}
}
