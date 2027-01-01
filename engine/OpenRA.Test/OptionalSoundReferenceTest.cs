using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.GameRules;
namespace OpenRA.Test
{
 [TestFixture]
 public class OptionalSoundReferenceTest
 {
  static Sound NewSound() => (Sound)FormatterServices.GetUninitializedObject(typeof(Sound));
  static Ruleset Rules() => new(new Dictionary<string, ActorInfo>(), new Dictionary<string, WeaponInfo>(),
   new Dictionary<string, SoundInfo> { ["known"] = new SoundInfo(new MiniYaml(null, MiniYaml.FromString("Notifications:\n", "test"))) },
   new Dictionary<string, SoundInfo> { ["known"] = new SoundInfo(new MiniYaml(null, MiniYaml.FromString("Notifications:\n", "test"))) }, null, null, null);
  [TestCase(false, "missing")] [TestCase(true, "missing")]
  [TestCase(false, "known")] [TestCase(true, "known")]
  [TestCase(false, null)]
  public void MissingOptionalReferenceSkipsSound(bool voice, string type)
  {
   var sound = NewSound();
   var actor = voice ? (Actor)FormatterServices.GetUninitializedObject(typeof(Actor)) : null;
   for (var i=0; i<100; i++)
    Assert.That(sound.PlayPredefined(SoundType.UI, Rules(), null, actor, type, "missing", null, false, default, 1, false), Is.False);
  }
  [Test] public void MissingRulesetRemainsAProgrammingError()
   => Assert.Throws<ArgumentNullException>(() => NewSound().PlayPredefined(SoundType.UI, null, null, null, "x", "y", null, false, default, 1, false));
 }
}
