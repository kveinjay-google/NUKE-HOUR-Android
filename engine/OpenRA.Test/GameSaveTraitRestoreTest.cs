using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class GameSaveTraitRestoreTest
	{
		const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		static T Empty<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
		static void Set(object instance, string name, object value) => instance.GetType().GetField(name, Members).SetValue(instance, value);
		static T Get<T>(object instance, string name) => (T)instance.GetType().GetField(name, Members).GetValue(instance);

		sealed class SavedTrait : IGameSaveTraitData
		{
			public MiniYaml Restored;
			public bool Omit;
			public List<MiniYamlNode> IssueTraitData(Actor self) => Omit ? null : new() { new("State", "saved") };
			public void ResolveTraitData(Actor self, MiniYaml data) => Restored = data;
		}

		sealed class AddedTrait : IGameSaveTraitData
		{
			public MiniYaml Restored;
			public List<MiniYamlNode> IssueTraitData(Actor self) => null;
			public void ResolveTraitData(Actor self, MiniYaml data) => Restored = data;
		}

		sealed class ThrowingSavedTrait : IGameSaveTraitData
		{
			public List<MiniYamlNode> IssueTraitData(Actor self) => throw new InvalidOperationException("save failed");
			public void ResolveTraitData(Actor self, MiniYaml data) { }
		}

		sealed class ThrowingRestoreTrait : IGameSaveTraitData
		{
			public int RestoreCount;
			public List<MiniYamlNode> IssueTraitData(Actor self) => new();
			public void ResolveTraitData(Actor self, MiniYaml data)
			{
				RestoreCount++;
				throw new InvalidDataException("restore failed");
			}
		}

		sealed class Fixture
		{
			public readonly World World = Empty<World>();
			public readonly OrderManager Manager = new(new EchoConnection());
			public readonly Dictionary<int, MiniYaml> Data = new();
			readonly object traits = Activator.CreateInstance(typeof(World).Assembly.GetType("OpenRA.TraitDictionary"), true);
			readonly SortedDictionary<uint, Actor> actors = new();

			public Fixture()
			{
				Set(World, "TraitDict", traits);
				Set(World, "actors", actors);
				Set(World, "OrderManager", Manager);
				Set(World, "gameSaveTraitData", Data);
				Set(World, "frameEndActions", new Queue<Action<World>>());
				Set(World, "WorldActor", Actor(0, "world"));
				World.Players = Array.Empty<Player>();
				World.SetLocalPauseState(true);
				Manager.World = World;
			}

			public Actor Actor(uint id, string type)
			{
				var actor = Empty<Actor>();
				Set(actor, "ActorID", id);
				Set(actor, "Info", new ActorInfo(type));
				Set(actor, "World", World);
				Set(actor, "<IsInWorld>k__BackingField", true);
				actors.Add(id, actor);
				return actor;
			}

			public Player Player(string name, uint actorID, bool local = false)
			{
				var player = Empty<Player>();
				Set(player, "InternalName", name);
				Set(player, "<World>k__BackingField", World);
				Set(player, "unlockRenderPlayer", Array.Empty<IUnlocksRenderPlayer>());
				Set(player, "PlayerActor", Actor(actorID, "player"));
				Set(player.PlayerActor, "<Owner>k__BackingField", player);
				World.Players = World.Players.Append(player).ToArray();
				if (local)
				{
					Set(World, "<LocalPlayer>k__BackingField", player);
					Set(World, "renderPlayer", player);
				}

				return player;
			}

			public void Add(Actor actor, object trait) => traits.GetType().GetMethod("AddTrait").Invoke(traits, new[] { actor, trait });
			public void Restore()
			{
				Set(World, "wasLoadingGameSave", true);
				World.Tick();
			}

			public MiniYaml Save()
			{
				World.RequestGameSave("test.orasav");
				var order = Get<List<Order>>(Manager, "localImmediateOrders").First(o => o.OrderString == "GameSaveTraitData");
				return MiniYaml.FromString(order.TargetString, null)[0].Value;
			}
		}

		Sound previousSound;
		Renderer previousRenderer;

		[SetUp]
		public void SetUp()
		{
			previousSound = Game.Sound;
			previousRenderer = Game.Renderer;
			Game.Sound = Empty<Sound>();
		}

		[TearDown]
		public void TearDown()
		{
			Game.Sound = previousSound;
			Game.Renderer = previousRenderer;
		}

		[Test]
		public void NewSaveCarriesActorTypeTraitAndOrdinalIdentity()
		{
			var fixture = new Fixture();
			fixture.Add(fixture.World.WorldActor, new SavedTrait());
			var data = fixture.Save();
			Assert.That(data.Value, Is.EqualTo("OpenRA.GameSaveTraitData/1"));
			Assert.That(data.NodeWithKey("ActorType").Value.Value, Is.EqualTo("world"));
			Assert.That(data.NodeWithKey("TraitType").Value.Value, Is.EqualTo(typeof(SavedTrait).FullName));
			Assert.That(data.NodeWithKey("TraitOrdinal").Value.Value, Is.EqualTo("0"));
		}

		[Test]
		public void SaveStartsANewTraitSnapshotBeforePublishingData()
		{
			var fixture = new Fixture();
			fixture.Add(fixture.World.WorldActor, new SavedTrait());
			fixture.World.RequestGameSave("test.orasav");
			Assert.That(Get<List<Order>>(fixture.Manager, "localImmediateOrders").Select(o => o.OrderString),
				Is.EqualTo(new[] { "BeginGameSaveTraits", "GameSaveTraitData", "CreateGameSave" }));
		}

		[Test]
		public void TraitSaveFailureCannotPublishAPartialSnapshot()
		{
			var fixture = new Fixture();
			fixture.Add(fixture.World.WorldActor, new SavedTrait());
			fixture.Add(fixture.World.WorldActor, new ThrowingSavedTrait());
			Assert.Throws<InvalidOperationException>(() => fixture.World.RequestGameSave("test.orasav"));
			Assert.That(Get<List<Order>>(fixture.Manager, "localImmediateOrders"), Is.Empty);
		}

		[Test]
		public void AddedTraitCannotReceiveAnotherTraitsSavedData()
		{
			var source = new Fixture();
			source.Add(source.World.WorldActor, new SavedTrait());
			var destination = new Fixture();
			var added = new AddedTrait();
			var saved = new SavedTrait();
			destination.Add(destination.World.WorldActor, added);
			destination.Add(destination.World.WorldActor, saved);
			destination.Data.Add(0, source.Save());
			destination.Restore();
			Assert.That(added.Restored, Is.Null);
			Assert.That(saved.Restored.NodeWithKey("State").Value.Value, Is.EqualTo("saved"));
		}

		[Test]
		public void PlayerIdentitySurvivesPlayerActorNumberChanges()
		{
			var source = new Fixture();
			source.Add(source.Player("Multi1", 2).PlayerActor, new SavedTrait());
			var destination = new Fixture();
			var otherPlayer = new SavedTrait();
			destination.Add(destination.Player("Multi2", 3).PlayerActor, otherPlayer);
			var saved = new SavedTrait();
			destination.Add(destination.Player("Multi1", 5).PlayerActor, saved);
			destination.Data.Add(0, source.Save());
			destination.Restore();
			Assert.That(otherPlayer.Restored, Is.Null);
			Assert.That(saved.Restored.NodeWithKey("State").Value.Value, Is.EqualTo("saved"));
		}

		[Test]
		public void SameTypeOrdinalIncludesTraitsThatOmitTheirSavedData()
		{
			var source = new Fixture();
			source.Add(source.World.WorldActor, new SavedTrait { Omit = true });
			source.Add(source.World.WorldActor, new SavedTrait());
			var data = source.Save();
			Assert.That(data.NodeWithKeyOrDefault("TraitOrdinal")?.Value.Value, Is.EqualTo("1"));
			var destination = new Fixture();
			var first = new SavedTrait { Omit = true };
			var second = new SavedTrait();
			destination.Add(destination.World.WorldActor, first);
			destination.Add(destination.World.WorldActor, second);
			destination.Data.Add(1, data);
			destination.Restore();
			Assert.That(first.Restored, Is.Null);
			Assert.That(second.Restored.NodeWithKey("State").Value.Value, Is.EqualTo("saved"));
		}

		[TestCase("ActorID", "-1")]
		[TestCase("ActorID", "4294967296")]
		[TestCase("ActorType", "")]
		[TestCase("TraitType", "")]
		[TestCase("TraitOrdinal", "-1")]
		[TestCase("TraitOrdinal", "2147483648")]
		[TestCase("TraitOrdinal", "invalid")]
		[TestCase("Player", "")]
		public void InvalidIdentityFailsBeforeApplyingAnyRecord(string key, string value)
		{
			var fixture = new Fixture();
			var saved = new SavedTrait();
			fixture.Add(fixture.World.WorldActor, saved);
			var data = fixture.Save();
			var invalid = new MiniYaml("OpenRA.GameSaveTraitData/1", data.Nodes.Where(n => n.Key != key)
				.Append(new MiniYamlNode(key, value)));
			fixture.Data.Add(0, data);
			fixture.Data.Add(1, invalid);
			fixture.Restore();
			Assert.That(fixture.Manager.ServerError, Is.Not.Null);
			Assert.That(saved.Restored, Is.Null);
		}

		[Test]
		public void ChangedActorTypeCannotReceiveAnIdentityRecordByNumericIndex()
		{
			var source = new Fixture();
			source.Add(source.Actor(1, "e1"), new SavedTrait());
			var destination = new Fixture();
			var saved = new SavedTrait();
			destination.Add(destination.Actor(1, "e2"), saved);
			destination.Data.Add(0, source.Save());
			destination.Restore();
			Assert.That(destination.Manager.ServerError, Is.Not.Null);
			Assert.That(saved.Restored, Is.Null);
		}

		[Test]
		public void LegacyUnknownIndexDoesNotSuppressFollowingKnownRecord()
		{
			var fixture = new Fixture();
			var saved = new SavedTrait();
			fixture.Add(fixture.World.WorldActor, saved);
			fixture.Data.Add(100, new MiniYaml(null));
			fixture.Data.Add(0, new MiniYaml(null, new[] { new MiniYamlNode("State", "legacy") }));
			fixture.Restore();
			Assert.That(saved.Restored?.NodeWithKey("State").Value.Value, Is.EqualTo("legacy"));
		}

		[TestCase("OpenRA.GameSaveTraitData/2")]
		[TestCase("unrecognized")]
		public void UnknownRecordVersionFailsBeforeAnyTraitIsRestored(string marker)
		{
			var fixture = new Fixture();
			var saved = new SavedTrait();
			fixture.Add(fixture.World.WorldActor, saved);
			fixture.Data.Add(0, new MiniYaml(marker));
			fixture.Restore();
			Assert.That(fixture.Manager.ServerError, Is.Not.Null);
			Assert.That(saved.Restored, Is.Null);
		}

		[Test]
		public void DuplicateDestinationFailsBeforeApplyingTheFirstRecord()
		{
			var fixture = new Fixture();
			var saved = new SavedTrait();
			fixture.Add(fixture.World.WorldActor, saved);
			var data = fixture.Save();
			fixture.Data.Add(0, data);
			fixture.Data.Add(1, data);
			fixture.Restore();
			Assert.That(fixture.Manager.ServerError, Is.Not.Null);
			Assert.That(saved.Restored, Is.Null);
		}

		[Test]
		public void AFailedTraitRestorationStopsFurtherTicksAndRetries()
		{
			var fixture = new Fixture();
			var trait = new ThrowingRestoreTrait();
			fixture.Add(fixture.World.WorldActor, trait);
			fixture.Data.Add(0, fixture.Save());
			fixture.Restore();
			fixture.World.Tick();
			Assert.That(fixture.Manager.GameSaveRestorationFailed, Is.True);
			Assert.That(fixture.World.WorldTick, Is.Zero);
			Assert.That(trait.RestoreCount, Is.EqualTo(1));
		}

		public class WindowProxy : DispatchProxy
		{
			protected override object Invoke(MethodInfo method, object[] arguments)
			{
				if (method.Name == "get_NativeWindowSize")
					return new Size(1000, 750);

				throw new NotSupportedException(method.Name);
			}
		}

		static (GameSaveViewportManager Trait, Viewport Viewport) View(Fixture fixture)
		{
			Game.Renderer = Empty<Renderer>();
			Set(Game.Renderer, "<Window>k__BackingField", DispatchProxy.Create<IPlatformWindow, WindowProxy>());
			var renderer = Empty<WorldRenderer>();
			Set(renderer, "World", fixture.World);
			Set(renderer, "TileSize", new Size(64, 32));
			Set(renderer, "TileScale", 1024);
			var viewport = Empty<Viewport>();
			Set(viewport, "worldRenderer", renderer);
			Set(viewport, "graphicSettings", new GraphicSettings());
			Set(viewport, "mapBounds", new Rectangle(0, 0, 4000, 2400));
			Set(viewport, "viewportSize", new int2(800, 600));
			Set(viewport, "zoom", 1.25f);
			Set(viewport, "<MinZoom>k__BackingField", 0.5f);
			Set(viewport, "<MaxZoom>k__BackingField", 2f);
			viewport.SetObscuredHorizontalMargins(0, 250);
			Set(viewport, "<CenterLocation>k__BackingField", new int2(1600, 1000));
			Set(renderer, "<Viewport>k__BackingField", viewport);
			var trait = new GameSaveViewportManager();
			((IWorldLoaded)trait).WorldLoaded(fixture.World, renderer);
			return (trait, viewport);
		}

		[Test]
		public void ViewportSavesExactCenterZoomAndHumanIdentity()
		{
			var fixture = new Fixture();
			var player = fixture.Player("Multi2", 2, true);
			var (trait, viewport) = View(fixture);
			var data = new MiniYaml(null, ((IGameSaveTraitData)trait).IssueTraitData(player.PlayerActor));
			Assert.That(data.NodeWithKeyOrDefault("ViewportCenter")?.Value.Value, Is.EqualTo(FieldSaver.FormatValue(viewport.CenterLocation)));
			Assert.That(data.NodeWithKeyOrDefault("ViewportZoom")?.Value.Value, Is.EqualTo("1.25"));
			Assert.That(data.NodeWithKeyOrDefault("LocalPlayer")?.Value.Value, Is.EqualTo("Multi2"));
		}

		[Test]
		public void LegacyViewportRestorationDoesNotApplySidebarOffsetTwice()
		{
			var fixture = new Fixture();
			var player = fixture.Player("Multi1", 2, true);
			var (trait, viewport) = View(fixture);
			var center = viewport.CenterLocation;
			var data = new MiniYaml(null, new[] { new MiniYamlNode("Viewport", FieldSaver.FormatValue(viewport.CenterPosition)) });
			viewport.Scroll(new float2(150, 100), false);
			((IGameSaveTraitData)trait).ResolveTraitData(player.PlayerActor, data);
			Assert.That(viewport.CenterLocation, Is.EqualTo(center));
		}

		[Test]
		public void ViewportRestoresExactCenterAndZoomAcrossRepeatedLoads()
		{
			var fixture = new Fixture();
			var player = fixture.Player("Multi1", 2, true);
			var (trait, viewport) = View(fixture);
			var center = new int2(1601, 1003);
			Set(viewport, "<CenterLocation>k__BackingField", center);
			var data = new MiniYaml(null, ((IGameSaveTraitData)trait).IssueTraitData(player.PlayerActor));
			for (var i = 0; i < 3; i++)
			{
				viewport.AdjustZoom(-0.4f);
				viewport.SetObscuredHorizontalMargins(0, 250);
				viewport.Scroll(new float2(100, 80), false);
				((IGameSaveTraitData)trait).ResolveTraitData(player.PlayerActor, data);
				viewport.SetObscuredHorizontalMargins(0, 250);
				Assert.That(viewport.CenterLocation, Is.EqualTo(center));
				Assert.That(viewport.Zoom, Is.EqualTo(1.25f));
				data = new MiniYaml(null, ((IGameSaveTraitData)trait).IssueTraitData(player.PlayerActor));
			}
		}

		[TestCase("NaN")]
		[TestCase("Infinity")]
		[TestCase("0")]
		[TestCase("-1")]
		public void ViewportRejectsInvalidSavedZoomWithoutChangingTheView(string zoom)
		{
			var fixture = new Fixture();
			var player = fixture.Player("Multi1", 2, true);
			var (trait, viewport) = View(fixture);
			var center = viewport.CenterLocation;
			var data = new MiniYaml(null, new[]
			{
				new MiniYamlNode("ViewportCenter", "1800,1200"), new MiniYamlNode("ViewportZoom", zoom)
			});
			Assert.Throws<InvalidDataException>(() => ((IGameSaveTraitData)trait).ResolveTraitData(player.PlayerActor, data));
			Assert.That(viewport.CenterLocation, Is.EqualTo(center));
			Assert.That(viewport.Zoom, Is.EqualTo(1.25f));
		}

		[Test]
		public void ViewportRefusesToHideWrongHumanControlBehindARestoredCamera()
		{
			var fixture = new Fixture();
			var player = fixture.Player("Multi2", 2, true);
			var (trait, _) = View(fixture);
			var data = new MiniYaml(null, new[] { new MiniYamlNode("LocalPlayer", "Multi1") });
			Assert.Throws<InvalidDataException>(() => ((IGameSaveTraitData)trait).ResolveTraitData(player.PlayerActor, data));
		}

		[Test]
		public void ObserverCanRestoreAnExplicitUnrestrictedView()
		{
			var fixture = new Fixture();
			var player = fixture.Player("Multi1", 2);
			fixture.World.RenderPlayer = player;
			var (trait, _) = View(fixture);
			var data = new MiniYaml(null, new[] { new MiniYamlNode("RenderPlayerName", "") });
			((IGameSaveTraitData)trait).ResolveTraitData(player.PlayerActor, data);
			Assert.That(fixture.World.RenderPlayer, Is.Null);
		}

		[Test]
		public void ObserverRestoresViewPlayerByNameAfterActorNumbersChange()
		{
			var fixture = new Fixture();
			var player = fixture.Player("Multi1", 8);
			var (trait, _) = View(fixture);
			var data = new MiniYaml(null, new[]
			{
				new MiniYamlNode("RenderPlayerName", "Multi1"), new MiniYamlNode("RenderPlayer", "2")
			});
			((IGameSaveTraitData)trait).ResolveTraitData(player.PlayerActor, data);
			Assert.That(fixture.World.RenderPlayer, Is.SameAs(player));
		}

		[Test]
		public void HumanWithUnlockedViewCanRestoreAnUnrestrictedView()
		{
			var fixture = new Fixture();
			var player = fixture.Player("Multi1", 2, true);
			player.WinState = WinState.Lost;
			var (trait, _) = View(fixture);
			var data = new MiniYaml(null, new[] { new MiniYamlNode("RenderPlayerName", "") });
			((IGameSaveTraitData)trait).ResolveTraitData(player.PlayerActor, data);
			Assert.That(fixture.World.RenderPlayer, Is.Null);
		}

		[Test]
		public void MissingLegacyViewPlayerFailsBeforeMovingTheCamera()
		{
			var fixture = new Fixture();
			var player = fixture.Player("Multi1", 2);
			var (trait, viewport) = View(fixture);
			var center = viewport.CenterLocation;
			var data = new MiniYaml(null, new[]
			{
				new MiniYamlNode("RenderPlayer", "99"), new MiniYamlNode("ViewportCenter", "1800,1200")
			});
			Assert.Throws<InvalidDataException>(() => ((IGameSaveTraitData)trait).ResolveTraitData(player.PlayerActor, data));
			Assert.That(viewport.CenterLocation, Is.EqualTo(center));
		}

		[TestCase("100", 2f)]
		[TestCase("0.001", 0.5f)]
		public void SavedZoomIsClampedToTheCurrentDeviceRange(string savedZoom, float expectedZoom)
		{
			var fixture = new Fixture();
			var player = fixture.Player("Multi1", 2, true);
			var (trait, viewport) = View(fixture);
			var data = new MiniYaml(null, new[] { new MiniYamlNode("ViewportZoom", savedZoom) });
			((IGameSaveTraitData)trait).ResolveTraitData(player.PlayerActor, data);
			Assert.That(viewport.Zoom, Is.EqualTo(expectedZoom));
		}

		[Test]
		public void ControlGroupRestoreSkipsRemovedGroupsAndReplacesMembership()
		{
			var fixture = new Fixture();
			var player = fixture.Player("Multi1", 2, true);
			var oldActor = fixture.Actor(3, "e1");
			var savedActor = fixture.Actor(4, "e1");
			Set(oldActor, "<Owner>k__BackingField", player);
			Set(savedActor, "<Owner>k__BackingField", player);
			var info = new ControlGroupsInfo();
			Set(info, "Groups", new[] { "1", "2" });
			var groups = new ControlGroups(fixture.World, info);
			groups.AddToControlGroup(oldActor, 0);
			var data = new MiniYaml(null, new[]
			{
				new MiniYamlNode("Groups", new MiniYaml(null, new[]
				{
					new MiniYamlNode("9", "3"), new MiniYamlNode("0", "4")
				}))
			});
			((IGameSaveTraitData)groups).ResolveTraitData(fixture.World.WorldActor, data);
			Assert.That(groups.GetActorsInControlGroup(0).Select(a => a.ActorID), Is.EqualTo(new uint[] { 4 }));
		}

		[Test]
		public void ControlGroupRestoreKeepsOnlyExistingOwnedActorsOnce()
		{
			var fixture = new Fixture();
			var player = fixture.Player("Multi1", 2, true);
			var enemy = fixture.Player("Multi2", 3);
			var owned = fixture.Actor(4, "e1");
			var captured = fixture.Actor(5, "e1");
			var disposed = fixture.Actor(6, "e1");
			Set(owned, "<Owner>k__BackingField", player);
			Set(captured, "<Owner>k__BackingField", enemy);
			Set(disposed, "<Owner>k__BackingField", player);
			Set(disposed, "<Disposed>k__BackingField", true);
			var groups = new ControlGroups(fixture.World, new ControlGroupsInfo());
			var data = new MiniYaml(null, new[]
			{
				new MiniYamlNode("Groups", new MiniYaml(null, new[] { new MiniYamlNode("0", "4,4,5,6,99") }))
			});
			((IGameSaveTraitData)groups).ResolveTraitData(fixture.World.WorldActor, data);
			Assert.That(groups.GetActorsInControlGroup(0).Select(a => a.ActorID), Is.EqualTo(new uint[] { 4 }));
		}
	}
}
