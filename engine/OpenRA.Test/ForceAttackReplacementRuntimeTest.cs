using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	public partial class GuardianGiRuntimeTest
	{
		[Test]
		public void ParatroopersAllFourteenUnloadWithVariedTimingAndSafeScatter()
		{
			var first = RecordParatrooperDrop();
			TearDown();
			SetUp();
			Assert.That(RecordParatrooperDrop(), Is.EqualTo(first), "Same simulation seed must reproduce every landing and drop tick.");
		}

		string RecordParatrooperDrop()
		{
			var plane = Create("drop-test", new CPos(8, 8));
			Tick(1);
			var cargo = plane.Trait<Cargo>();
			var troops = Enumerable.Range(0, 14).Select(i => world.CreateActor(false, "ggi", new TypeDictionary {
				new OwnerInit(owner), new LocationInit(new CPos(8, 8)) })).ToArray();
			foreach (var troop in troops) Assert.That(cargo.Load(plane, troop), Is.True);
			plane.Trait<ParaDrop>().SetLZ(new CPos(8, 8), true);
			var drops = new System.Collections.Generic.List<int>();
			var previous = 0;
			for (var tick = 0; tick < 90; tick++)
			{
				Tick(1);
				var count = troops.Count(t => t.IsInWorld);
				if (count > previous) drops.Add(tick);
				previous = count;
			}
			Assert.That(cargo.IsEmpty(), Is.True);
			Assert.That(drops.Count, Is.EqualTo(14));
			Assert.That(drops.Zip(drops.Skip(1), (a, b) => b - a).Distinct().Count(), Is.GreaterThan(1));
			Assert.That(troops.Select(t => t.Location).Distinct().Count(), Is.GreaterThan(1));
			foreach (var troop in troops)
			{
				Assert.That(world.Map.Contains(troop.Location), Is.True);
				Assert.That(System.Math.Abs(troop.Location.X - 8), Is.LessThanOrEqualTo(2));
				Assert.That(System.Math.Abs(troop.Location.Y - 8), Is.LessThanOrEqualTo(2));
			}
			return string.Join(",", drops) + ":" + string.Join(";", troops.Select(t => t.Location.ToString()));
		}

		[Test]
		public void IncreasedParatrooperPayloadsFitCapacityAndDropWindow()
		{
			var root = new System.IO.DirectoryInfo(System.Environment.GetEnvironmentVariable("NUKEHOUR_SOURCE_ROOT") ?? TestContext.CurrentContext.TestDirectory);
			while (root != null && !System.IO.Directory.Exists(System.IO.Path.Combine(root.FullName, "OpenRA.Mods.RA2"))) root = root.Parent;
			foreach (var item in new[] { ("allied-structures.yaml", "amradr", "ParatroopersPower@paratroopers", 13),
				("tech-structures.yaml", "caairp", "ParatroopersPower@Allies", 11), ("tech-structures.yaml", "caairp", "ParatroopersPower@Soviets", 14) })
			{
				var power = MiniYaml.FromFile(System.IO.Path.Combine(root.FullName, "mods/ra2/rules", item.Item1))
					.Single(n => n.Key == item.Item2).Value.NodeWithKey(item.Item3);
				Assert.That(power.Value.NodeWithKey("DropItems").Value.Value.Split(',').Length, Is.EqualTo(item.Item4));
			}

			var plane = Create("drop-test", new CPos(8, 8));
			Assert.That(plane.Info.TraitInfo<CargoInfo>().MaxWeight, Is.GreaterThanOrEqualTo(14));
			var drop = plane.Info.TraitInfo<ParaDropInfo>();
			var aircraft = MiniYaml.FromFile(System.IO.Path.Combine(root.FullName, "mods/ra2/rules/aircraft.yaml"))
				.Single(n => n.Key == "pdplane").Value.NodeWithKey("Aircraft");
			var speed = int.Parse(aircraft.Value.NodeWithKey("Speed").Value.Value);
			Assert.That(13 * (drop.DropInterval + drop.DropIntervalJitter + 1) * speed, Is.LessThan(2 * drop.DropRange.Length),
				"All fourteen troops must fit the flight through the drop zone even with maximum delays.");
		}

		[TestCase(false)]
		[TestCase(true)]
		public void QueuedCommandsAndOrdinaryTargetsKeepTheirTargetingPolicy(bool force)
		{
			var actor = Create("ggi", new CPos(8, 6)); Tick(1);
			foreach (var attack in actor.TraitsImplementing<AttackFollow>())
			{
				var target = Target.FromCell(world, new CPos(12, 6));
				attack.SetRequestedTarget(target, force);
				((IResolveOrder)attack).ResolveOrder(actor, new Order("Move", actor, Target.FromCell(world, new CPos(8, 9)), force));
				Assert.That(attack.RequestedTarget, Is.EqualTo(target));
			}
		}

		[TestCase("Move")]
		[TestCase("AttackMove")]
		[TestCase("AssaultMove")]
		[TestCase("Scatter")]
		[TestCase("GrantConditionOnDeploy")]
		[TestCase("DeployTransform")]
		public void ReplacingCommandClearsRequestedAndPersistentForcedTargets(string command)
		{
			var actor = Create("ggi", new CPos(8, 6));
			Tick(1);
			var attacks = actor.TraitsImplementing<AttackFollow>().ToArray();
			Assert.That(attacks, Is.Not.Empty);
			foreach (var attack in attacks)
			{
				attack.SetRequestedTarget(Target.FromCell(world, new CPos(12, 6)), true);
				attack.ClearRequestedTarget();
				attack.SetRequestedTarget(Target.FromCell(world, new CPos(13, 6)), true);
			}
			var order = new Order(command, actor, Target.FromCell(world, new CPos(8, 9)), false);
			foreach (var attack in attacks)
				((IResolveOrder)attack).ResolveOrder(actor, order);
			foreach (var attack in attacks)
			{
				Assert.That(attack.RequestedTarget.Type, Is.EqualTo(TargetType.Invalid));
				Assert.That(attack.OpportunityTarget.Type, Is.EqualTo(TargetType.Invalid));
				attack.ClearRequestedTarget();
				Assert.That(attack.OpportunityTarget.Type, Is.EqualTo(TargetType.Invalid), "Canceled activity cleanup must not restore the old target.");
			}
		}
	}
}
