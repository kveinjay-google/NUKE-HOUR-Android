using System;
using OpenRA.Support;

namespace OpenRA.Graphics
{
	// Only a backend can mark a rejected, non-mutating optional operation safe to skip.
	public sealed class OptionalGraphicsOperationException : InvalidOperationException
	{
		public OptionalGraphicsOperationException(string message) : base(message) { }
	}

	public sealed class OptionalGraphicsOperation
	{
		bool disabled;

		public bool TryRun(Action operation, int width, int height, long maximumBytes)
		{
			if (disabled)
				return false;

			// Divide the budget first: even extreme dimensions cannot overflow.
			if (width <= 0 || height <= 0 || maximumBytes < 4 || (long)width * height > maximumBytes / 4)
				return Disable($"snapshot budget exceeded ({width}x{height}; limit={maximumBytes} bytes)");

			try
			{
				operation();
				return true;
			}
			catch (OptionalGraphicsOperationException e)
			{
				return Disable(e.Message);
			}
		}

		bool Disable(string reason)
		{
			disabled = true;
			GraphicsFailureDiagnostics.AppendLog("Optional world post-processing disabled; base rendering retained: " + reason);
			return false;
		}
	}
}
