using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;

namespace OpenRA.Test
{
	[TestFixture]
	public class GameSaveShareTest
	{
		[TestCase(false)]
		[TestCase(true)]
		public async Task SharesOneOpaqueFileAndCleansUpAfterDismissal(bool receiverFails)
		{
			var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
			try
			{
				var path = Path.Combine(root.FullName, "前线 旧存档.orasav");
				var bytes = new byte[] { 0, 1, 255, 3 };
				File.WriteAllBytes(path, bytes);
				File.WriteAllText(path + ".preview", "thumbnail");
				string shared = null;
				var received = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
				var dismissed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
				var export = GameSaveBrowserLogic.ShareCopyAsync(path, async copy =>
				{
					shared = copy;
					received.SetResult(true);
					await dismissed.Task;
					if (receiverFails)
						throw new IOException("Recipient unavailable");
				});
				await Task.WhenAny(received.Task, export).WaitAsync(TimeSpan.FromSeconds(5));
				try
				{
					Assert.That(shared, Is.Not.Null.And.Not.EqualTo(path));
					Assert.That(Path.GetFileName(shared), Is.EqualTo(Path.GetFileName(path)));
					Assert.That(Directory.GetFiles(Path.GetDirectoryName(shared)).Single(), Is.EqualTo(shared));
					Assert.That(File.ReadAllBytes(shared), Is.EqualTo(bytes));
					File.WriteAllText(shared, "changed by recipient");
				}
				finally
				{
					dismissed.SetResult(true);
				}

				if (receiverFails)
					Assert.ThrowsAsync<IOException>(async () => await export);
				else
					await export;
				Assert.That(Directory.Exists(Path.GetDirectoryName(shared)), Is.False);
				Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
			}
			finally
			{
				root.Delete(true);
			}
		}
	}
}
