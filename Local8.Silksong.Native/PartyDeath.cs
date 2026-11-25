using System;
using System.Collections;
using System.Linq;
using HarmonyLib;
using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

internal sealed class PartyDeath
{
	private sealed class Proof
	{
		internal ActorHandle[] Actors = Array.Empty<ActorHandle>();

		internal bool Story;

		internal bool HeroCreated;

		internal bool HeroStarted;

		internal bool ManagerCreated;

		internal bool ManagerStarted;
	}

	private sealed class NativeDeath : INativeDeathRoutine, IEnumerator, IDisposable
	{
		private readonly PartyDeath owner;

		private readonly Proof? proof;

		private readonly IEnumerator native;

		private readonly bool manager;

		private readonly bool root;

		private bool started;

		private bool disposed;

		private bool stepping;

		private bool pending;

		private bool natural;

		private object? current;

		private NativeDeath? child;

		public object? Current => current;

		internal NativeDeath(PartyDeath owner, Proof? proof, IEnumerator native, bool manager, bool root = false)
		{
			this.owner = owner;
			this.proof = proof;
			this.native = native;
			this.manager = manager;
			this.root = root;
		}

		public bool MoveNext()
		{
			if (disposed)
			{
				return false;
			}
			bool flag = owner.Valid(proof);
			bool flag2 = manager && started && (child?.natural ?? false);
			if (!flag && !flag2)
			{
				Dispose();
				return false;
			}
			using (flag ? owner.s.Context.Enter(owner.s.Primary) : default(NativeContext.Lease))
			{
				stepping = true;
				try
				{
					if (!started)
					{
						if (root)
						{
							if (proof == null || (manager ? proof.ManagerStarted : proof.HeroStarted))
							{
								Dispose();
								return false;
							}
							if (manager)
							{
								proof.ManagerStarted = true;
							}
							else
							{
								proof.HeroStarted = true;
							}
						}
						started = true;
					}
					child = null;
					if (!native.MoveNext())
					{
						natural = true;
						Dispose();
						return false;
					}
					if (disposed)
					{
						return false;
					}
					current = native.Current;
					if (current is IEnumerator enumerator)
					{
						current = (child = new NativeDeath(owner, proof, enumerator, manager));
					}
					return true;
				}
				catch
				{
					Dispose();
					throw;
				}
				finally
				{
					stepping = false;
					if (pending)
					{
						Release();
					}
				}
			}
		}

		public void Reset()
		{
			throw new NotSupportedException();
		}

		public void Dispose()
		{
			if (!disposed)
			{
				disposed = true;
				pending = true;
				if (!stepping)
				{
					Release();
				}
			}
		}

		private void Release()
		{
			pending = false;
			if (owner.Valid(proof))
			{
				using (owner.s.Context.Enter(owner.s.Primary))
				{
					Finish();
					return;
				}
			}
			if (manager)
			{
				Finish();
				return;
			}
			child?.Dispose();
			current = null;
			void Finish()
			{
				try
				{
					child?.Dispose();
				}
				finally
				{
					current = null;
					(native as IDisposable)?.Dispose();
				}
			}
		}
	}

	private readonly LocalSession s;

	private readonly Action<bool> start;

	private Proof? proof;

	internal string LastError = "";

	internal int Defeats { get; private set; }

	internal bool Enabled
	{
		get
		{
			for (int i = 1; i < 8; i++)
			{
				if (s.Slots[i].Requested)
				{
					return true;
				}
			}
			return false;
		}
	}

	internal bool Active => Valid(proof);

	internal PartyDeath(LocalSession s)
		: this(s, (bool story) =>
		{
			StartNative(s, story);
		})
	{
	}

	internal PartyDeath(LocalSession s, Action<bool> start)
	{
		this.s = s;
		this.start = start;
	}

	private bool Valid(Proof? p)
	{
		if (p == null || proof != p || p.Actors.Length == 0)
		{
			return false;
		}
		ActorHandle[] actors = p.Actors;
		for (int i = 0; i < actors.Length; i++)
		{
			ActorHandle actorHandle = actors[i];
			if (actorHandle.Slot == 0)
			{
				if (s.Primary.Handle == actorHandle)
				{
					return s.IsCurrent(s.Primary);
				}
				return false;
			}
		}
		return false;
	}

