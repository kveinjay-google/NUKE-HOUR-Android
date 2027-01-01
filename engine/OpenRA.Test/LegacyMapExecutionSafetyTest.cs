using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.RA2.Content;

namespace OpenRA.Test
{
	[TestFixture]
	public class LegacyMapExecutionSafetyTest
	{
		[Test] public void RecursiveTriggerChainsAreBoundedAndScopeCanBeReused()
		{
			var guard = new LegacyMapTriggerExecutionGuard();
			Assert.That(guard.TryEnter("A"), Is.True);
			Assert.That(guard.TryEnter("a"), Is.False);
			for (var i = 1; i < 32; i++) Assert.That(guard.TryEnter(i.ToString()), Is.True);
			Assert.That(guard.TryEnter("overflow"), Is.False);
			for (var i = 1; i < 32; i++) guard.Exit(i.ToString());
			for (var i = 0; i < 2016; i++) { Assert.That(guard.TryEnter("child"), Is.True); guard.Exit("child"); }
			Assert.That(guard.TryEnter("child"), Is.False);
			guard.Exit("A");
			Assert.That(guard.TryEnter("A"), Is.True);
		}

		[Test] public void MultipleTransportsConsumeEachDeclaredPassengerOnlyOnce()
		{
			var pending = Enumerable.Repeat(1, 64).ToList();
			var created = 0;
			for (var i = 0; i < 64; i++)
			{
				var selected = LegacyMapTransportAllocation.SelectPassengers(pending, 12);
				created += selected.Length;
				foreach (var index in selected.Reverse()) pending.RemoveAt(index);
			}
			Assert.That(created, Is.EqualTo(64));
			Assert.That(pending, Is.Empty);
		}

		[Test] public void OversizeAndIncompatiblePassengersRemainOutsideCargo()
		{
			Assert.That(LegacyMapTransportAllocation.SelectPassengers(new[] { 0, 5, 2, 1 }, 3), Is.EqualTo(new[] { 2, 3 }));
			Assert.That(LegacyMapTransportAllocation.SelectPassengers(new[] { int.MaxValue, 1 }, 12), Is.EqualTo(new[] { 1 }));
			Assert.That(LegacyMapTransportAllocation.SelectPassengers(new[] { 1 }, -1), Is.Empty);
			Assert.Throws<ArgumentOutOfRangeException>(() => LegacyMapTransportAllocation.SelectPassengers(new int[129], 12));
		}

		[TestCase(71)] [TestCase(72)] public void InvalidLightFloatIsRejectedDuringAdmission(int action)
		{
			string Map(int bits) => $"[Triggers]\nT=GDI,<none>,Light,0,1,1,1,0\n[Events]\nT=1,13,0,1\n[Actions]\nT=1,{action},0,{bits},0,0,0,0,A\n";
			IniFile Ini(string data) => new(new MemoryStream(Encoding.UTF8.GetBytes(data)));
			Assert.Throws<InvalidDataException>(() => LegacyMapScenarioCompatibility.Validate(Ini(Map(int.MaxValue))));
			Assert.DoesNotThrow(() => LegacyMapScenarioCompatibility.Validate(Ini(Map(BitConverter.SingleToInt32Bits(.03f)))));
		}
	}
}
