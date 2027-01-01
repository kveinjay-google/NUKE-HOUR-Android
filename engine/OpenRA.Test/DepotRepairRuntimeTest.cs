using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Test
{
 public partial class GuardianGiRuntimeTest
 {
  static void AddDepotFixture(string path, string root)
  {
   var depot = MiniYaml.FromFile(Path.Combine(root, "mods/ra2/rules/allied-structures.yaml")).Single(n => n.Key == "gadept");
   var keys = new[] { "Building", "RepairsUnits", "Reservable" };
   File.AppendAllText(Path.Combine(path, "rules.yaml"), "\n" + new[] {
    new MiniYamlNode("gadept", new MiniYaml(null, depot.Value.Nodes.Where(n => keys.Contains(n.Key))))
   }.WriteToString() + @"
	AlwaysVisible:
	Targetable:
		TargetTypes: Ground, Structure
	BodyOrientation:
		QuantizedFacings: 1
	HitShape:
	Health:
		HP: 1200
repairvehicle:
	Inherits: ^Unit
	Mobile:
		PauseOnCondition: chronodisable
	Repairable:
		RepairActors: gadept
Player:
	PlayerResources:
		DefaultCash: 10000
");
  }

  [Test]
  public void AlliedDepotAcceptsDamagedVehicleAndRepairsIt()
  {
   var depot = Create("gadept", new CPos(20, 0));
   var vehicle = Create("repairvehicle", new CPos(17, 1));
   vehicle.InflictDamage(vehicle, new Damage(100));
   var health = vehicle.Trait<Health>();
   Assert.That(world.Map.Contains(vehicle.Location), Is.True);
   var repair = vehicle.Trait<Repairable>();
   var targeter = ((IIssueOrder)repair).Orders.Single(o => o.OrderID == "Repair");
   var modifiers = TargetModifiers.None;
   var cursor = "default";
   var target = Target.FromActor(depot);
   Assert.That(targeter.CanTarget(vehicle, target, ref modifiers, ref cursor), Is.True);
   var order = ((IIssueOrder)repair).IssueOrder(vehicle, targeter, target, false);
   Assert.That(order, Is.Not.Null);
   ((IResolveOrder)repair).ResolveOrder(vehicle, order);
   Tick(800);
   Assert.That(health.HP, Is.EqualTo(health.MaxHP), $"Vehicle stopped at {vehicle.Location}, depot center {depot.CenterPosition}");
  }
 }
}
