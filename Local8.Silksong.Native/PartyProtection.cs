using System;
using System.Collections.Generic;
using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

internal sealed class PartyProtection : IDisposable
{
	internal sealed class Token : IDisposable
	{
		private PartyProtection? owner;

		internal readonly ActorHandle Handle;

		internal readonly bool Grace;

		internal bool Current
		{
			get
			{
				HeroController actor;
				if (owner != null)
				{
					return owner.s.Registry.TryGet(Handle, out actor);
				}
				return false;
			}
		}

		internal Token(PartyProtection owner, ActorHandle handle, bool grace)
		{
			this.owner = owner;
			Handle = handle;
			Grace = grace;
		}

		internal bool Covers(LocalSession session, PlayerSlot player)
		{
			if (owner != null && owner.s == session && Handle == player.Handle)
			{
				return session.IsCurrent(player);
			}
			return false;
		}

		public void Dispose()
		{
			PartyProtection partyProtection = owner;
			if (partyProtection != null)
			{
				owner = null;
				partyProtection.Release(this);
			}
		}
	}

	private readonly LocalSession s;

	private readonly List<Token> tokens = new List<Token>();

	private readonly Token?[] grace = new Token[8];

	private readonly double[] remaining = new double[8];

	private readonly Action<object> remove;

	private static readonly FieldAccess.StaticField<HashSet<object>> Sources = FieldAccess.Static<HashSet<object>>(typeof(HeroInvincibilitySource), "MANAGED_SOURCES");

	internal string LastError = "";

	internal PartyProtection(LocalSession session, Action<object>? remove = null)
	{
		s = session;
		this.remove = remove ?? ((Action<object>)((object source) =>
		{
			HeroInvincibilitySource.Remove(source);
		}));
	}

	internal Token Acquire(PlayerSlot p)
	{
		return Create(p, grace: false);
	}

	private Token Create(PlayerSlot p, bool grace)
	{
		if (!s.IsCurrent(p))
		{
			throw new InvalidOperationException("Protection requires a current actor.");
		}
		Token token = new Token(this, p.Handle, grace);
		tokens.Add(token);
		try
		{
			HeroInvincibilitySource.Add(token);
			return token;
		}
		catch
		{
			token.Dispose();
			throw;
		}
	}

	private void Release(Token source)
	{
		try
		{
			remove(source);
		}
		catch (Exception ex)
		{
			LastError = ex.ToString();
		}
		finally
		{
			try
			{
				Sources.Get().Remove(source);
			}
			finally
			{
				tokens.Remove(source);
			}
		}
	}

	internal void Grant(PlayerSlot p, double seconds)
	{
		if (PartyMath.Finite(seconds) && !(seconds <= 0.0))
		{
			int index = p.Index;
			Token? obj = grace[index];
			if (obj == null || !obj.Covers(s, p))
			{
				grace[index]?.Dispose();
				grace[index] = Create(p, grace: true);
				remaining[index] = 0.0;
			}
			remaining[index] = Math.Max(remaining[index], PartyMath.Clamp(seconds, 0.0, 10.0));
		}
	}

	internal double Remaining(PlayerSlot p)
	{
		Token? obj = grace[p.Index];
		if (obj == null || !obj.Covers(s, p))
		{
			return 0.0;
		}
		return remaining[p.Index];
	}

	internal void Advance(PlayerSlot p, double delta, bool gameplay)
	{
		int index = p.Index;
		Token token = grace[index];
		if (token == null)
		{
			return;
		}
		if (!token.Covers(s, p))
		{
			Clear(p);
		}
		else if (gameplay && PartyMath.Finite(delta) && !(delta <= 0.0))
		{
			remaining[index] = Math.Max(0.0, remaining[index] - delta);
			if (remaining[index] <= 1E-06)
			{
				Clear(p);
			}
		}
	}

	internal void Clear(PlayerSlot p)
	{
		int index = p.Index;
		Token? obj = grace[index];
		grace[index] = null;
		remaining[index] = 0.0;
		obj?.Dispose();
	}

	internal void Purge()
	{
		for (int num = tokens.Count - 1; num >= 0; num--)
		{
			if (!tokens[num].Current)
			{
				tokens[num].Dispose();
			}
		}
	}

	internal object Snapshot()
	{
		return new
		{
			sources = tokens.Count,
			graceSeconds = (double[])remaining.Clone(),
			error = LastError
		};
	}

	public void Dispose()
	{
		for (int i = 0; i < 8; i++)
		{
			grace[i] = null;
			remaining[i] = 0.0;
		}
		while (tokens.Count > 0)
		{
			tokens[tokens.Count - 1].Dispose();
		}
	}
}
