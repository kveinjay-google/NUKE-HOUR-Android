using System.Linq;
using OpenRA.Mods.Common.Traits;
using NUnit.Framework;
using OpenRA.Mods.RA2.Traits;

namespace OpenRA.Test
{
	public partial class ChronoInfantryTemporalRuntimeTest
	{
		[TestCase("chronotank", false, true, true)]
		[TestCase("chronoship", true, false, true)]
		[TestCase("chronoamphibious", false, true, false)]
		[TestCase("chronoamphibious", true, false, false)]
		[TestCase("chronotank", false, false, false)]
		[TestCase("chronoship", true, true, false)]
		public void ChronosphereCrossTerrainLandsAtExactDestination(string type, bool sourceWater, bool targetWater, bool dies)
		{
			var source = new CPos(4, 4);
			var destination = new CPos(12, 4);
			world.Map.Tiles[source] = new TerrainTile((ushort)(sourceWater ? 1 : 0), 0);
			world.Map.Tiles[destination] = new TerrainTile((ushort)(targetWater ? 1 : 0), 0);
			var unit = Create(type, source);
			var caster = Create("victim", new CPos(2, 2));
			var chrono = unit.Trait<ChronoshiftableWithSpriteEffect>();
			Assert.That(chrono.CanChronoshiftTo(unit, destination), Is.True);
			Assert.That(chrono.Teleport(unit, destination, 0, false, caster), Is.True);
			Tick(3);
			Assert.That(unit.Location, Is.EqualTo(destination));
			Assert.That(unit.IsDead, Is.EqualTo(dies));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void ChronosphereKillsFriendlyAndEnemyTransportCargoAtInvalidLanding(bool enemy)
		{
			var destination = new CPos(12, 4);
			world.Map.Tiles[destination] = new TerrainTile(1, 0);
			var unit = Create("chronotransport", new CPos(4, 4), enemy ? world.Players.First(p => p.InternalName == "Enemy") : owner);
			var passenger = LoadPassenger(unit, "chronopassenger");
			var caster = Create("victim", new CPos(2, 2));
			unit.Trait<ChronoshiftableWithSpriteEffect>().Teleport(unit, destination, 0, false, caster);
			Tick(3);
			Assert.That(unit.IsDead, Is.True);
			Assert.That(passenger.IsDead, Is.True);
			Assert.That(unit.Location, Is.EqualTo(destination));
		}

		[Test]
		public void ChronosphereInfantryStillDiesAtOriginAndDisabledTraitCannotTeleport()
		{
			var destination = new CPos(12, 4);
			world.Map.Tiles[destination] = new TerrainTile(1, 0);
			var unit = Create("chronomortal", new CPos(4, 4));
			var caster = Create("victim", new CPos(2, 2));
			var chrono = unit.Trait<ChronoshiftableWithSpriteEffect>();
			var token = unit.GrantCondition("chrono-disabled");
			Assert.That(chrono.CanChronoshiftTo(unit, destination), Is.False);
			Assert.That(chrono.Teleport(unit, destination, 0, false, caster), Is.False);
			unit.RevokeCondition(token);
			Assert.That(chrono.CanChronoshiftTo(unit, destination), Is.True);
			chrono.Teleport(unit, destination, 0, false, caster);
			Tick(3);
			Assert.That(unit.IsDead, Is.True);
			Assert.That(unit.Location, Is.EqualTo(new CPos(4, 4)));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void ChronosphereDistinguishesWaterFromBridgeDeck(bool destinationOnBridge)
		{
			var source = new CPos(4, 4, CustomMovementLayerType.ElevatedBridge);
			var destination = new CPos(12, 4, destinationOnBridge ? CustomMovementLayerType.ElevatedBridge : (byte)0);
			world.Map.Tiles[new CPos(4, 4)] = new TerrainTile(1, 0);
			world.Map.Tiles[new CPos(12, 4)] = new TerrainTile(1, 0);
			var unit = Create("chronotank", source);
			var caster = Create("victim", new CPos(2, 2));
			var chrono = unit.Trait<ChronoshiftableWithSpriteEffect>();
			Assert.That(chrono.CanChronoshiftTo(unit, destination), Is.True);
			chrono.Teleport(unit, destination, 0, false, caster);
			Tick(3);
			Assert.That(unit.Location, Is.EqualTo(destination));
			Assert.That(unit.IsDead, Is.EqualTo(!destinationOnBridge));
		}

		[Test]
		public void ChronosphereStillRejectsOccupiedLandAndOffMap()
		{
			var unit = Create("chronotank", new CPos(4, 4));
			var occupied = Create("victim", new CPos(12, 4));
			var chrono = unit.Trait<ChronoshiftableWithSpriteEffect>();
			Assert.That(chrono.CanChronoshiftTo(unit, occupied.Location), Is.False);
			Assert.That(chrono.CanChronoshiftTo(unit, new CPos(-1, -1)), Is.False);
		}
	}
}
