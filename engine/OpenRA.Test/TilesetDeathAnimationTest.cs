using System.Collections;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Mods.Cnc.Graphics;

namespace OpenRA.Test
{
	[TestFixture]
	public class TilesetDeathAnimationTest
	{
		[TestCase("nukedie.shp", false)]
		[TestCase("nukedie.shp", true)]
		[TestCase("yuridie.shp", false)]
		[TestCase("yuridie.shp", true)]
		[TestCase("electro.shp", false)]
		[TestCase("electro.shp", true)]
		[TestCase(null, false)]
		[TestCase(null, true)]
		public void ExplicitDeathEffectDoesNotPlaySnowInfantrySprite(string filename, bool classic)
		{
			var defaults = MiniYaml.FromString("Defaults:\n\tFilename: seal.shp\n\tTilesetFilenames:\n\t\tSNOW: seala.shp\n", "test").Single().Value;
			var data = MiniYaml.FromString("die:\n" + (filename == null ? "" : "\tFilename: " + filename + "\n") + "\tLength: *\n", "test").Single().Value;
			var type = classic ? typeof(ClassicTilesetSpecificSpriteSequence) : typeof(TilesetSpecificSpriteSequence);
#pragma warning disable SYSLIB0050
			var sequence = FormatterServices.GetUninitializedObject(type);
#pragma warning restore SYSLIB0050
			var method = type.GetMethod("ParseFilenames", BindingFlags.Instance | BindingFlags.NonPublic);
			var reservations = ((IEnumerable)method.Invoke(sequence, new object[] { null, "SNOW", null, data, defaults })).Cast<object>();
			Assert.That(reservations.Select(r => (string)r.GetType().GetField("Filename").GetValue(r)), Is.EqualTo(new[] { filename ?? "seala.shp" }));
		}
	}
}
