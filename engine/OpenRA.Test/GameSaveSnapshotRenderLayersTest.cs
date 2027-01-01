using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.GameRules;
using OpenRA.Graphics;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Terrain;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Cnc.Graphics;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Saves;
using OpenRA.Support;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public sealed class GameSaveSnapshotRenderLayersTest
	{
		const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		static T Empty<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
		static FieldInfo Field(object instance, string name)
		{
			for (var type = instance.GetType(); type != null; type = type.BaseType)
			{
				var field = type.GetField(name, Members);
				if (field != null)
					return field;
			}

			throw new MissingFieldException(instance.GetType().Name, name);
		}

		static void Set(object instance, string name, object value) => Field(instance, name).SetValue(instance, value);
		static T Get<T>(object instance, string name) => (T)Field(instance, name).GetValue(instance);
		static void Invoke(object instance, string name) => instance.GetType().GetMethod(name, Members).Invoke(instance, null);
		static int Subscribers(object instance, string name, object target) =>
			Get<Delegate>(instance, name)?.GetInvocationList().Count(callback => callback.Target == target) ?? 0;

		sealed class Buffer<T> : IVertexBuffer<T> where T : struct
		{
			public int DisposeCalls { get; private set; }
			public bool IsDisposed => DisposeCalls != 0;
			readonly Context context;
			public T[] Data;
			public Buffer() { }
			public Buffer(Context context, int size) { this.context = context; Data = new T[size]; }
			public void Bind() { if (context != null) context.BoundBuffer = this; }
			public void SetData(T[] vertices, int length) => SetData(vertices, 0, 0, length);
			public void SetData(ref T[] vertices, int length) => SetData(vertices, length);
			public void SetData(T[] vertices, int offset, int start, int length) => Array.Copy(vertices, offset, Data, start, length);
			public void Dispose() => DisposeCalls++;
		}

		sealed class IndexBuffer : IIndexBuffer
		{
			public void Bind() { }
			public void Dispose() { }
		}

		sealed class Texture : ITexture
		{
			public int DisposeCalls { get; private set; }
			public Size Size { get; private set; }
			public TextureScaleFilter ScaleFilter { get; set; }
			public void SetData(byte[] colors, int width, int height) { Size = new Size(width, height); }
			public void SetFloatData(float[] colors, int width, int height) { Size = new Size(width, height); }
			public void SetDataFromReadBuffer(Rectangle rect) { }
			public byte[] GetData() => Array.Empty<byte>();
			public void Dispose() => DisposeCalls++;
		}

		sealed class Shader : IShader
		{
			public void SetBool(string name, bool value) { }
			public void SetVec(string name, float value) { }
			public void SetVec(string name, float x, float y) { }
			public void SetVec(string name, float x, float y, float z) { }
			public void SetVec(string name, float[] values, int length) { }
			public void SetTexture(string name, ITexture texture) { }
			public void SetMatrix(string name, float[] values) { }
			public void PrepareRender() { }
			public void Bind() { }
		}

		sealed class Context : IGraphicsContext
		{
			public bool RejectShaders { get; set; }
			public int CreatedShaders { get; private set; }
			public int RejectTextureAt { get; set; }
			public readonly List<Texture> Textures = new();
			public readonly List<int> VertexBufferSizes = new();
			public object BoundBuffer;
			public bool CaptureDraws = true;
			public readonly List<Vertex[]> Draws = new();
			public int DrawCalls;
			public int DrawnIndices;
			public string GLVersion => "snapshot test backend";
			public IVertexBuffer<T> CreateVertexBuffer<T>(int size) where T : struct
			{
				VertexBufferSizes.Add(size);
				return new Buffer<T>(this, size);
			}
			public T[] CreateVertices<T>(int size) where T : struct => new T[size];
			public IIndexBuffer CreateIndexBuffer(uint[] indices) => new IndexBuffer();
			public IShader CreateShader(IShaderBindings bindings)
			{
				CreatedShaders++;
				if (RejectShaders)
					throw new InvalidProgramException("Optional snapshot shader rejected by the test backend.");
				return new Shader();
			}
			public ITexture CreateTexture()
			{
				if (RejectTextureAt == Textures.Count + 1)
					throw new InvalidOperationException("Texture allocation rejected by the test backend.");
				var texture = new Texture();
				Textures.Add(texture);
				return texture;
			}
			public IFrameBuffer CreateFrameBuffer(Size size) => throw new NotSupportedException();
			public IFrameBuffer CreateFrameBuffer(Size size, Color clearColor) => throw new NotSupportedException();
			public void EnableScissor(int x, int y, int width, int height) { }
			public void DisableScissor() { }
			public void Present() { }
			public void DrawPrimitives(PrimitiveType type, int first, int count) { }
			public void DrawElements(int count, int offset)
			{
				DrawCalls++;
				DrawnIndices += count;
				if (CaptureDraws && BoundBuffer is Buffer<Vertex> buffer)
					Draws.Add(buffer.Data.Skip(offset / 4 / 6 * 4).Take(count / 6 * 4).ToArray());
			}
			public void Clear() { }
			public void EnableDepthBuffer() { }
			public void DisableDepthBuffer() { }
			public void ClearDepthBuffer() { }
			public void SetBlendMode(BlendMode mode) { }
			public void SetVSyncEnabled(bool enabled) { }
			public void Dispose() { }
		}

		sealed class Sequence : ISpriteSequence
		{
			readonly Sprite[] sprites;
			public string Name { get; }
			public int Length => sprites.Length;
			public int Facings => 1;
			public int Tick => 40;
			public int ZOffset => 0;
			public int ShadowZOffset => 0;
			public Rectangle Bounds => sprites[0].Bounds;
			public bool IgnoreWorldTint => false;
			public float Scale => 1;
			public Sequence(string name, Sheet sheet, int length = 4, int startFrame = 0)
			{
				Name = name;
				sprites = Enumerable.Range(0, length)
					.Select(frame => new Sprite(sheet, new Rectangle((frame + startFrame) * 8, 0, 8, 8), TextureChannel.Red)).ToArray();
			}

			public void ResolveSprites(SpriteCache cache) { }
			public Sprite GetSprite(int frame) => sprites[frame];
			public Sprite GetSprite(int frame, WAngle facing) => GetSprite(frame);
			public (Sprite Sprite, WAngle Rotation) GetSpriteWithRotation(int frame, WAngle facing) => (GetSprite(frame), WAngle.Zero);
			public Sprite GetShadow(int frame, WAngle facing) => null;
			public float GetAlpha(int frame) => 1;
		}

		sealed class Fixture : IDisposable
		{
			readonly Renderer previousRenderer = Game.Renderer;
			readonly object traits = Activator.CreateInstance(typeof(World).Assembly.GetType("OpenRA.TraitDictionary"), true);
			readonly Dictionary<string, IReadOnlyDictionary<string, ISpriteSequence>> images = new();
			readonly List<TerrainSpriteLayer> layers = new();
			bool disposed;
			public readonly Context Context = new();
			public readonly World World = Empty<World>();
			public readonly WorldRenderer Renderer = Empty<WorldRenderer>();
			public readonly Map Map = Empty<Map>();
			public readonly Sheet Sheet = new(SheetType.Indexed, new Size(128, 128));
			public readonly Actor Actor;

			public Fixture(int width = 3, int height = 3)
			{
				var graphics = Empty<Renderer>();
				Set(graphics, "<Context>k__BackingField", Context);
				Game.Renderer = graphics;
				var sprites = Empty<SpriteRenderer>();
				Set(sprites, "renderer", graphics);
				Set(sprites, "shader", new Shader());
				Set(graphics, "<WorldSpriteRenderer>k__BackingField", sprites);
				var grid = new MapGrid(new MiniYaml(null));
				Set(Map, "Grid", grid);
				Set(Map, "<MapSize>k__BackingField", new int2(width, height));
				Map.Bounds = new Rectangle(0, 0, width, height);
				Set(Map, "<AllCells>k__BackingField", new CellRegion(grid.Type, new CPos(0, 0), new CPos(width - 1, height - 1)));
				Set(Map, "<Tiles>k__BackingField", new CellLayer<TerrainTile>(Map));
				Set(Map, "<Height>k__BackingField", new CellLayer<byte>(Map));
				Set(Map, "<Ramp>k__BackingField", new CellLayer<byte>(Map));
				var sequences = Empty<SequenceSet>();
				Set(sequences, "images", images);
				Set(Map, "sequences", new Lazy<SequenceSet>(() => sequences));
				Set(World, "Map", Map);
				Set(World, "TraitDict", traits);
				Set(World, "Type", WorldType.Regular);
				Set(World, "LocalRandom", new MersenneTwister(37));
				Set(Renderer, "World", World);
				Set(Renderer, "TileSize", grid.TileSize);
				Set(Renderer, "TileScale", grid.TileScale);
				Set(Renderer, "palettes", new Dictionary<string, PaletteReference>
				{
					{ "terrain", new PaletteReference("terrain", 1, null, null) },
					{ "shroud", new PaletteReference("shroud", 2, null, null) },
					{ "fog", new PaletteReference("fog", 3, null, null) }
				});
				Actor = Empty<Actor>();
				Set(Actor, "World", World);
				Set(Actor, "Info", new ActorInfo("snapshot-test"));
				Set(World, "WorldActor", Actor);
			}

			public void Add(object trait) => traits.GetType().GetMethod("AddTrait").Invoke(traits, new[] { Actor, trait });
			public void AddImage(string image, params ISpriteSequence[] sequences) => images.Add(image, sequences.ToDictionary(s => s.Name));
			public void Restore(object trait) => ((IGameSaveSnapshotPresentation)trait).RestoreSnapshotPresentation(World, Renderer);
			public TerrainSpriteLayer Layer(object owner, string name)
			{
				var layer = Get<TerrainSpriteLayer>(owner, name);
				layers.Add(layer);
				return layer;
			}

			public Vertex[] CellVertices(TerrainSpriteLayer layer, CPos cell)
			{
				var vertices = Get<Vertex[]>(layer, "vertices");
				var uv = cell.ToMPos(Map);
				if (vertices != null)
					return vertices.Skip((uv.V * Map.MapSize.X + uv.U) * 4).Take(4).ToArray();
				var rows = Get<IDictionary>(layer, "sparseRows");
				return rows.Contains(uv.V) ? Get<Vertex[]>(rows[uv.V], "Vertices").Skip(uv.U * 4).Take(4).ToArray() : new Vertex[4];
			}

			public TerrainSpriteLayer CreateLayer(bool sparse)
			{
				var layer = new TerrainSpriteLayer(World, Renderer, new Sprite(Sheet, Rectangle.Empty, TextureChannel.Alpha), BlendMode.Alpha, false, sparse);
				layers.Add(layer);
				return layer;
			}

			public Shroud Shroud(bool visible)
			{
				var shroud = Empty<Shroud>();
				Set(shroud, "map", Map);
				Set(shroud, "fogEnabled", true);
				var resolvedType = Field(shroud, "resolvedType").FieldType;
				var resolved = Activator.CreateInstance(resolvedType, Map);
				var cellType = resolvedType.GenericTypeArguments[0];
				resolvedType.GetMethod("SetAll").Invoke(resolved, new[] { Enum.ToObject(cellType, visible ? 2 : 1) });
				Set(shroud, "resolvedType", resolved);
				return shroud;
			}

			public Player ViewPlayer(Shroud shroud)
			{
				var player = Empty<Player>();
				Set(player, "Shroud", shroud);
				Set(World, "renderPlayer", player);
				return player;
			}

			public void Dispose()
			{
				if (disposed)
					return;
				disposed = true;
				foreach (var layer in layers.Distinct())
					layer.Dispose();
				Sheet.Dispose();
				Game.Renderer = previousRenderer;
			}
		}

		sealed class ResourceLayer : IResourceLayer
		{
			public event Action<CPos, string> CellChanged;
			public int Reads;
			public bool Visible;
			public ResourceLayerContents Current = default;
			public ResourceLayerContents GetResource(CPos cell) { Reads++; return Current; }
			public int GetMaxDensity(string resourceType) => 3;
			public bool CanAddResource(string resourceType, CPos cell, int amount) => false;
			public int AddResource(string resourceType, CPos cell, int amount) => throw new NotSupportedException();
			public int RemoveResource(string resourceType, CPos cell, int amount) => throw new NotSupportedException();
			public void ClearResources(CPos cell) => throw new NotSupportedException();
			public bool IsVisible(CPos cell) => Visible;
			public bool IsEmpty => Current.Type == null;
			public IResourceLayerInfo Info => null;
			public void Notify(CPos cell) => CellChanged?.Invoke(cell, "Ore");
		}

		sealed class RadarLayer : IRadarTerrainLayer
		{
			public event Action<CPos> CellEntryChanged;
			public int Reads;
			public bool TryGetTerrainColorPair(MPos uv, out (Color Left, Color Right) value)
			{
				Reads++;
				value = (Color.Red, Color.Blue);
				return true;
			}

			public void Notify(CPos cell) => CellEntryChanged?.Invoke(cell);
		}

		[Test]
		public void PartialHardwarePaletteConstructionReleasesItsFirstTexture()
		{
			using var fixture = new Fixture();
			fixture.Context.RejectTextureAt = 2;
			Assert.Throws<InvalidOperationException>(() => new HardwarePalette());
			Assert.That(fixture.Context.Textures.Count, Is.EqualTo(1));
			Assert.That(fixture.Context.Textures[0].DisposeCalls, Is.EqualTo(1));
		}

		[Test]
		public void FailedWorldRendererConstructionReleasesPaletteWithoutDisposingItsWorld()
		{
			using var fixture = new Fixture();
			Set(fixture.World, "Map", null);
			var error = Assert.Throws<TargetInvocationException>(() => Activator.CreateInstance(typeof(WorldRenderer),
				Members, null, new object[] { null, fixture.World }, null));
			Assert.That(error.InnerException, Is.TypeOf<NullReferenceException>());
			Assert.That(fixture.Context.Textures.Count, Is.EqualTo(2));
			Assert.That(fixture.Context.Textures.All(texture => texture.DisposeCalls == 1), Is.True);
			Assert.That(fixture.World.Disposing, Is.False);
		}

		[Test]
		public void WorldRendererReleasesPaletteWhenWorldDisposalFails()
		{
			using var fixture = new Fixture();
			Set(fixture.Renderer, "palette", new HardwarePalette());
			Assert.Throws<NullReferenceException>(() => fixture.Renderer.Dispose());
			Assert.That(fixture.Context.Textures.Count, Is.EqualTo(2));
			Assert.That(fixture.Context.Textures.All(texture => texture.DisposeCalls == 1), Is.True);
			Assert.That(fixture.World.Disposing, Is.True);
		}

		[Test]
		public void RestoreFailureCallbackIgnoresALaterSessionAndClearsProviderBindings()
		{
			const BindingFlags statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
			var queueField = typeof(Game).GetField("delayedActions", statics);
			var managerField = typeof(Game).GetField("OrderManager", statics);
			var previousQueue = queueField.GetValue(null);
			var previousManager = managerField.GetValue(null);
			var previousCursor = Game.HideCursor;
			try
			{
				var queue = new ActionQueue();
				queueField.SetValue(null, queue);
				var failedWorld = Empty<World>();
				Set(failedWorld, "OrderManager", Empty<OrderManager>());
				managerField.SetValue(null, Empty<OrderManager>());
				Game.HideCursor = true;
				var provider = new GameSaveSnapshotProvider();
				Set(provider, "restoredBindings", FormatterServices.GetUninitializedObject(Field(provider, "restoredBindings").FieldType));

				provider.HandleRestoreFailure(failedWorld);

				Assert.That(Get<object>(provider, "restoredBindings"), Is.Null);
				Assert.That(Get<ICollection>(queue, "actions").Count, Is.EqualTo(1));
				Assert.DoesNotThrow(() => queue.PerformActions(long.MaxValue));
				Assert.That(Get<ICollection>(queue, "actions").Count, Is.Zero);
				Assert.That(Game.HideCursor, Is.True);
			}
			finally
			{
				queueField.SetValue(null, previousQueue);
				managerField.SetValue(null, previousManager);
				Game.HideCursor = previousCursor;
			}
		}

		[Test]
		public void TerrainRestoresChosenSpritesWithoutConsumingVariantRandom()
		{
			using var fixture = new Fixture();
			var sequence = new Sequence("tiles", fixture.Sheet);
			var cache = Empty<DefaultTileCache>();
			var random = new MersenneTwister(17);
			Set(cache, "random", random);
			Set(cache, "<MissingTile>k__BackingField", sequence.GetSprite(0));
			Set(cache, "templates", new Dictionary<ushort, TheaterTemplate>
			{
				{ 0, new TheaterTemplate(new[] { sequence.GetSprite(0), sequence.GetSprite(1) }, 1, 2) }
			});
			var info = Empty<DefaultTerrain>();
			Set(info, "Templates", new Dictionary<ushort, TerrainTemplateInfo>());
			Set(info, "Palette", "terrain");
			var savedTiles = new CellLayer<Sprite>(fixture.Map);
			foreach (var cell in fixture.Map.AllCells)
				savedTiles[cell] = sequence.GetSprite(3);
			var renderer = Empty<TerrainRenderer>();
			Set(renderer, "map", fixture.Map);
			Set(renderer, "terrainInfo", info);
			Set(renderer, "tileCache", cache);
			Set(renderer, "renderedTiles", savedTiles);

			fixture.Restore(renderer);

			var layer = fixture.Layer(renderer, "spriteLayer");
			Assert.That(random.TotalCount, Is.Zero);
			Assert.That(savedTiles[new CPos(1, 1)], Is.SameAs(sequence.GetSprite(3)));
			Assert.That(fixture.CellVertices(layer, new CPos(1, 1)).Min(vertex => vertex.S), Is.EqualTo(sequence.GetSprite(3).Left));
			Assert.That(Subscribers(fixture.Map.Tiles, "CellEntryChanged", renderer), Is.EqualTo(1));
			Assert.That(Subscribers(fixture.Map.Height, "CellEntryChanged", renderer), Is.EqualTo(1));
			fixture.Map.Height[new CPos(1, 1)] = 1;
			Assert.That(random.TotalCount, Is.EqualTo(1));
		}

		[Test]
		public void ResourceRestoreKeepsFogMemoryAndPendingChangesWithoutReadingLiveResources()
		{
			using var fixture = new Fixture();
			var sequence = new Sequence("ore", fixture.Sheet);
			fixture.AddImage("resources", sequence);
			var layer = new ResourceLayer();
			fixture.Add(layer);
			var info = new ResourceRendererInfo();
			var resourceInfo = new ResourceRendererInfo.ResourceTypeInfo(new MiniYaml(null, new[]
			{
				new MiniYamlNode("Sequences", "ore"), new MiniYamlNode("Palette", "terrain"), new MiniYamlNode("Name", "ore")
			}));
			Set(info, "ResourceTypes", new Dictionary<string, ResourceRendererInfo.ResourceTypeInfo> { { "Ore", resourceInfo } });
			var renderer = new ResourceRenderer(fixture.Actor, info);
			var contents = Get<CellLayer<ResourceRenderer.RendererCellContents>>(renderer, "RenderContents");
			var cell = new CPos(1, 1);
			contents[cell] = new ResourceRenderer.RendererCellContents("Ore", 2, resourceInfo, sequence, fixture.Renderer.Palette("terrain"));
			layer.Notify(cell);
			var dirty = Get<HashSet<CPos>>(renderer, "dirty");
			var randomCount = fixture.World.LocalRandom.TotalCount;

			fixture.Restore(renderer);

			var renderLayer = fixture.Layer(renderer, "spriteLayer");
			Assert.That(layer.Reads, Is.Zero);
			Assert.That(contents[cell].Density, Is.EqualTo(2));
			Assert.That(dirty, Is.EquivalentTo(new[] { cell }));
			Assert.That(fixture.World.LocalRandom.TotalCount, Is.EqualTo(randomCount));
			Assert.That(Subscribers(layer, "CellChanged", renderer), Is.EqualTo(1));
			Assert.That(fixture.CellVertices(renderLayer, cell).Min(vertex => vertex.S), Is.EqualTo(sequence.GetSprite(2).Left));
			((ITickRender)renderer).TickRender(fixture.Renderer, fixture.Actor);
			Assert.That(dirty, Does.Contain(cell));
			layer.Visible = true;
			((ITickRender)renderer).TickRender(fixture.Renderer, fixture.Actor);
			Assert.That(contents[cell].Type, Is.Null);
			Assert.That(dirty, Is.Empty);
		}

		static object Smudge(ISpriteSequence sequence, int depth)
		{
			var value = Activator.CreateInstance(typeof(SmudgeLayer).GetNestedType("Smudge", BindingFlags.NonPublic));
			Set(value, "Type", "scorch1");
			Set(value, "Depth", depth);
			Set(value, "Sequence", sequence);
			return value;
		}

		sealed class Lighting : ITerrainLighting
		{
			public event Action<MPos> CellChanged;
			public float3 Tint = new(.4f, .6f, .8f);
			public float3 TintAt(WPos pos) => Tint + new float3(pos.X / 100000f, pos.Y / 100000f, 0);
			public void Notify(MPos cell) => CellChanged?.Invoke(cell);
		}

		static void DrawSparse(TerrainSpriteLayer layer, int first, int last) =>
			typeof(TerrainSpriteLayer).GetMethod("DrawSparseRows", Members).Invoke(layer, new object[] { first, last });

		[Test]
		public void SparseRowsMatchDenseGeometryPaletteAndChangingLighting()
		{
			using var fixture = new Fixture(5, 70);
			var lighting = new Lighting();
			Set(fixture.Renderer, "TerrainLighting", lighting);
			var dense = fixture.CreateLayer(false);
			var sparse = fixture.CreateLayer(true);
			var sequence = new Sequence("scorch", fixture.Sheet);
			var palette = fixture.Renderer.Palette("terrain");
			var cells = new[] { new CPos(1, 1), new CPos(3, 1), new CPos(2, 32), new CPos(4, 69) };
			foreach (var cell in cells)
			{
				var ignore = cell.X == 3;
				dense.Update(cell, sequence.GetSprite(2), palette, 1.25f, .7f, ignore);
				sparse.Update(cell, sequence.GetSprite(2), palette, 1.25f, .7f, ignore);
			}

			void Compare()
			{
				foreach (var cell in cells)
					Assert.That(fixture.CellVertices(sparse, cell), Is.EqualTo(fixture.CellVertices(dense, cell)), cell.ToString());
			}

			Compare();
			lighting.Tint = new float3(.8f, .3f, .5f);
			foreach (var cell in cells)
				lighting.Notify(cell.ToMPos(fixture.Map));
			Compare();
			Set(palette, "<TextureIndex>k__BackingField", 17);
			Get<Delegate>(fixture.Renderer, "PaletteInvalidated").DynamicInvoke();
			Compare();
			Assert.That(fixture.CellVertices(sparse, cells[0])[0].C >> 16, Is.EqualTo(17));

			// The visible range is exclusive at the bottom; clearing a cell must
			// neither erase a neighbour nor retain geometry after row reuse.
			sparse.Clear(cells[0]);
			DrawSparse(sparse, 0, 32);
			Assert.That(fixture.Context.Draws.Single().Length, Is.EqualTo(5 * 4));
			Assert.That(fixture.Context.Draws[0].Skip(3 * 4).Take(4), Is.EqualTo(fixture.CellVertices(dense, cells[1])));
			Assert.That(fixture.Context.Draws[0].Skip(1 * 4).Take(4).All(v => v.X == 0 && v.Y == 0), Is.True);
			sparse.Clear(cells[1]);
			fixture.Context.Draws.Clear();
			DrawSparse(sparse, 0, 32);
			Assert.That(fixture.Context.Draws, Is.Empty);
			sparse.Update(cells[0], sequence, palette, 1);
			DrawSparse(sparse, 1, 2);
			Assert.That(fixture.Context.Draws.Single().Skip(3 * 4).Take(4), Is.EqualTo(new Vertex[4]));

			fixture.Context.Draws.Clear();
			DrawSparse(sparse, 32, 70);
			Assert.That(fixture.Context.Draws.Single().Take(5 * 4).Skip(2 * 4).Take(4), Is.EqualTo(fixture.CellVertices(dense, cells[2])));
			Assert.That(fixture.Context.Draws.Single().Skip(5 * 4 + 4 * 4).Take(4), Is.EqualTo(fixture.CellVertices(dense, cells[3])));
		}

		[Test]
		public void SparseChunkUploadsPreserveRowOrderAndMapSmudgeDepth()
		{
			using var fixture = new Fixture(3, 70);
			var sequence = new Sequence("scorch1", fixture.Sheet);
			fixture.AddImage("scorch", sequence);
			var info = new SmudgeLayerInfo();
			Set(info, "Palette", "terrain");
			var initial = Enumerable.Range(0, 70).ToDictionary(y => new CPos(y % 3, y),
				y => new MapSmudge { Type = "scorch1", Depth = y % 4 });
			Set(info, "InitialSmudges", initial);
			var smudges = new SmudgeLayer(fixture.Actor, info);
			smudges.WorldLoaded(fixture.World, fixture.Renderer);
			var sparse = fixture.Layer(smudges, "render");
			var dense = fixture.CreateLayer(false);
			foreach (var pair in initial)
				dense.Update(pair.Key, sequence, fixture.Renderer.Palette("terrain"), pair.Value.Depth);

			DrawSparse(sparse, 0, 70);
			Assert.That(fixture.Context.Draws, Has.Count.EqualTo(3));
			var actual = fixture.Context.Draws.SelectMany(vertices => vertices).ToArray();
			foreach (var pair in initial)
			{
				var offset = (pair.Key.Y * 3 + pair.Key.X) * 4;
				Assert.That(actual.Skip(offset).Take(4), Is.EqualTo(fixture.CellVertices(dense, pair.Key)));
			}
		}

		[Test]
		public void SparseBufferStaysBoundedAfterEveryLargeMapCellHasBeenUsed()
		{
			using var fixture = new Fixture(200, 400);
			var layer = fixture.CreateLayer(true);
			var sequence = new Sequence("scorch", fixture.Sheet);
			var palette = fixture.Renderer.Palette("terrain");
			fixture.Context.CaptureDraws = false;
			foreach (var cell in fixture.Map.AllCells)
				layer.Update(cell, sequence, palette, 2);

			DrawSparse(layer, 0, 400);
			Assert.That(fixture.Context.VertexBufferSizes.Single(), Is.LessThanOrEqualTo(200 * 4 * 32));
			Assert.That(fixture.Context.DrawnIndices, Is.EqualTo(200 * 400 * 6));
			Assert.That(fixture.Context.DrawCalls, Is.GreaterThan(1));
			var capacity = fixture.Context.VertexBufferSizes.Single();
			var buffer = Get<Buffer<Vertex>>(layer, "vertexBuffer");
			var subscriptions = Subscribers(fixture.Renderer, "PaletteInvalidated", layer);
			Assert.That(subscriptions, Is.EqualTo(1));
			foreach (var cell in fixture.Map.AllCells)
				layer.Clear(cell);
			Assert.That(Get<IDictionary>(layer, "sparseRows"), Is.Empty);
			var previousDraws = fixture.Context.DrawCalls;
			DrawSparse(layer, 0, 400);
			Assert.That(fixture.Context.DrawCalls, Is.EqualTo(previousDraws));
			layer.Update(new CPos(199, 399), sequence, palette, 3);
			DrawSparse(layer, 399, 400);
			Assert.That(fixture.Context.VertexBufferSizes, Has.Count.EqualTo(1));
			Assert.That(fixture.Context.VertexBufferSizes[0], Is.EqualTo(capacity));
			TestContext.WriteLine($"200x400 smudge GPU capacity: {capacity * 48} bytes vs {200 * 400 * 4 * 48} bytes per dense layer.");
			// The fixture owns disposal; verify no event or GPU resource survives it.
			fixture.Dispose();
			Assert.That(buffer.DisposeCalls, Is.EqualTo(1));
			Assert.That(Subscribers(fixture.Renderer, "PaletteInvalidated", layer), Is.Zero);
		}

		[Test]
		public void EmptyLargeMapSmudgesDoNotAllocateFullMapVertexBuffers()
		{
			using var fixture = new Fixture(200, 400);
			fixture.AddImage("scorch", new Sequence("scorch1", fixture.Sheet));
			var info = new SmudgeLayerInfo();
			Set(info, "Palette", "terrain");
			Set(info, "InitialSmudges", new Dictionary<CPos, MapSmudge>());
			var smudges = new SmudgeLayer(fixture.Actor, info);
			smudges.WorldLoaded(fixture.World, fixture.Renderer);
			fixture.Layer(smudges, "render");
			Assert.That(fixture.Context.VertexBufferSizes, Is.Empty,
				"An empty smudge layer must not reserve a CPU/GPU quad for every map cell.");
		}

		[Test]
		public void SmudgeRestoreKeepsLastSeenDepthAndPendingDeletion()
		{
			using var fixture = new Fixture();
			var sequence = new Sequence("scorch1", fixture.Sheet);
			fixture.AddImage("scorch", sequence);
			var info = new SmudgeLayerInfo();
			Set(info, "Palette", "terrain");
			Set(info, "InitialSmudges", new Dictionary<CPos, MapSmudge> { { new CPos(1, 1), new MapSmudge { Type = "scorch1", Depth = 0 } } });
			var renderer = new SmudgeLayer(fixture.Actor, info);
			var cell = new CPos(1, 1);
			var tiles = Get<IDictionary>(renderer, "tiles");
			var dirty = Get<IDictionary>(renderer, "dirty");
			tiles[cell] = Smudge(sequence, 2);
			dirty[cell] = Smudge(null, 0);

			fixture.Restore(renderer);

			var layer = fixture.Layer(renderer, "render");
			Assert.That(Get<int>(tiles[cell], "Depth"), Is.EqualTo(2));
			Assert.That(Get<ISpriteSequence>(dirty[cell], "Sequence"), Is.Null);
			Assert.That(fixture.CellVertices(layer, cell).Min(vertex => vertex.S), Is.EqualTo(sequence.GetSprite(2).Left));
			fixture.ViewPlayer(fixture.Shroud(false));
			((ITickRender)renderer).TickRender(fixture.Renderer, fixture.Actor);
			Assert.That(tiles.Count, Is.EqualTo(1));
			Assert.That(dirty.Count, Is.EqualTo(1));
			Set(fixture.World, "renderPlayer", null);
			((ITickRender)renderer).TickRender(fixture.Renderer, fixture.Actor);
			Assert.That(tiles.Count, Is.Zero);
			Assert.That(dirty.Count, Is.Zero);
		}

		[TestCase(false), TestCase(true)]
		public void RadarRestorePreservesRememberedColorsAndInitializationState(bool initialized)
		{
			using var fixture = new Fixture();
			var layer = new RadarLayer();
			fixture.Add(layer);
			var shroud = fixture.Shroud(true);
			fixture.Add(shroud);
			var radar = new PlayerRadarTerrain(fixture.Actor);
			var colors = new CellLayer<(uint, uint)>(fixture.Map);
			colors[new MPos(1, 1)] = (17, 23);
			Set(radar, "terrainColor", colors);
			Set(radar, "<IsInitialized>k__BackingField", initialized);

			fixture.Restore(radar);
			fixture.Restore(radar);

			Assert.That(radar[new MPos(1, 1)], Is.EqualTo((17u, 23u)));
			Assert.That(radar.IsInitialized, Is.EqualTo(initialized));
			Assert.That(layer.Reads, Is.Zero);
			Assert.That(Subscribers(shroud, "OnShroudChanged", radar), Is.EqualTo(1));
			Assert.That(Subscribers(layer, "CellEntryChanged", radar), Is.EqualTo(initialized ? 1 : 0));
			Assert.That(Subscribers(fixture.Map.Tiles, "CellEntryChanged", radar), Is.EqualTo(initialized ? 1 : 0));
			layer.Notify(new CPos(1, 1));
			Assert.That(layer.Reads, Is.EqualTo(initialized ? 1 : 0));
			Assert.That(radar[new MPos(1, 1)], Is.EqualTo(initialized ? (Color.Red.ToArgb(), Color.Blue.ToArgb()) : (17u, 23u)));
		}

		[Test]
		public void ShroudRestoreRebindsSamePlayerAndPreservesTileVariantsAndExploration()
		{
			using var fixture = new Fixture();
			var savedFog = new Sequence("fog-alternate", fixture.Sheet, 12, 1);
			fixture.AddImage("shroud", new Sequence("shroud", fixture.Sheet, 12), new Sequence("fog", fixture.Sheet, 12),
				new Sequence("shroud-alternate", fixture.Sheet, 12, 1), savedFog);
			var info = new ShroudRendererInfo();
			Set(info, "ShroudVariants", new[] { "shroud", "shroud-alternate" });
			Set(info, "FogVariants", new[] { "fog", "fog-alternate" });
			var renderer = new ShroudRenderer(fixture.World, info);
			var shroud = fixture.Shroud(false);
			fixture.ViewPlayer(shroud);
			Set(renderer, "shroud", shroud);
			var exploration = Get<object>(shroud, "resolvedType");
			var tileInfos = Get<object>(renderer, "tileInfos");
			var indexer = tileInfos.GetType().GetProperty("Item", new[] { typeof(MPos) });
			var savedTile = indexer.GetValue(tileInfos, new object[] { new MPos(1, 1) });
			Set(savedTile, "Variant", (byte)1);
			indexer.SetValue(tileInfos, savedTile, new object[] { new MPos(1, 1) });
			var randomCount = Game.CosmeticRandom.TotalCount;

			fixture.Restore(renderer);

			fixture.Layer(renderer, "shroudLayer");
			var fogLayer = fixture.Layer(renderer, "fogLayer");
			var restoredTile = indexer.GetValue(tileInfos, new object[] { new MPos(1, 1) });
			Assert.That(Get<byte>(restoredTile, "Variant"), Is.EqualTo(Get<byte>(savedTile, "Variant")));
			Assert.That(Get<byte>(restoredTile, "Variant"), Is.EqualTo(1));
			Assert.That(fixture.CellVertices(fogLayer, new CPos(1, 1)).Min(vertex => vertex.S), Is.EqualTo(savedFog.GetSprite(0).Left));
			Assert.That(Game.CosmeticRandom.TotalCount, Is.EqualTo(randomCount));
			Assert.That(Get<float3>(restoredTile, "ScreenPosition"), Is.Not.EqualTo(float3.Zero));
			Assert.That(Get<object>(shroud, "resolvedType"), Is.SameAs(exploration));
			Assert.That(Get<Func<PPos, Shroud.CellVisibility>>(renderer, "cellVisibility")(new PPos(1, 1)), Is.EqualTo(Shroud.CellVisibility.Explored));
			Assert.That(Subscribers(shroud, "OnShroudChanged", renderer), Is.EqualTo(1));
			Assert.That(Subscribers(fixture.World, "RenderPlayerChanged", renderer), Is.EqualTo(1));
			fixture.World.RenderPlayer = null;
			Assert.That(Subscribers(shroud, "OnShroudChanged", renderer), Is.Zero);
			Assert.That(Get<Func<PPos, Shroud.CellVisibility>>(renderer, "cellVisibility")(new PPos(1, 1)),
				Is.EqualTo(Shroud.CellVisibility.Explored | Shroud.CellVisibility.Visible));
		}

		[Test]
		public void CampaignRestoreRetainsHiddenVeinsPendingChangesTimersAndChronoProgress()
		{
			using var fixture = new Fixture();
			var veins = new Sequence("veins", fixture.Sheet);
			fixture.AddImage("retail-veins", veins, new Sequence("veinhole", fixture.Sheet));
			var runtime = new RetailCampaignRuntime(new RetailCampaignRuntimeInfo());
			var cell = new CPos(1, 1);
			Set(runtime, "world", fixture.World);
			Set(runtime, "mutableVeinOverlays", new Dictionary<CPos, (byte Kind, byte Stage)>());
			Set(runtime, "globalTimerTicks", 137);
			Set(runtime, "ticks", 219);
			var remembered = Get<Dictionary<CPos, (int Kind, int Frame)>>(runtime, "renderedVeinSprites");
			var dirty = Get<HashSet<CPos>>(runtime, "dirtyVeinSprites");
			remembered.Add(cell, (1, 2));
			dirty.Add(cell);
			var chrono = Empty<ChronoshiftPostProcessEffect>();
			Set(chrono, "shaderName", "chronoshift");
			Set(chrono, "remainingFrames", 60);
			Set(chrono, "totalFrames", 61);
			Set(runtime, "scriptedChronoScreen", chrono);
			fixture.ViewPlayer(fixture.Shroud(false));

			fixture.Restore(runtime);

			var layer = fixture.Layer(runtime, "veinRenderLayer");
			Assert.That(layer, Is.Not.Null);
			Assert.That(remembered[cell], Is.EqualTo((1, 2)));
			Assert.That(dirty, Is.EquivalentTo(new[] { cell }));
			Assert.That(fixture.CellVertices(layer, cell).Min(vertex => vertex.S), Is.EqualTo(veins.GetSprite(2).Left));
			Assert.That(Get<int>(runtime, "globalTimerTicks"), Is.EqualTo(137));
			Assert.That(Get<int>(runtime, "ticks"), Is.EqualTo(219));
			var restoredChrono = Get<ChronoshiftPostProcessEffect>(runtime, "scriptedChronoScreen");
			Assert.That(restoredChrono, Is.SameAs(chrono));
			Assert.That(Get<int>(restoredChrono, "remainingFrames"), Is.EqualTo(60));
			Assert.That(Get<int>(restoredChrono, "totalFrames"), Is.EqualTo(61));
			Invoke(runtime, "UpdateVeinRendering");
			Assert.That(dirty, Does.Contain(cell));
			Set(fixture.World, "renderPlayer", null);
			Invoke(runtime, "UpdateVeinRendering");
			Assert.That(remembered, Is.Empty);
			Assert.That(dirty, Is.Empty);
			((INotifyActorDisposing)restoredChrono).Disposing(fixture.Actor);
		}

		[Test]
		public void ResourceAnimationRestoreKeepsItsRemainingInterval()
		{
			using var fixture = new Fixture();
			fixture.Add(new ResourceLayer());
			var resourceInfo = new ResourceRendererInfo();
			Set(resourceInfo, "ResourceTypes", new Dictionary<string, ResourceRendererInfo.ResourceTypeInfo> { { "Ore", null } });
			var resources = new ResourceRenderer(fixture.Actor, resourceInfo);
			fixture.Add(resources);
			var info = new WithResourceAnimationInfo();
			Set(info, "Types", new HashSet<string> { "Ore" });
			var animation = new WithResourceAnimation(fixture.Actor, info);
			Set(animation, "ticks", 43);
			var randomCount = fixture.World.LocalRandom.TotalCount;

			fixture.Restore(animation);

			Assert.That(Get<int>(animation, "ticks"), Is.EqualTo(43));
			Assert.That(Get<IResourceRenderer>(animation, "resourceRenderer"), Is.SameAs(resources));
			Assert.That(Get<WorldRenderer>(animation, "worldRenderer"), Is.SameAs(fixture.Renderer));
			Assert.That(fixture.World.LocalRandom.TotalCount, Is.EqualTo(randomCount));
		}

		static T SavedPass<T>(string shaderName, PostProcessPassType type) where T : RenderPostProcessPassBase
		{
			var pass = Empty<T>();
			Set(pass, "shaderName", shaderName);
			Set(pass, "type", type);
			return pass;
		}

		[Test]
		public void PostProcessRestoreRecreatesResourcesPreservesEffectsAndClosesSavedMenuFade()
		{
			using var fixture = new Fixture();
			var flash = SavedPass<FlashPostProcessEffect>("flash", PostProcessPassType.AfterWorld);
			Set(flash, "Info", new FlashPostProcessEffectInfo());
			Set(flash, "remainingFrames", 7);
			Set(flash, "blend", 0.375f);
			var chrono = SavedPass<ChronoshiftPostProcessEffect>("chronoshift", PostProcessPassType.AfterWorld);
			Set(chrono, "info", new ChronoshiftPostProcessEffectInfo());
			Set(chrono, "remainingFrames", 37);
			Set(chrono, "totalFrames", 60);
			var tint = SavedPass<TintPostProcessEffect>("tint", PostProcessPassType.AfterActors);
			tint.Red = 0.6f;
			tint.Green = 0.7f;
			tint.Blue = 0.8f;
			tint.Ambient = 0.9f;
			var menu = SavedPass<MenuPostProcessEffect>("menufade", PostProcessPassType.AfterShroud);
			Set(menu, "Info", new MenuPostProcessEffectInfo());
			Set(menu, "from", MenuPostProcessEffect.EffectType.Desaturated);
			Set(menu, "to", MenuPostProcessEffect.EffectType.Black);
			Set(menu, "startTime", 100L);
			Set(menu, "endTime", 500L);
			var passes = new RenderPostProcessPassBase[] { flash, chrono, tint, menu };
			var types = passes.Select(pass => ((IRenderPostProcessPass)pass).Type).ToArray();
			var names = passes.Select(pass => Get<string>(pass, "shaderName")).ToArray();

			foreach (var pass in passes)
			{
				fixture.Restore(pass);
				Assert.That(Get<Renderer>(pass, "renderer"), Is.SameAs(Game.Renderer));
				Assert.That(Get<IShader>(pass, "shader"), Is.TypeOf<Shader>());
				Assert.That(Get<IVertexBuffer<RenderPostProcessPassVertex>>(pass, "buffer"), Is.Not.Null);
				Assert.That(((IRenderPostProcessPass)pass).Enabled, Is.True);
				Assert.That(((IGameSaveSnapshotPresentation)pass).SnapshotPresentationStage,
					Is.EqualTo(GameSaveSnapshotPresentationStage.RendererBindings));
			}

			Assert.That(fixture.Context.CreatedShaders, Is.EqualTo(4));
			Assert.That(passes.Select(pass => ((IRenderPostProcessPass)pass).Type), Is.EqualTo(types));
			Assert.That(passes.Select(pass => Get<string>(pass, "shaderName")), Is.EqualTo(names));
			Assert.That(Get<int>(flash, "remainingFrames"), Is.EqualTo(7));
			Assert.That(Get<float>(flash, "blend"), Is.EqualTo(0.375f));
			Assert.That(Get<int>(chrono, "remainingFrames"), Is.EqualTo(37));
			Assert.That(Get<int>(chrono, "totalFrames"), Is.EqualTo(60));
			Assert.That((tint.Red, tint.Green, tint.Blue, tint.Ambient), Is.EqualTo((0.6f, 0.7f, 0.8f, 0.9f)));
			Assert.That(Get<MenuPostProcessEffect.EffectType>(menu, "from"), Is.EqualTo(MenuPostProcessEffect.EffectType.Black));
			Assert.That(Get<MenuPostProcessEffect.EffectType>(menu, "to"), Is.EqualTo(menu.Info.Effect));
			Assert.That(Get<long>(menu, "startTime"), Is.InRange(0L, Game.RunTime));
			Assert.That(Get<long>(menu, "endTime") - Get<long>(menu, "startTime"), Is.EqualTo(Ui.Timestep * menu.Info.FadeLength));
			((ITick)flash).Tick(fixture.Actor);
			((ITick)chrono).Tick(fixture.Actor);
			Assert.That(Get<int>(flash, "remainingFrames"), Is.EqualTo(6));
			Assert.That(Get<int>(chrono, "remainingFrames"), Is.EqualTo(36));
			foreach (var pass in passes)
			{
				var buffer = Get<Buffer<RenderPostProcessPassVertex>>(pass, "buffer");
				((INotifyActorDisposing)pass).Disposing(fixture.Actor);
				Assert.That(buffer.IsDisposed, Is.True);
			}
		}

		[Test]
		public void RejectedOptionalPostProcessShaderKeepsStateAndAllowsSafeDisposal()
		{
			using var fixture = new Fixture();
			fixture.Context.RejectShaders = true;
			var chrono = SavedPass<ChronoshiftPostProcessEffect>("chronoshift", PostProcessPassType.AfterWorld);
			Set(chrono, "remainingFrames", 37);
			Set(chrono, "totalFrames", 60);

			fixture.Restore(chrono);

			Assert.That(((IRenderPostProcessPass)chrono).Enabled, Is.False);
			Assert.That(Get<int>(chrono, "remainingFrames"), Is.EqualTo(37));
			Assert.That(Get<int>(chrono, "totalFrames"), Is.EqualTo(60));
			Assert.That(fixture.Context.CreatedShaders, Is.EqualTo(1));
			((IRenderPostProcessPass)chrono).Draw(fixture.Renderer);
			((INotifyActorDisposing)chrono).Disposing(fixture.Actor);
		}

		[TestCase(false), TestCase(true)]
		public void TimeLimitRestoreUsesFreshLabelAndRetainsSavedCounterAndExpiration(bool expired)
		{
			using var fixture = new Fixture();
			var previousRoot = Ui.Root;
			try
			{
				var label = Empty<LabelWidget>();
				label.Id = "COUNTDOWN";
				Ui.Root = new ContainerWidget();
				Ui.Root.AddChild(label);
				var info = new TimeLimitManagerInfo();
				Set(info, "CountdownLabel", "COUNTDOWN");
				Set(info, "CountdownText", "{0}");
				Set(info, "SkipTimerExpiredNotification", true);
				var timer = Empty<TimeLimitManager>();
				Set(timer, "info", info);
				Set(timer, "ticksPerSecond", 25);
				Set(timer, "ticksRemaining", 149);
				timer.TimeLimit = 750;
				timer.Notification = "saved warning";
				if (expired)
					((INotifyTimeLimit)timer).NotifyTimerExpired(fixture.Actor);

				fixture.Restore(timer);

				Assert.That(Get<LabelWidget>(timer, "countdownLabel"), Is.SameAs(label));
				Assert.That(Get<int>(timer, "ticksRemaining"), Is.EqualTo(149));
				Assert.That(Get<int>(timer, "ticksPerSecond"), Is.EqualTo(25));
				Assert.That(timer.TimeLimit, Is.EqualTo(750));
				Assert.That(timer.Notification, Is.EqualTo("saved warning"));
				Assert.That(label.GetText, Is.Not.Null);
				Assert.That(Get<bool>(timer, "timerExpired"), Is.EqualTo(expired));
				if (expired)
					Assert.That(label.GetText(), Is.Null);
			}
			finally
			{
				Ui.Root = previousRoot;
			}
		}

		[Test]
		public void TerrainCacheHandoffSurvivesFreshOwnerCleanupAndReleasesWithRestoredOwner()
		{
			using var fixture = new Fixture();
			var sheet = new Sheet(SheetType.Indexed, new Size(64, 64));
			var builders = new Cache<SheetType, SheetBuilder>(type => new SheetBuilder(type, () => sheet));
			_ = builders[SheetType.Indexed];
			var sprites = new Sequence("tiles", sheet);
			var cache = Empty<DefaultTileCache>();
			Set(cache, "sheetBuilders", builders);
			Set(cache, "<MissingTile>k__BackingField", sprites.GetSprite(0));
			Set(cache, "templates", new Dictionary<ushort, TheaterTemplate>
			{
				{ 0, new TheaterTemplate(new[] { sprites.GetSprite(0) }, 1, 1) }
			});
			var fresh = Empty<TerrainRenderer>();
			var restored = Empty<TerrainRenderer>();
			Set(fresh, "map", fixture.Map);
			Set(fresh, "tileCache", cache);
			Set(restored, "map", fixture.Map);
			Set(restored, "tileCache", cache);
			var terrainInfo = Empty<DefaultTerrain>();
			Set(terrainInfo, "Templates", new Dictionary<ushort, TerrainTemplateInfo>());
			Set(terrainInfo, "Palette", "terrain");
			Set(restored, "terrainInfo", terrainInfo);
			var tiles = new CellLayer<Sprite>(fixture.Map);
			tiles.Clear(sprites.GetSprite(0));
			Set(restored, "renderedTiles", tiles);
			fixture.Add(fresh);

			var handoff = GameSaveSnapshotHostResources.Prepare(fixture.World, new[]
			{
				new GameSaveSnapshotActor { Actor = fixture.Actor, Traits = new object[] { restored } }
			});
			Assert.That(Get<DefaultTileCache>(fresh, "tileCache"), Is.SameAs(cache));
			handoff.Complete();
			((INotifyActorDisposing)fresh).Disposing(fixture.Actor);
			Assert.That(Get<DefaultTileCache>(fresh, "tileCache"), Is.Null);
			Assert.That(Get<DefaultTileCache>(restored, "tileCache"), Is.SameAs(cache));
			Assert.DoesNotThrow(() => sheet.GetData());

			fixture.Restore(restored);
			restored.UpdateCell(new CPos(1, 1));
			Assert.That(Subscribers(fixture.Map.Tiles, "CellEntryChanged", restored), Is.EqualTo(1));
			Assert.DoesNotThrow(() => sheet.GetData());
			((INotifyActorDisposing)restored).Disposing(fixture.Actor);
			((INotifyActorDisposing)restored).Disposing(fixture.Actor);
			Assert.Throws<ObjectDisposedException>(() => sheet.GetData());
			Assert.That(Subscribers(fixture.Map.Tiles, "CellEntryChanged", restored), Is.Zero);
		}

		[Test]
		public void PostProcessHandoffReleasesFreshBufferBeforeRestoringSavedPass()
		{
			using var fixture = new Fixture();
			var fresh = new ChronoshiftPostProcessEffect(new ChronoshiftPostProcessEffectInfo());
			var released = Get<Buffer<RenderPostProcessPassVertex>>(fresh, "buffer");
			var restored = SavedPass<ChronoshiftPostProcessEffect>("chronoshift", PostProcessPassType.AfterWorld);
			Set(restored, "info", new ChronoshiftPostProcessEffectInfo());
			Set(restored, "remainingFrames", 7);
			Set(restored, "totalFrames", 14);
			fixture.Add(fresh);
			var handoff = GameSaveSnapshotHostResources.Prepare(fixture.World, new[]
			{
				new GameSaveSnapshotActor { Actor = fixture.Actor, Traits = new object[] { restored } }
			});
			handoff.Complete();
			((INotifyActorDisposing)fresh).Disposing(fixture.Actor);
			Assert.That(released.DisposeCalls, Is.EqualTo(1));
			Assert.That(Get<IVertexBuffer<RenderPostProcessPassVertex>>(fresh, "buffer"), Is.Null);

			fixture.Restore(restored);
			var active = Get<Buffer<RenderPostProcessPassVertex>>(restored, "buffer");
			Assert.That(active, Is.Not.SameAs(released));
			Assert.That(active.DisposeCalls, Is.Zero);
			Assert.That(Get<int>(restored, "remainingFrames"), Is.EqualTo(7));
			((INotifyActorDisposing)restored).Disposing(fixture.Actor);
			((INotifyActorDisposing)restored).Disposing(fixture.Actor);
			Assert.That(active.DisposeCalls, Is.EqualTo(1));
		}

		[Test]
		public void ModelAndVoxelHostInstancesSurviveHandoffAndDisposeOnceAtWorldEnd()
		{
			using var fixture = new Fixture();
			var vertexBuffer = new Buffer<ModelVertex>();
			var loader = Empty<VoxelLoader>();
			Set(loader, "vertices", new List<ModelVertex[]>());
			Set(loader, "sheetBuilders", new List<SheetBuilder>());
			Set(loader, "voxels", new Cache<(string, string), Voxel>(_ => throw new NotSupportedException()));
			Set(loader, "vertexBuffer", vertexBuffer);
			var cache = Empty<VoxelCache>();
			Set(cache, "loader", loader);
			Set(cache, "models", new Dictionary<string, Dictionary<string, IModel>>());
			var renderer = Empty<ModelRenderer>();
			Set(renderer, "renderer", Game.Renderer);
			Set(renderer, "ModelCache", cache);
			Set(renderer, "mappedBuffers", new Dictionary<Sheet, IFrameBuffer>());
			Set(renderer, "unmappedBuffers", new Stack<KeyValuePair<Sheet, IFrameBuffer>>());
			Set(renderer, "fixedTransforms", Activator.CreateInstance(Field(renderer, "fixedTransforms").FieldType, true));
			Set(renderer, "frameCache", Activator.CreateInstance(Field(renderer, "frameCache").FieldType, true));
			Game.Renderer.WorldRenderers = new IRenderer[] { renderer };
			fixture.Add(cache);
			fixture.Add(renderer);

			var handoff = GameSaveSnapshotHostResources.Prepare(fixture.World, new[]
			{
				new GameSaveSnapshotActor { Actor = fixture.Actor, Traits = new object[] { cache, renderer } }
			});
			handoff.Complete();
			Assert.That(renderer.ModelCache, Is.SameAs(cache));
			Assert.That(cache.VertexBuffer, Is.SameAs(vertexBuffer));
			Assert.That(vertexBuffer.DisposeCalls, Is.Zero);
			Assert.That(Game.Renderer.WorldRenderers, Is.EqualTo(new[] { renderer }));
			Assert.Throws<InvalidOperationException>(() => ((IGameSaveSnapshotHostResource)renderer).ValidateSnapshotHostResource(Empty<ModelRenderer>()));
			Assert.Throws<InvalidOperationException>(() => ((IGameSaveSnapshotHostResource)cache).ValidateSnapshotHostResource(Empty<VoxelCache>()));

			((INotifyActorDisposing)renderer).Disposing(fixture.Actor);
			((INotifyActorDisposing)cache).Disposing(fixture.Actor);
			((INotifyActorDisposing)renderer).Disposing(fixture.Actor);
			((INotifyActorDisposing)cache).Disposing(fixture.Actor);
			Assert.That(Game.Renderer.WorldRenderers, Is.Empty);
			Assert.That(vertexBuffer.DisposeCalls, Is.EqualTo(1));
		}

		[Test]
		public void ColorPaletteHandoffMovesItsGlobalSubscriptionAndPreservesSavedColor()
		{
			using var fixture = new Fixture();
			var previousMod = Game.ModData;
			var previousSettings = Game.Settings;
			try
			{
				var manager = new ColorPickerManagerInfo();
				var rules = new Ruleset(new Dictionary<string, ActorInfo> { { "world", new ActorInfo("world", manager) } },
					new Dictionary<string, WeaponInfo>(), new Dictionary<string, SoundInfo>(), new Dictionary<string, SoundInfo>(),
					new Dictionary<string, MusicInfo>(), null, new Dictionary<string, MiniYamlNode>());
				Game.ModData = Empty<ModData>();
				Set(Game.ModData, "defaultRules", new Lazy<Ruleset>(() => rules));
				Game.Settings = Empty<Settings>();
				Set(Game.Settings, "Player", new PlayerSettings { Color = Color.Blue });
				var assembly = typeof(ColorPickerManagerInfo).Assembly;
				var info = Activator.CreateInstance(assembly.GetType("OpenRA.Mods.Common.Traits.ColorPickerPaletteInfo"));
				var type = assembly.GetType("OpenRA.Mods.Common.Traits.ColorPickerPalette");
				var fresh = Activator.CreateInstance(type, new[] { info });
				var restored = FormatterServices.GetUninitializedObject(type);
				Set(restored, "info", info);
				Set(restored, "preferredColor", Color.Green);
				Set(restored, "color", Color.Yellow);
				fixture.Add(fresh);
				var handoff = GameSaveSnapshotHostResources.Prepare(fixture.World, new[]
				{
					new GameSaveSnapshotActor { Actor = fixture.Actor, Traits = new[] { restored } }
				});
				Assert.That(Subscribers(manager, "OnColorPickerColorUpdate", fresh), Is.EqualTo(1));
				handoff.Complete();
				Assert.That(Subscribers(manager, "OnColorPickerColorUpdate", fresh), Is.Zero);
				Assert.That(Subscribers(manager, "OnColorPickerColorUpdate", restored), Is.EqualTo(1));
				Assert.That(Get<Color>(restored, "preferredColor"), Is.EqualTo(Color.Green));
				Assert.That(Get<Color>(restored, "color"), Is.EqualTo(Color.Yellow));
				Get<Action<Color>>(manager, "OnColorPickerColorUpdate")(Color.Red);
				Assert.That(Get<Color>(restored, "preferredColor"), Is.EqualTo(Color.Red));
				Assert.That(Get<Color>(fresh, "preferredColor"), Is.EqualTo(Color.Blue));
				((INotifyActorDisposing)fresh).Disposing(fixture.Actor);
				((INotifyActorDisposing)restored).Disposing(fixture.Actor);
				Assert.That(Get<Delegate>(manager, "OnColorPickerColorUpdate"), Is.Null);
			}
			finally
			{
				Game.ModData = previousMod;
				Game.Settings = previousSettings;
			}
		}
	}
}
