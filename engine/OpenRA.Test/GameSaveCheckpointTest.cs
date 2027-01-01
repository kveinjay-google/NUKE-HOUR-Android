using NUnit.Framework;
using OpenRA.Network;

namespace OpenRA.Test
{
	[TestFixture]
	public class GameSaveCheckpointTest
	{
		[TestCase(true)]
		[TestCase(false)]
		public void BothRecordedAndComputedStateAreRequired(bool recordedFirst)
		{
			var checkpoint = new GameSaveCheckpoint();
			if (recordedFirst)
				checkpoint.SetExpected(123, 4);
			else
				checkpoint.SetActual(123, 4);
			Assert.That(checkpoint.IsVerified, Is.False);
			if (recordedFirst)
				checkpoint.SetActual(123, 4);
			else
				checkpoint.SetExpected(123, 4);
			Assert.That(checkpoint.IsVerified, Is.True);
		}

		[TestCase(124, 4UL)]
		[TestCase(123, 8UL)]
		public void WrongWorldOrDefeatStateCannotHandOverControl(int hash, ulong defeated)
		{
			var checkpoint = new GameSaveCheckpoint();
			checkpoint.SetExpected(123, 4);
			checkpoint.SetActual(hash, defeated);
			Assert.That(checkpoint.IsFailed, Is.True);
			Assert.That(checkpoint.IsVerified, Is.False);
		}

		[Test]
		public void DuplicateLocalStateCannotValidateMissingRecordedState()
		{
			var checkpoint = new GameSaveCheckpoint();
			checkpoint.SetActual(123, 4);
			checkpoint.SetActual(123, 4);
			Assert.That(checkpoint.IsVerified, Is.False);
		}

		[Test]
		public void ConflictingCheckpointCannotRecoverByOverwritingIt()
		{
			var checkpoint = new GameSaveCheckpoint();
			checkpoint.SetExpected(123, 4);
			checkpoint.SetExpected(456, 4);
			checkpoint.SetActual(456, 4);
			Assert.That(checkpoint.IsFailed, Is.True);
			Assert.That(checkpoint.IsVerified, Is.False);
		}
	}
}
