using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public class EmptyMapPreviewSheetTest
	{
		[Test]
		public void ReleasingAnUnusedPreviewSheetDoesNotCreateAnEmptyTexture()
		{
			var previous = Game.Renderer;
#pragma warning disable SYSLIB0050
			Game.Renderer = (Renderer)FormatterServices.GetUninitializedObject(typeof(Renderer));
#pragma warning restore SYSLIB0050
			try
			{
				using var sheet = new Sheet(SheetType.BGRA, new Size(16, 16));
				Assert.DoesNotThrow(() => sheet.ReleaseBuffer());
				Assert.That(sheet.GetData().Length, Is.EqualTo(16 * 16 * 4));
			}
			finally { Game.Renderer = previous; }
		}
	}
}
