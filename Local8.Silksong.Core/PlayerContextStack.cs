using System;
using System.Threading;

namespace Local8.Silksong.Core;

internal sealed class PlayerContextStack
{
	internal readonly struct Lease : IDisposable
	{
		private readonly PlayerContextStack? owner;

		private readonly long token;

		internal Lease(PlayerContextStack owner, long token)
		{
			this.owner = owner;
			this.token = token;
		}

		public void Dispose()
		{
			owner?.Exit(token);
		}
	}

	private readonly int ownerThread = Thread.CurrentThread.ManagedThreadId;

	private readonly ActorHandle[] players = new ActorHandle[64];

	private readonly long[] tokens = new long[64];

	private int depth;

	private long issued;

	internal int Depth => depth;

	internal ActorHandle? Current
	{
		get
		{
			CheckThread();
			if (depth != 0)
			{
				return players[depth - 1];
			}
			return null;
		}
	}

	internal Lease Enter(ActorHandle actor)
	{
		CheckThread();
		if (actor.Session == Guid.Empty || actor.Generation == 0 || (uint)actor.Slot >= 8u)
		{
			throw new ArgumentException("Invalid actor handle.", "actor");
		}
		if (depth == players.Length)
		{
			throw new InvalidOperationException("Context nesting limit exceeded.");
		}
		if (issued == long.MaxValue)
		{
			throw new InvalidOperationException("Context token exhausted.");
		}
		long num = ++issued;
		players[depth] = actor;
		tokens[depth++] = num;
		return new Lease(this, num);
	}

	private void Exit(long token)
	{
		CheckThread();
		if (depth == 0)
		{
			return;
		}
		if (tokens[depth - 1] != token)
		{
			for (int i = 0; i < depth; i++)
			{
				if (tokens[i] == token)
				{
					throw new InvalidOperationException("Player contexts must close in reverse order.");
				}
			}
		}
		else
		{
			players[--depth] = default;
			tokens[depth] = 0L;
		}
	}

	private void CheckThread()
	{
		if (Thread.CurrentThread.ManagedThreadId != ownerThread)
		{
			throw new InvalidOperationException("Unity player contexts belong to the game thread.");
		}
	}
}
