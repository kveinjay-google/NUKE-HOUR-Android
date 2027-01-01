// Copyright (c) The OpenRA Developers and Contributors
// This file is part of OpenRA, licensed under the GNU General Public License v3.

using System;
using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	public partial class Ra2CrateRewardTest
	{
		[TestCase("collector")]
		[TestCase("footcollector")]
		public void R6VisibilityMatchesOccupiedCellsDuringMovement(string type)
		{
			var enemy = world.Players.Single(p => p.InternalName == "Enemy");
			// Keep synthetic off-map and custom-layer positions out of the actor map.
			using var actor = world.CreateActor(false, type, new TypeDictionary { new OwnerInit(enemy), new LocationInit(mine) });
			var mobile = actor.Trait<Mobile>();
			var fog = new HiddenUnderFog(new HiddenUnderFogInfo());
			var shroud = new HiddenUnderShroud(new HiddenUnderShroudInfo());
			var scout = new object();
			var seen = new PPos(4, 4);
			var dark = new CPos(5, 4);
			owner.Shroud.AddSource(scout, Shroud.SourceType.Visibility, new[] { seen });
			Tick(1);
			Assert.That(owner.Shroud.FogEnabled, Is.True);
			Assert.That(owner.Shroud.IsVisible(mine), Is.True);
			Assert.That(owner.Shroud.IsVisible(dark), Is.False);

			void Check(CPos from, CPos to)
			{
				mobile.SetLocation(from, mobile.FromSubCell, to, mobile.ToSubCell);
				var cells = actor.OccupiesSpace.OccupiedCells();
				Assert.That(fog.IsVisible(actor, owner), Is.EqualTo(owner.Shroud.AnyVisible(cells)), $"Fog {from} -> {to}");
				Assert.That(shroud.IsVisible(actor, owner), Is.EqualTo(owner.Shroud.AnyExplored(cells)), $"Shroud {from} -> {to}");
			}

			Check(mine, mine);
			Check(mine, dark);
			Assert.That(fog.IsVisible(actor, owner), Is.EqualTo(type == "collector"));
			Check(dark, mine);
			Check(new CPos(-1, -1), mine);
			Check(mine, new CPos(90, 30));
			Check(new CPos(4, 4, 2), dark);
			Check(dark, dark);
			Assert.That(fog.IsVisible(actor, null), Is.True);
			Assert.That(shroud.IsVisible(actor, enemy), Is.True);

			// An edge cell outside playable bounds may project into sight. Visibility checks
			// projection directly while exploration first checks the unprojected map bounds.
			var projected = world.Map.ProjectedCellsCovering(new MPos(0, 4));
			var original = projected.Single();
			try
			{
				projected[0] = seen;
				Check(new CPos(0, 4), new CPos(0, 4));
				Assert.That(fog.IsVisible(actor, owner), Is.True);
				Assert.That(shroud.IsVisible(actor, owner), Is.False);
			}
			finally
			{
				projected[0] = original;
			}

			Check(mine, mine);
			owner.Shroud.RemoveSource(scout);
			Tick(1);
			Check(mine, mine);
			Assert.That(fog.IsVisible(actor, owner), Is.False);
			Assert.That(shroud.IsVisible(actor, owner), Is.True);
		}

		[Test]
		public void R6VisibilityKeepsBuildingFootprintAndRespondsToCloaking()
		{
			var enemy = world.Players.Single(p => p.InternalName == "Enemy");
			var building = Create("base", mine, enemy);
			var fog = new HiddenUnderFog(new HiddenUnderFogInfo());
			var shroud = new HiddenUnderShroud(new HiddenUnderShroudInfo());
			Assert.That(fog.IsVisible(building, owner), Is.False);
			Assert.That(shroud.IsVisible(building, owner), Is.False);
			owner.Shroud.AddSource(new object(), Shroud.SourceType.Visibility, new[] { new PPos(4, 4) });
			Tick(1);
			Assert.That(fog.IsVisible(building, owner), Is.True);
			Assert.That(shroud.IsVisible(building, owner), Is.True);

			var unit = Create("collector", new CPos(6, 4), enemy);
			var viewer = Create("collector", new CPos(7, 4));
			var targetable = new Targetable(new TargetableInfo());
			((INotifyCreated)targetable).Created(unit);
			var cloak = unit.Trait<Cloak>();
			Assert.That(cloak.IsTraitDisabled, Is.True);
			Assert.That(targetable.TargetableBy(unit, viewer), Is.True);
			var token = unit.GrantCondition("crate-cloak");
			Tick(cloak.Info.InitialDelay + 1);
			Assert.That(cloak.Cloaked, Is.True);
			Assert.That(targetable.TargetableBy(unit, viewer), Is.False);
			Assert.That(targetable.TargetableBy(unit, building), Is.True);
			unit.RevokeCondition(token);
			Assert.That(targetable.TargetableBy(unit, viewer), Is.True);
		}

		[Test]
		public void StableCloakTicksDoNotAllocateEffectClosures()
		{
			var unit = Create("collector", mine);
			var cloak = unit.Trait<Cloak>();
			ITick tick = cloak;
			void VerifyStable(bool expected)
			{
				for (var i = 0; i < 64; i++)
					tick.Tick(unit);

				var start = GC.GetAllocatedBytesForCurrentThread();
				for (var i = 0; i < 2048; i++)
					tick.Tick(unit);

				var allocated = GC.GetAllocatedBytesForCurrentThread() - start;
				Assert.That(cloak.Cloaked, Is.EqualTo(expected));
				Assert.That(allocated, Is.LessThan(1024));
			}

			VerifyStable(false);
			var token = unit.GrantCondition("crate-cloak");
			VerifyStable(true);
			cloak.Uncloak(2);
			tick.Tick(unit);
			Assert.That(cloak.Cloaked, Is.False);
			tick.Tick(unit);
			Assert.That(cloak.Cloaked, Is.True);
			unit.RevokeCondition(token);
			tick.Tick(unit);
			VerifyStable(false);
		}

		[Test]
		public void R6VisibilityWarmedQueriesAvoidFootprintAndClosureAllocations()
		{
			var enemy = world.Players.Single(p => p.InternalName == "Enemy");
			var actor = Create("collector", mine, enemy);
			var viewer = Create("collector", new CPos(6, 4));
			var building = Create("base", new CPos(7, 4), enemy);
			var fog = new HiddenUnderFog(new HiddenUnderFogInfo());
			var shroud = new HiddenUnderShroud(new HiddenUnderShroudInfo());
			var withCloak = new Targetable(new TargetableInfo());
			var withoutCloak = new Targetable(new TargetableInfo());
			((INotifyCreated)withCloak).Created(actor);
			((INotifyCreated)withoutCloak).Created(building);
			Assert.That(withoutCloak.TargetableBy(building, null), Is.True);
			owner.Shroud.AddSource(new object(), Shroud.SourceType.Visibility, new[] { new PPos(4, 4) });
			Tick(1);

			int Queries() => (fog.IsVisible(actor, owner) ? 1 : 0) + (shroud.IsVisible(actor, owner) ? 1 : 0)
				+ (withCloak.TargetableBy(actor, viewer) ? 1 : 0) + (withoutCloak.TargetableBy(building, viewer) ? 1 : 0);
			for (var i = 0; i < 64; i++)
				Queries();

			var total = 0;
			var start = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 2048; i++)
				total += Queries();
			var allocated = GC.GetAllocatedBytesForCurrentThread() - start;
			TestContext.WriteLine($"2048 combined footprint and targetability queries allocated {allocated} bytes.");
			Assert.That(total, Is.EqualTo(2048 * 4));
			Assert.That(allocated, Is.LessThan(2048L));
		}
	}
}