	private Proof Capture(bool story)
	{
		return new Proof
		{
			Story = story,
			Actors = (from p in s.Slots
				where p.Requested && p.Ready && s.IsCurrent(p)
				select p.Handle).ToArray()
		};
	}

	internal bool AllDown()
	{
		if (!Enabled || !s.Primary.Requested)
		{
			return false;
		}
		int num = 0;
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot.Requested)
			{
				if (!playerSlot.Ready || !s.IsCurrent(playerSlot) || playerSlot.Error.Length > 0 || !s.Recovery.Fatal(playerSlot))
				{
					return false;
				}
				num++;
			}
		}
		return num > 1;
	}

	internal void Tick()
	{
		if (proof != null)
		{
			if (!Valid(proof))
			{
				Reset();
			}
		}
		else
		{
			if (!AllDown())
			{
				return;
			}
			proof = Capture(story: false);
			Defeats++;
			try
			{
				s.Recovery.Cancel(s.Primary);
				s.Transitions.CancelAll();
				s.Transports?.Clear();
				s.Trace?.Record("party-defeat", "all participants confirmed down");
				using (s.Context.Enter(s.Primary))
				{
					start(obj: false);
				}
			}
			catch (Exception ex)
			{
				LastError = ex.ToString();
				Reset();
				s.Recovery.Begin(s.Primary, hazard: false);
				throw;
			}
		}
	}

	internal void Story()
	{
		if (!Active)
		{
			proof = Capture(story: true);
			s.Recovery.Cancel(s.Primary);
			s.Transports?.Clear();
		}
	}

	internal bool AdmitHero(PlayerSlot p)
	{
		if (p.Index != 0 || !Valid(proof) || proof.HeroCreated)
		{
			return false;
		}
		proof.HeroCreated = true;
		return true;
	}

	internal bool AdmitManager()
	{
		if (Valid(proof) && proof.HeroStarted && !proof.ManagerCreated)
		{
			PlayerSlot current = s.Context.Current;
			if (current == null || current.Index == 0)
			{
				proof.ManagerCreated = true;
				return true;
			}
		}
		return false;
	}

	internal IEnumerator Guard(IEnumerator native, bool manager)
	{
		return new NativeDeath(this, proof, native, manager, root: true);
	}

	internal IEnumerator EnsureHeroRoutine(IEnumerator native)
	{
		if (!Valid(proof))
		{
			return Empty();
		}
		if (native is INativeDeathRoutine || proof.HeroCreated)
		{
			return native;
		}
		proof.HeroCreated = true;
		return Guard(native, manager: false);
	}

	internal void Reset()
	{
		proof = null;
	}

	internal static IEnumerator Empty()
	{
		yield break;
	}

	internal static bool FatalEvent(string? name)
	{
		switch (name)
		{
		case "HERO DEATH":
		case "HERO DEAD":
		case "PLAYER DEATH":
		case "PLAYER DEAD":
			return true;
		default:
			return false;
		}
	}

	internal bool BlockNotification(PlayerSlot? recipient, PlayerSlot? source, string? name)
	{
		if (!FatalEvent(name) || Active || !Enabled)
		{
			return false;
		}
		if (source == null || !s.Recovery.Fatal(source))
		{
			return false;
		}
		return recipient != source;
	}

	internal object Snapshot()
	{
		return new
		{
			active = Active,
			story = (proof?.Story ?? false),
			defeats = Defeats,
			heroStarted = (proof?.HeroStarted ?? false),
			managerStarted = (proof?.ManagerStarted ?? false),
			error = LastError
		};
	}

	private static void StartNative(LocalSession s, bool story)
	{
		Func<HeroController, bool, bool, IEnumerator> func = AccessTools.MethodDelegate<Func<HeroController, bool, bool, IEnumerator>>(AccessTools.Method(typeof(HeroController), "Die"));
		s.Primary.Hero.StartCoroutine(s.Death.EnsureHeroRoutine(func(s.Primary.Hero, arg2: false, story)));
	}

	internal void StartStoryFromGuest()
	{
		if (Active)
		{
			return;
		}
		Story();
		using (s.Context.Enter(s.Primary))
		{
			start(obj: true);
		}
	}
}
