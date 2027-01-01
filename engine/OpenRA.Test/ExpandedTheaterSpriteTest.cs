using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.RA2.Graphics;

namespace OpenRA.Test
{
	[TestFixture]
	public class ExpandedTheaterSpriteTest
	{
		static MiniYamlNode Fixture() => new("cabunk04", new MiniYaml(null, new[] {
			new MiniYamlNode("Defaults", new MiniYaml(null, new[] {
				new MiniYamlNode("TilesetFilenames", new MiniYaml(null, new[] {
					new MiniYamlNode("TEMPERATE", "ctbunk04.shp"), new MiniYamlNode("SNOW", "cabunk04.shp") })) })) }));
		[TestCase("DESERT", "cdbunk04.shp")]
		[TestCase("NEWURBAN", "cnbunk04.shp")]
		[TestCase("LUNAR", "clbunk04.shp")]
		public void ExpandedTheatersPreferTheirOwnOriginalBuildingArt(string theater, string filename)
		{
			var result = Ra2SpriteSequenceLoader.PrepareExpandedTheaterSequences(Fixture(), theater, p => p == filename || p == "ctbunk04.shp");
			var files = result.Value.Nodes.Single().Value.Nodes.Single().Value.Nodes;
			Assert.That(files.Single(n => n.Key == theater).Value.Value, Is.EqualTo(filename));
			Assert.That(files.Single(n => n.Key == "TEMPERATE").Value.Value, Is.EqualTo("ctbunk04.shp"));
		}
		[Test]
		public void MissingTheaterArtUsesOriginalGenericArtBeforeTemperate()
		{
			var result = Ra2SpriteSequenceLoader.PrepareExpandedTheaterSequences(Fixture(), "DESERT", p => p == "cgbunk04.shp" || p == "ctbunk04.shp");
			Assert.That(result.Value.Nodes.Single().Value.Nodes.Single().Value.Nodes.Single(n => n.Key == "DESERT").Value.Value, Is.EqualTo("cgbunk04.shp"));
		}
		[Test]
		public void OriginalTheatersStayUnchanged()
		{
			var node = Fixture();
			Assert.That(new[] { Ra2SpriteSequenceLoader.PrepareExpandedTheaterSequences(node, "SNOW", _ => true) }.WriteToString(),
				Is.EqualTo(new[] { node }.WriteToString()));
		}
	}
}
