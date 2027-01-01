using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using NUnit.Framework;
using OpenRA.Mods.Common.Saves;
using OpenRA.Network;
using OpenRA.Saves;

namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public class SnapshotLargeGraphTest
	{
		const int MiB = 1024 * 1024;
		const int PageSize = 256 * 1024;
		const int FirstPage = 12;
		const string Marker = "v2-length|";
		static readonly byte[] LegacyHeader = Encoding.ASCII.GetBytes("ORASNPB\x01");
		static readonly byte[] PagedHeader = Encoding.ASCII.GetBytes("ORASNPB\x02");

		[Test]
		public void PristineContinuationsShareOnlyMetadataAndPreserveIndependentMutation()
		{
			var registry = new SnapshotTypeRegistry();
			SnapshotCollectionContinuation.RegisterState(registry);
			registry.RegisterArray<int>("slots");
			registry.RegisterCollection("dictionary", 1, SnapshotCollectionContinuation.Dictionary<int, int>());
			registry.RegisterCollection("set", 1, SnapshotCollectionContinuation.HashSet<int>());
			var roots = new Dictionary<string, object>();
			for (var i = 0; i < 16; i++)
			{
				roots["dict" + i] = new Dictionary<int, int>();
				roots["set" + i] = new HashSet<int>();
			}

			// 32 collections plus two private descriptors and their slot arrays.
			var codec = new SnapshotGraphCodec(registry, new SnapshotLimits { MaxObjects = 36 });
			var bytes = codec.Capture(roots);
			Assert.That(SnapshotWireTestFormat.Parse(bytes)["objects"].AsArray().Count, Is.EqualTo(36));
			var loaded = codec.Restore(bytes);
			var dict = (Dictionary<int, int>)loaded["dict0"];
			var set = (HashSet<int>)loaded["set0"];
			dict.Add(7, 8);
			set.Add(7);
			Assert.That((Dictionary<int, int>)loaded["dict1"], Is.Empty);
			Assert.That((HashSet<int>)loaded["set1"], Is.Empty);

			var preallocated = (Dictionary<int, int>)loaded["dict2"];
			var capacity = preallocated.EnsureCapacity(30);
			var removed = (HashSet<int>)loaded["set2"];
			removed.Add(4);
			removed.Add(5);
			removed.Remove(4);
			removed.Remove(5);
			var full = new SnapshotGraphCodec(registry);
			var next = full.Restore(full.Capture(loaded));
			Assert.That(((Dictionary<int, int>)next["dict0"])[7], Is.EqualTo(8));
			Assert.That((HashSet<int>)next["set0"], Is.EquivalentTo(new[] { 7 }));
			Assert.That((HashSet<int>)next["set1"], Is.Empty);
			Assert.That(((Dictionary<int, int>)next["dict2"]).EnsureCapacity(0), Is.EqualTo(capacity));
			var restored = (HashSet<int>)next["set2"];
			Assert.That(restored.EnsureCapacity(0), Is.EqualTo(removed.EnsureCapacity(0)));
			var version = typeof(HashSet<int>).GetField("_version", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
			Assert.That(version.GetValue(restored), Is.EqualTo(version.GetValue(removed)));
			foreach (var i in new[] { 6, 7, 8 })
			{
				removed.Add(i);
				restored.Add(i);
			}
			Assert.That(restored.ToArray(), Is.EqualTo(removed.ToArray()));
			Assert.That(codec.Capture(roots), Is.EqualTo(bytes));
		}

		[Test]
		public void CustomGraphTokenLimitsRemainExactForCollectionsAndFieldRecords()
		{
			var roots = new Dictionary<string, object> { ["root"] = new[] { new Entry { Text = "hello" }, new Entry() } };
			var bytes = Codec().Capture(roots);
			var json = SnapshotWireTestFormat.Parse(bytes).ToJsonString();
			var reader = new System.Text.Json.Utf8JsonReader(Encoding.UTF8.GetBytes(json));
			var count = 0;
			while (reader.Read())
				count++;
			var exact = Codec(new SnapshotLimits { MaxJsonTokens = count });
			Assert.That(exact.Capture(roots), Is.EqualTo(bytes));
			Assert.That(((Entry[])exact.Restore(bytes)["root"])[0].Text, Is.EqualTo("hello"));
			var low = Codec(new SnapshotLimits { MaxJsonTokens = count - 1 });
			Assert.Throws<InvalidDataException>(() => low.Capture(roots));
			Assert.Throws<InvalidDataException>(() => low.Restore(bytes));
		}

		sealed class Entry
		{
			public string Text;
			public Entry Next;
		}

		static SnapshotGraphCodec Codec(SnapshotLimits limits = null)
		{
			var registry = new SnapshotTypeRegistry();
			registry.RegisterObject(typeof(Entry), "entry", 1,
				new SnapshotField("text", typeof(Entry).GetField(nameof(Entry.Text))),
				new SnapshotField("next", typeof(Entry).GetField(nameof(Entry.Next))));
			registry.RegisterArray<Entry>("entries");
			return new SnapshotGraphCodec(registry, limits);
		}

		static int ReadInt(byte[] bytes, int offset) => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset, 4));
		static void WriteInt(byte[] bytes, int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset, 4), value);
		static int NextPage(byte[] bytes, int offset) => offset + 8 + ReadInt(bytes, offset + 4);

		sealed class PagedGraph
		{
			public readonly Entry[] Entries = Enumerable.Range(0, 160).Select(_ => new Entry()).ToArray();
			public readonly Dictionary<string, object> Roots;
			public readonly byte[] Bytes;

			public PagedGraph()
			{
				var codec = Codec();
				Roots = new Dictionary<string, object> { ["world"] = Entries };
				for (var i = 0; i < Entries.Length; i++)
					Entries[i].Next = Entries[(i + 1) % Entries.Length];

				// Calibrate on the same 161 records without crossing the automatic paging threshold.
				// Both padding lengths use three-byte varints. Finishing the record count adds
				// one byte to the first page, so split the next length after its first byte.
				Entries[0].Text = new string('p', 32768);
				Entries[1].Text = Marker + new string('界', 130000) + "🚀";
				var small = codec.Capture(Roots);
				Assert.That(small.AsSpan().StartsWith(LegacyHeader), Is.True);
				var start = small.AsSpan().IndexOf(Encoding.ASCII.GetBytes(Marker));
				Assert.That(start, Is.GreaterThan(0));
				Entries[0].Text = new string('p', Entries[0].Text.Length + PageSize + 1 + 2 - start);
				for (var i = 2; i < Entries.Length; i++)
					Entries[i].Text = new string('编', 36000) + i.ToStringInvariant() + "🚀";

				Bytes = codec.Capture(Roots);
				Assert.That(Bytes.AsSpan().StartsWith(PagedHeader), Is.True);
				Assert.That(ReadInt(Bytes, 8), Is.GreaterThan(16 * MiB));
				Assert.That(Bytes.Length, Is.LessThan(16 * MiB));
			}
		}

		readonly Lazy<PagedGraph> fixture = new Lazy<PagedGraph>(() => new PagedGraph());

		[Test]
		public void PagesContainLegacyGraphAndSplitLengthAndUtf8Sequences()
		{
			var graph = fixture.Value;
			var bytes = graph.Bytes;
			var total = 0;
			var offset = FirstPage;
			var first = new List<byte[]>();
			while (offset < bytes.Length)
			{
				var raw = ReadInt(bytes, offset);
				var packed = ReadInt(bytes, offset + 4);
				var next = NextPage(bytes, offset);
				Assert.That(next, Is.InRange(offset + 9, bytes.Length));
				if (next == bytes.Length)
					Assert.That(raw, Is.InRange(1, PageSize));
				else
					Assert.That(raw, Is.EqualTo(offset == FirstPage ? PageSize + 1 : PageSize));
				var page = new byte[raw];
				Assert.That(BrotliDecoder.TryDecompress(bytes.AsSpan(offset + 8, packed), page, out var written), Is.True);
				Assert.That(written, Is.EqualTo(raw));
				if (first.Count < 3)
					first.Add(page);
				offset = next;
				total += raw;
			}

			Assert.That(total, Is.EqualTo(ReadInt(bytes, 8)));
			Assert.That(first[0].AsSpan().StartsWith(LegacyHeader), Is.True);
			var length = (Encoding.UTF8.GetByteCount(graph.Entries[1].Text) << 1) | 1;
			Assert.That(first[0][^1], Is.EqualTo((length & 127) | 128));
			Assert.That(first[1][0], Is.EqualTo(((length >> 7) & 127) | 128));
			Assert.That(first[1][1], Is.EqualTo(length >> 14));
			Assert.That(first[1].AsSpan(2).StartsWith(Encoding.ASCII.GetBytes(Marker)), Is.True);
			Assert.That(new[] { first[1][^1], first[2][0], first[2][1] }, Is.EqualTo(Encoding.UTF8.GetBytes("界")));
		}

		[Test]
		public void IndexedReadsSeekAcrossPagesWithoutDependingOnCallerBuffer()
		{
			var graph = fixture.Value;
			var copy = (byte[])graph.Bytes.Clone();
			var wire = typeof(SnapshotGraphCodec).Assembly.GetType("OpenRA.Saves.SnapshotWireCodec", true);
			var document = wire.GetMethod("IndexGraph").Invoke(null, new object[] { copy, new SnapshotLimits(), null, null });
			var read = document.GetType().GetMethod("ReadRecord").CreateDelegate<Func<int, JsonObject>>(document);
			Array.Clear(copy, 0, copy.Length);
			foreach (var index in new[] { 159, 1, 80, 0, 159, 2, 1, 0 })
			{
				var record = read(index + 1); // Record zero is the array.
				var text = record["fields"][0]["value"]["value"].GetValue<string>();
				Assert.That(text == graph.Entries[index].Text, Is.True, "Entry " + index);
			}
		}

		[Test]
		public void RestoresAndResavesEveryEntryAndCyclicReference()
		{
			var graph = fixture.Value;
			var codec = Codec();
			var bytes = graph.Bytes;
			for (var pass = 0; pass < 2; pass++)
			{
				var restored = codec.Restore(bytes);
				var entries = (Entry[])restored["world"];
				Assert.That(entries.Length, Is.EqualTo(graph.Entries.Length));
				for (var i = 0; i < entries.Length; i++)
				{
					Assert.That(entries[i].Text == graph.Entries[i].Text, Is.True, "Entry " + i);
					Assert.That(entries[i].Next, Is.SameAs(entries[(i + 1) % entries.Length]));
				}

				bytes = codec.Capture(restored);
				Assert.That(bytes.AsSpan().SequenceEqual(graph.Bytes), Is.True);
			}
		}

		[Test]
		public void PagedAndLegacyEncodingsPreserveLargeRootsAndLateObjectCount()
		{
			var graph = fixture.Value;
			var roots = new Dictionary<string, object>(graph.Roots) { ["a"] = new string('x', PageSize * 2 + 73) };
			var codec = Codec();
			var paged = codec.Capture(roots);
			var second = NextPage(paged, FirstPage);
			Assert.That(ReadInt(paged, FirstPage), Is.EqualTo(PageSize));
			Assert.That(ReadInt(paged, second), Is.EqualTo(PageSize));
			Assert.That(ReadInt(paged, NextPage(paged, second)), Is.EqualTo(PageSize + 1));

			var legacy = Codec(new SnapshotLimits { MaxBytes = 32 * MiB }).Capture(roots);
			Assert.That(legacy.AsSpan().StartsWith(LegacyHeader), Is.True);
			Assert.That(legacy.Length, Is.EqualTo(ReadInt(paged, 8)));
			foreach (var bytes in new[] { legacy, paged })
			{
				var restored = codec.Restore(bytes);
				Assert.That((string)restored["a"] == (string)roots["a"], Is.True);
				Assert.That(codec.Capture(restored).AsSpan().SequenceEqual(paged), Is.True);
			}
		}

		[Test]
		public void MigratingPagedGraphValidatesAllRecordsAndPreservesReferences()
		{
			var registry = new SnapshotTypeRegistry();
			registry.RegisterObject(typeof(Entry), "entry", 2,
				new SnapshotField("text", typeof(Entry).GetField(nameof(Entry.Text))),
				new SnapshotField("next", typeof(Entry).GetField(nameof(Entry.Next))));
			registry.RegisterArray<Entry>("entries");
			var calls = 0;
			registry.AddMigration("entry", 1, record =>
			{
				if (++calls == fixture.Value.Entries.Length)
					record["fields"][0]["value"]["value"] = "迁移成功";
			});
			var current = new SnapshotGraphCodec(registry);
			var restored = current.Restore(fixture.Value.Bytes);
			var entries = (Entry[])restored["world"];
			Assert.That(calls, Is.EqualTo(entries.Length));
			Assert.That(entries[^1].Text, Is.EqualTo("迁移成功"));
			Assert.That(entries[^1].Next, Is.SameAs(entries[0]));
			var reloaded = (Entry[])current.Restore(current.Capture(restored))["world"];
			Assert.That(reloaded[^1].Next, Is.SameAs(reloaded[0]));
			Assert.That(calls, Is.EqualTo(entries.Length));
		}

		[Test]
		public void RejectsTruncatedOrTrailingBytesInsideAndOutsideTheLastPage()
		{
			var bytes = fixture.Value.Bytes;
			var codec = Codec();
			var last = FirstPage;
			while (NextPage(bytes, last) < bytes.Length)
				last = NextPage(bytes, last);

			foreach (var end in new[] { 8, 11, FirstPage, FirstPage + 7, NextPage(bytes, FirstPage) - 1, last, bytes.Length - 1 })
				Assert.Throws<InvalidDataException>(() => codec.Restore(bytes[..end]), "Length " + end);
			Assert.Throws<InvalidDataException>(() => codec.Restore(bytes.Append((byte)0).ToArray()));

			foreach (var delta in new[] { -1, 1 })
			{
				var changed = delta < 0 ? bytes[..^1] : bytes.Append((byte)0).ToArray();
				WriteInt(changed, last + 4, ReadInt(bytes, last + 4) + delta);
				Assert.Throws<InvalidDataException>(() => codec.Restore(changed), "Last compressed length delta " + delta);
			}
		}

		[Test]
		public void RejectsInvalidLogicalPageAndCompressedLengths()
		{
			var bytes = fixture.Value.Bytes;
			var codec = Codec();
			void Reject(int offset, params int[] values)
			{
				foreach (var value in values)
				{
					var changed = (byte[])bytes.Clone();
					WriteInt(changed, offset, value);
					Assert.Throws<InvalidDataException>(() => codec.Restore(changed), $"Offset {offset}, length {value}");
				}
			}

			var total = ReadInt(bytes, 8);
			Reject(8, -1, 0, total - 1, total + 1, 512 * MiB + 1, int.MaxValue);
			Reject(FirstPage, -1, 0, PageSize - 1, PageSize + 4, int.MaxValue);
			Reject(FirstPage + 4, -1, 0, int.MaxValue);
			Reject(NextPage(bytes, FirstPage), PageSize - 1, PageSize + 1);
		}

		[Test]
		public void CompressionDoesNotBypassExplicitGraphBudgets()
		{
			var graph = fixture.Value;
			foreach (var limits in new[]
			{
				new SnapshotLimits { MaxBytes = 16 * MiB },
				new SnapshotLimits { MaxBytes = ReadInt(graph.Bytes, 8) - 1 },
				new SnapshotLimits { MaxObjects = graph.Entries.Length },
				new SnapshotLimits { MaxStringBytes = 300000 },
				new SnapshotLimits { MaxTotalStringBytes = 16 * MiB },
				new SnapshotLimits { MaxValues = graph.Entries.Length },
				new SnapshotLimits { MaxJsonTokens = 1000 }
			})
			{
				var codec = Codec(limits);
				Assert.Throws<InvalidDataException>(() => codec.Capture(graph.Roots));
				Assert.Throws<InvalidDataException>(() => codec.Restore(graph.Bytes));
			}
		}

		[Test, Explicit("Exercise map layer item limits through the public graph codec."), Category("LargeSnapshot")]
		public void LargePackedCellAllowanceIsBoundedAndNeverAppliesToOrdinaryItems()
		{
			var registry = new SnapshotTypeRegistry();
			registry.RegisterArray<byte>("cells");
			registry.RegisterArray<int>("wide");
			var codec = new SnapshotGraphCodec(registry);
			var layers = new Dictionary<string, object>();
			for (var i = 0; i < 24; i++)
			{
				var layer = new byte[1000000];
				layer[999999] = (byte)i;
				layers.Add("cells-" + i.ToStringInvariant(), layer);
			}

			var bytes = codec.Capture(layers);
			var restored = codec.Restore(bytes);
			Assert.That(restored.Count, Is.EqualTo(24));
			Assert.That(((byte[])restored["cells-23"])[999999], Is.EqualTo(23));
			layers.Add("extra", new byte[1]);
			Assert.Throws<InvalidDataException>(() => codec.Capture(layers));
			var strict = new SnapshotGraphCodec(registry, new SnapshotLimits { MaxTotalItems = 15999999 });
			Assert.Throws<InvalidDataException>(() => strict.Restore(bytes));

			var wide = Enumerable.Range(0, 17).ToDictionary(i => "wide-" + i.ToStringInvariant(), i => (object)new int[1000000]);
			Assert.Throws<InvalidDataException>(() => codec.Capture(wide));
		}

		[Test]
		public void PackedMapLayersStillHonorExplicitElementAndValueLimits()
		{
			var registry = new SnapshotTypeRegistry();
			registry.RegisterArray<short>("layers");
			var codec = new SnapshotGraphCodec(registry);
			var cells = new short[80000];
			cells[79999] = 7;
			var roots = new Dictionary<string, object> { ["fog"] = cells };
			var bytes = codec.Capture(roots);
			Assert.That((short[])codec.Restore(bytes)["fog"], Is.EqualTo(cells));
			foreach (var limits in new[]
			{
				new SnapshotLimits { MaxCollectionItems = 79999 },
				new SnapshotLimits { MaxTotalItems = 79999 },
				new SnapshotLimits { MaxValues = 79999 }
			})
			{
				var bounded = new SnapshotGraphCodec(registry, limits);
				Assert.Throws<InvalidDataException>(() => bounded.Capture(roots));
				Assert.Throws<InvalidDataException>(() => bounded.Restore(bytes));
			}
		}

		sealed class Row
		{
			public string A, B, C, D, E, F, G, H;
			public string I, J, K, L, M, N, O, P;

			public Row(string text)
			{
				A = B = C = D = E = F = G = H = text;
				I = J = K = L = M = N = O = P = text;
			}
		}

		const int Groups = 864;
		const int RowsPerGroup = 1024;

		static byte[] CaptureLargeGraph(SnapshotGraphCodec codec)
		{
			// Prime the string table so names and values use three-byte references. Emit
			// 884,736 distinct records, keeping each intermediate array bounded to 1,024.
			var words = Enumerable.Range(0, 8320).Select(i => "label-" + i.ToStringInvariant()).ToArray();
			var groups = new Row[Groups][];
			for (var group = 0; group < Groups; group++)
			{
				groups[group] = new Row[RowsPerGroup];
				for (var i = 0; i < RowsPerGroup; i++)
					groups[group][i] = new Row(words[8192 + ((group + i) & 127)]);
			}

			return codec.Capture(new Dictionary<string, object> { ["a-words"] = words, ["world"] = groups });
		}

		[Test, Explicit("Exercises the full >256 MiB save, load and resave path."), Category("LargeSnapshot")]
		public void CapturesRestoresAndResavesBeyondLegacyGraphLimit()
		{
			var registry = new SnapshotTypeRegistry();
			registry.RegisterObject(typeof(Row), "row", 1, typeof(Row).GetFields().OrderBy(f => f.Name, StringComparer.Ordinal)
				.Select(f => new SnapshotField(f.Name, f)).ToArray());
			registry.RegisterArray<string>("words");
			registry.RegisterArray<Row>("rows");
			registry.RegisterArray<Row[]>("groups");
			var codec = new SnapshotGraphCodec(registry);
			var graph = CaptureLargeGraph(codec);
			Assert.That(graph.AsSpan().StartsWith(PagedHeader), Is.True);
			TestContext.WriteLine($"Logical bytes {ReadInt(graph, 8)}, encoded bytes {graph.Length}");
			Assert.That(ReadInt(graph, 8), Is.GreaterThan(256 * MiB));
			Assert.That(graph.Length, Is.LessThan(256 * MiB));

			var snapshot = new GameSaveSnapshot(120, 91, 2, 120, 41, 40, 43, 3, 3, 400, 500, 1.5f,
				new Dictionary<string, int> { ["Multi0"] = 3 }, Enumerable.Range(41, 3).Select(frame => BitConverter.GetBytes(frame)),
				BitConverter.GetBytes(0), graph);
			using var stream = new MemoryStream();
			var digest = new byte[32];
			snapshot.Write(stream, digest);
			stream.Position = 0;
			var loaded = GameSaveSnapshot.Read(stream, stream.Length, digest);
			var restored = codec.Restore(loaded.Graph);
			var groups = (Row[][])restored["world"];
			Assert.That(groups.Length, Is.EqualTo(Groups));
			Assert.That(groups.All(rows => rows.Length == RowsPerGroup), Is.True);
			Assert.That(groups[0][0].A, Is.EqualTo("label-8192"));
			Assert.That(groups[^1][^1].P, Is.EqualTo("label-" + (8192 + ((Groups + RowsPerGroup - 2) & 127)).ToStringInvariant()));
			Assert.That(groups[0][0], Is.Not.SameAs(groups[0][128]));
			Assert.That(codec.Capture(restored).AsSpan().SequenceEqual(graph), Is.True);
		}
	}
}
