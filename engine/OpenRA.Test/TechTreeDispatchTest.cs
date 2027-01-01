using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class TechTreeDispatchTest
	{
		sealed class Probe : ITechTreeElement, IProductionTechLevel
		{
			public bool Blocked;
			public int Calls;
			bool? previous;
			public Action Changed;
			public bool BlocksProduction(Player owner, string actor) => Blocked;
			public void PrerequisitesItemHidden(string key) { }
			public void PrerequisitesItemVisible(string key) { }
			public void PrerequisitesAvailable(string key) => Notify(true);
			public void PrerequisitesUnavailable(string key) => Notify(false);

			void Notify(bool available)
			{
				Assert.That(available, Is.Not.EqualTo(previous), "Duplicate grant or revoke");
				previous = available;
				Calls++;
				Changed?.Invoke();
			}
		}

		static TechTree Create(Probe gate)
		{
			var world = (World)RuntimeHelpers.GetUninitializedObject(typeof(World));
			var actor = (Actor)RuntimeHelpers.GetUninitializedObject(typeof(Actor));
			var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
			typeof(Player).GetField("<World>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(player, world);
			typeof(Actor).GetProperty("Owner").SetValue(actor, player);
			typeof(Actor).GetField("World").SetValue(actor, world);
			typeof(World).GetField("WorldActor").SetValue(world, actor);
			var field = typeof(World).GetField("TraitDict", BindingFlags.NonPublic | BindingFlags.Instance);
			var traits = Activator.CreateInstance(field.FieldType);
			field.SetValue(world, traits);
			field.FieldType.GetMethod("AddTrait").Invoke(traits, new object[] { actor, gate });
			var tree = new TechTree(new ActorInitializer(actor, null));
			tree.Add("gate", Array.Empty<string>(), 0, gate);
			return tree;
		}

		[Test]
		public void ReentrantChangesNotifyOncePerTransition()
		{
			var gate = new Probe();
			var tree = Create(gate);
			gate.Changed = tree.Update;
			for (var i = 0; i < 1000; i++)
			{
				gate.Blocked = i % 2 != 0;
				tree.Update();
			}

			Assert.That(gate.Calls, Is.EqualTo(1000));
		}

		[Test]
		public void CascadeRefreshesBothPlayersAndReplacesWatchers()
		{
			var first = new Probe();
			var second = new Probe();
			var removed = new Probe();
			var added = new Probe();
			var a = Create(first);
			var b = Create(second);
			a.Add("old", Array.Empty<string>(), 0, removed);
			first.Changed = () =>
			{
				first.Changed = null;
				a.Remove(removed);
				a.Add("new", Array.Empty<string>(), 0, added);
				b.Update();
			};
			second.Changed = () =>
			{
				first.Blocked = true;
				a.Update();
			};
			a.Update();
			Assert.That(first.Calls, Is.EqualTo(2));
			Assert.That(second.Calls, Is.EqualTo(1));
			Assert.That(removed.Calls, Is.Zero);
			Assert.That(added.Calls, Is.EqualTo(1));
		}

		[Test]
		public void OscillationIsBoundedAndDispatchRecovers()
		{
			var gate = new Probe();
			var tree = Create(gate);
			gate.Changed = () =>
			{
				gate.Blocked = !gate.Blocked;
				tree.Update();
			};
			Assert.Throws<InvalidOperationException>(tree.Update);
			var calls = gate.Calls;
			gate.Changed = null;
			tree.Update();
			Assert.That(gate.Calls, Is.EqualTo(calls + 1));
		}
	}
}
