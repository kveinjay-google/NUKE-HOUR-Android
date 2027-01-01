#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is
 * made available under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version.
 */
#endregion

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Saves;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Primitives;
using OpenRA.Saves;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class MapPerformanceTest
	{
		const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Instance;

		static T Empty<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));

		static void Set(object obj, string field, object value)
		{
			obj.GetType().GetField(field, Instance | BindingFlags.Public).SetValue(obj, value);
		}

		// Build the normal per-player state and render queues without starting SDL or a local server.
		static FrozenUnderFog FogWith(params FrozenActor[] actors)
		{
			var fog = Empty<FrozenUnderFog>();
			var state = typeof(FrozenUnderFog).GetNestedType("FrozenState", BindingFlags.NonPublic);
			var states = Array.CreateInstance(state, actors.Length);
			var dictionary = Activator.CreateInstance(typeof(PlayerDictionary<>).MakeGenericType(state));
			var byPlayer = (IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(typeof(Player), state));
			for (var i = 0; i < actors.Length; i++)
			{
				var entry = Activator.CreateInstance(state, new object[] { actors[i] });
				Set(actors[i], "frozenTrait", fog);
				states.SetValue(entry, i);
				if (actors[i].Viewer != null)
					byPlayer.Add(actors[i].Viewer, entry);
			}

			Set(dictionary, "valueByPlayerIndex", states);
			Set(dictionary, "valueByPlayer", byPlayer);
			Set(fog, "frozenStates", dictionary);
			Set(fog, "created", true);
			return fog;
		}

		static Actor RendererFor(params Player[] viewers)
		{
			var world = Empty<World>();
			world.Players = viewers;
			var screenMap = Empty<ScreenMap>();
			foreach (var field in new[] { "addOrUpdateFrozenActors", "removeFrozenActors" })
				Set(screenMap, field, new Cache<Player, HashSet<FrozenActor>>(_ => new HashSet<FrozenActor>()));
			Set(world, "ScreenMap", screenMap);
			var actor = Empty<Actor>();
			Set(actor, "World", world);
			Set(actor, "renders", Array.Empty<IRender>());
			Set(actor, "renderModifiers", Array.Empty<IRenderModifier>());
			Set(actor, "mouseBounds", Array.Empty<IMouseBounds>());
			return actor;
		}

		[Test]
		public void FogSkipsCleanPlayerScansAndWakesForVisibilityChanges()
		{
			var viewer = Empty<Player>();
			var actor = RendererFor(viewer);
			var frozen = Empty<FrozenActor>();
			Set(frozen, "<Viewer>k__BackingField", viewer);
			Set(frozen, "visibilityModifiers", Array.Empty<IVisibilityModifier>());
			var fog = FogWith(frozen);
			var render = (ITickRender)fog;
			render.TickRender(null, actor);
			var clean = typeof(FrozenUnderFog).GetField("renderablesCurrent", Instance);
			Assert.That(clean, Is.Not.Null, "Repeated unchanged frames must bypass the per-player scan.");
			Assert.That(clean.GetValue(fog), Is.True);

			var shroud = Empty<Shroud>();
			var layer = typeof(Shroud).GetField("resolvedType", Instance).FieldType;
			Set(shroud, "resolvedType", Activator.CreateInstance(layer, new object[] { default(MapGridType), new Size(1, 1) }));
			Set(shroud, "fogEnabled", true);
			Set(frozen, "shroud", shroud);
			Set(frozen, "Footprint", new[] { default(PPos) });
			frozen.UpdateVisibilityNextTick = true;
			frozen.Tick();
			Assert.That(frozen.Visible, Is.True);
			Assert.That(frozen.Shrouded, Is.True);
			Assert.That(frozen.NeedRenderables, Is.True);
			Assert.That(clean.GetValue(fog), Is.False);
			render.TickRender(null, actor);
			Assert.That(frozen.NeedRenderables, Is.False);
			Assert.That(clean.GetValue(fog), Is.True);
			Assert.That(fog.VisibilityHash, Is.Zero);
		}

		[Test]
		public void FogRefreshFromGpsOnlyReplacesTheRequestedView()
		{
			var actor = RendererFor(Empty<Player>(), Empty<Player>());
			Set(actor, "<Targetables>k__BackingField", Array.Empty<ITargetable>());
			Set(actor, "<EnabledTargetablePositions>k__BackingField", new ITargetablePositions[1]);
			Set(actor, "enabledTargetableWorldPositions", Array.Empty<WPos>());
			var first = Empty<FrozenActor>();
			var second = Empty<FrozenActor>();
			Set(second, "actor", actor);
			Set(second, "targetablePositions", new List<WPos>());
			Set(second, "tooltips", Array.Empty<ITooltip>());
			first.Renderables = second.Renderables = new IRenderable[] { Empty<SpriteRenderable>() };
			var fog = (ITickRender)FogWith(first, second);
			fog.TickRender(null, actor);
			var refresh = (Delegate)typeof(OpenRA.Mods.Cnc.Traits.FrozenUnderFogUpdatedByGps)
				.GetField("Refresh", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
			refresh.DynamicInvoke(null, null, null, second);
			Assert.That(second.NeedRenderables, Is.True);
			fog.TickRender(null, actor);
			Assert.That(second.NeedRenderables, Is.False);
			Assert.That(second.Renderables, Is.Empty);
			Assert.That(first.Renderables.Length, Is.EqualTo(1));
		}

		[Test]
		public void RestoredFogRechecksPendingViewsAndRetainsRememberedBounds()
		{
			var first = Empty<FrozenActor>();
			var second = Empty<FrozenActor>();
			var bounds = new[] { new Rectangle(3, 4, 5, 6) };
			first.ScreenBounds = second.ScreenBounds = bounds;
			var fog = FogWith(first, second);
			var actor = RendererFor(Empty<Player>(), Empty<Player>());
			((ITickRender)fog).TickRender(null, actor);
			// A previous save can contain pending views without any runtime-only dirty hint.
			Set(second, "<NeedRenderables>k__BackingField", true);
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var data = codec.Capture(new Dictionary<string, object> { ["fog"] = fog, ["first"] = first, ["second"] = second });
			var restored = codec.Restore(data);
			var pending = (FrozenActor)restored["second"];
			Assert.That(pending.NeedRenderables, Is.True);
			((ITickRender)restored["fog"]).TickRender(null, actor);
			Assert.That(pending.NeedRenderables, Is.False);
			Assert.That(pending.ScreenBounds, Is.Empty);
			Assert.That(((FrozenActor)restored["first"]).ScreenBounds, Is.EqualTo(bounds));
		}

		[Test]
		public void OrientationSyncPreservesLazyInitializationAndAvoidsBoxing()
		{
			var body = (BodyOrientation)FormatterServices.GetUninitializedObject(typeof(BodyOrientation));
			var count = 0;
			var facings = new Lazy<int>(() => { count++; return 32; });
			typeof(BodyOrientation).GetField("quantizedFacings", Instance).SetValue(body, facings);
			var factory = typeof(Sync).GetMethod("GenerateIosHashFunc", BindingFlags.NonPublic | BindingFlags.Static);
			var read = (Func<object, int>)factory.Invoke(null, new object[] { typeof(BodyOrientation) });
			Assert.That(count, Is.Zero);
			Assert.That(read(body), Is.EqualTo(32));
			var start = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 10000; i++)
				read(body);

			var allocation = GC.GetAllocatedBytesForCurrentThread() - start;
			Assert.That(count, Is.EqualTo(1));
			Assert.That(allocation, Is.Zero);
		}

		[Test]
		public void UnchangedSpritesStillTickAndObserveVisibilityAndOffset()
		{
			var animation = (Animation)FormatterServices.GetUninitializedObject(typeof(Animation));
			var ticks = 0;
			var disabled = false;
			var paused = false;
			var offset = WVec.Zero;
			typeof(Animation).GetField("paused", Instance).SetValue(animation, (Func<bool>)(() => paused));
			typeof(Animation).GetField("tickAlways", Instance).SetValue(animation, true);
			typeof(Animation).GetField("tickFunc", Instance).SetValue(animation, (Action)(() => ticks++));
			var sprite = new AnimationWithOffset(animation, () => offset, () => disabled);
			var type = typeof(RenderSprites).GetNestedType("AnimationWrapper", BindingFlags.NonPublic);
			var wrapper = Activator.CreateInstance(type, new object[] { sprite, null, false });
			var tick = (Func<bool>)type.GetMethod("Tick").CreateDelegate(typeof(Func<bool>), wrapper);
			Assert.That(tick(), Is.True);
			Assert.That(tick(), Is.False);
			disabled = true;
			Assert.That(tick(), Is.True);
			paused = true;
			offset = new WVec(1, -2, 3);
			Assert.That(tick(), Is.True);
			Assert.That(tick(), Is.False);
			Assert.That(ticks, Is.EqualTo(3));
		}
	}
}
