using System;

namespace Local8.Silksong.Native;

internal static class ContactOrigin
{
	internal readonly struct Lease : IDisposable
	{
		private readonly object? previous;

		internal Lease(object? previous)
		{
			this.previous = previous;
		}

		public void Dispose()
		{
			Current = previous;
		}
	}

	[ThreadStatic]
	internal static object? Current;

	internal static Lease Enter(object? collider)
	{
		object? current = Current;
		Current = collider;
		return new Lease(current);
	}
}
