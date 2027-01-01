using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Traits;
using OpenRA.Mods.RA2.Orders;
using OpenRA.Primitives;

namespace OpenRA.Test
{
 public partial class GuardianGiRuntimeTest
 {
  [TestCase(false)]
  [TestCase(true)]
  public void TacticalMapOrdersMoveOrAttackUsingActualUnitTargeters(bool attack)
  {
   typeof(World).GetMethod("SetLocalPlayer", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(world, new object[] { owner });
   var unit = Create("ggi", new CPos(8, 6));
   var enemy = Create("ggi", new CPos(10, 6), world.Players.First(p => p.InternalName == "Enemy"));
   Tick(1);
   world.Selection.Add(unit);
   var cell = new CPos(10, 6);
   var target = attack ? Target.FromActor(enemy) : Target.FromCell(world, cell);
   var input = new MouseInput { Button = Game.Settings.Game.MouseButtonPreference.Action, Event = MouseInputEvent.Down };
   var orders = new Ra2UnitOrderGenerator().OrderTarget(world, target, cell, input).ToArray();
   Assert.That(orders.Any(o => o.Subject == unit && o.OrderString == (attack ? "Attack" : "Move")), Is.True);
   Assert.That(orders.Where(o => o.Subject != null).All(o => o.Subject.Owner == owner), Is.True);
  }
 }
}
