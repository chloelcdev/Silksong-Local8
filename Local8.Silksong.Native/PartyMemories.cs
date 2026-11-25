using System;
using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

internal sealed class PartyMemories
{
	private sealed class Pending
	{
		internal PlayerData Data;

		internal bool Entering;

		internal HeroItemsState State;
	}

	private sealed class NativeBackend : MemoryBackend
	{
		internal override void Enter(PlayerSlot p)
		{
			p.Hero.SuppressRefillSound(2);
			p.Hero.MaxHealthKeepBlue();
		}

		internal override void Exit(PlayerSlot p, HeroItemsState state, Func<bool> current)
		{
			p.Hero.SuppressRefillSound(2);
			if (!current())
			{
				return;
			}
			p.Hero.ClearEffectsInstant();
			if (!current())
			{
				return;
			}
			state.Apply(p.Hero);
			if (!current())
			{
				return;
			}
			p.Hero.UpdateBlueHealth();
			if (!current())
			{
				return;
			}
			p.Data.ClearToolAmountsOverride();
			if (current())
			{
				p.Hero.ResetAllCrestState();
				if (current())
				{
					EventRegister.SendEvent(EventRegisterEvents.HealthUpdate);
				}
			}
		}
	}

	private readonly LocalSession s;

	private readonly MemoryBackend backend;

	private readonly Pending?[] pending = new Pending[8];

	internal string LastError = "";

	internal PartyMemories(LocalSession session)
		: this(session, new NativeBackend())
	{
	}

	internal PartyMemories(LocalSession session, MemoryBackend backend)
	{
		s = session;
		this.backend = backend;
	}

	internal void Observe(bool before, bool after)
	{
		if (before == after)
		{
			return;
		}
		LastError = "";
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot.Index == 0 || !playerSlot.Requested || playerSlot.Data == null)
			{
				continue;
			}
			try
			{
				if (after)
				{
					if (playerSlot.ProfileLoaded)
					{
						Begin(playerSlot);
					}
				}
				else
				{
					End(playerSlot);
				}
			}
			catch (Exception ex)
			{
				LastError = "P" + (playerSlot.Index + 1) + ": " + ex.GetBaseException().Message;
			}
		}
		s.Trace?.Record("memory", after ? "party resource snapshots captured" : "party resource restoration queued");
	}

	internal static HeroItemsState Record(PlayerData data)
	{
		return new HeroItemsState
		{
			IsRecorded = true,
			Health = data.health,
			Silk = data.silk,
			Rosaries = data.geo,
			ShellShards = data.ShellShards
		};
	}

	internal void Begin(PlayerSlot p)
	{
		PlayerData data = p.Data;
		if (!data.HasStoredMemoryState)
		{
			HeroItemsState heroItemsState = Record(data);
			if (heroItemsState.Health <= 0)
			{
				heroItemsState.Health = Math.Max(1, (p.HealthMaximum > 0) ? p.HealthMaximum : data.maxHealth);
			}
			data.CaptureToolAmountsOverride();
			data.PreMemoryState = heroItemsState;
			data.HasStoredMemoryState = true;
			pending[p.Index] = new Pending
			{
				Data = data,
				Entering = true,
				State = heroItemsState
			};
		}
	}

	internal void End(PlayerSlot p)
	{
		PlayerData data = p.Data;
		if (data.HasStoredMemoryState && data.PreMemoryState.IsRecorded)
		{
			pending[p.Index] = new Pending
			{
				Data = data,
				State = data.PreMemoryState
			};
			data.HasStoredMemoryState = false;
		}
	}

	internal void Started(PlayerSlot p)
	{
		if (p.Index == 0)
		{
			return;
		}
		if (s.Primary.Data.HasStoredMemoryState)
		{
			if (!p.Data.HasStoredMemoryState)
			{
				Begin(p);
			}
		}
		else if (p.Data.HasStoredMemoryState)
		{
			End(p);
		}
		Apply(p);
	}

	internal void Tick()
	{
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot.Index != 0)
			{
				Apply(playerSlot);
			}
		}
	}

	internal void Apply(PlayerSlot p)
	{
		Pending op = pending[p.Index];
		if (op == null)
		{
			return;
		}
		ActorHandle handle;
		if (!p.Requested || p.Data != op.Data)
		{
			pending[p.Index] = null;
		}
		else
		{
			if (!p.Ready || p.Initializing || !s.IsCurrent(p))
			{
				return;
			}
			pending[p.Index] = null;
			try
			{
				using (s.Context.Enter(p))
				{
					if (op.Entering)
					{
						backend.Enter(p);
						return;
					}
					HeroItemsState state = op.State;
					state.Rosaries = p.Data.geo;
					handle = p.Handle;
					backend.Exit(p, state, Current);
					if (p.Data == op.Data && pending[p.Index] == null && p.Requested)
					{
						if (Current())
						{
							state.IsRecorded = false;
							p.Data.PreMemoryState = state;
						}
						else
						{
							pending[p.Index] = op;
						}
					}
				}
			}
			catch (Exception ex)
			{
				if (p.Data == op.Data && pending[p.Index] == null)
				{
					pending[p.Index] = op;
				}
				LastError = "P" + (p.Index + 1) + ": " + ex.GetBaseException().Message;
			}
		}
		bool Current()
		{
			if (p.Requested && p.Data == op.Data && pending[p.Index] == null && p.Handle == handle)
			{
				return s.IsCurrent(p);
			}
			return false;
		}
	}

	internal void QueueFullHeal()
	{
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot.Requested && playerSlot.Data != null)
			{
				if (playerSlot.Data.HasStoredMemoryState && playerSlot.Data.PreMemoryState.IsRecorded)
				{
					playerSlot.Data.PreMemoryState.DoFullHeal = true;
				}
				Pending pending = this.pending[playerSlot.Index];
				if (pending != null && pending.Data == playerSlot.Data)
				{
					pending.State.DoFullHeal = true;
				}
			}
		}
	}

	internal bool SnapshotFor(PlayerSlot p, out HeroItemsState state)
	{
		if (p.Data.HasStoredMemoryState && p.Data.PreMemoryState.IsRecorded)
		{
			state = p.Data.PreMemoryState;
			return true;
		}
		Pending pending = this.pending[p.Index];
		if (pending != null && !pending.Entering && pending.Data == p.Data)
		{
			state = pending.State;
			return state.IsRecorded;
		}
		state = default;
		return false;
	}

	internal void SaveVitals(PlayerSlot p, ref int health, ref int silk, ref int blue, ref int queuedBlue)
	{
		if (SnapshotFor(p, out var state))
		{
			health = (state.DoFullHeal ? Math.Max(1, (p.HealthMaximum > 0) ? p.HealthMaximum : p.Data.maxHealth) : state.Health);
			silk = state.Silk;
			blue = (queuedBlue = 0);
		}
	}

	internal void Forget(PlayerSlot p)
	{
		pending[p.Index] = null;
	}

	internal void Clear()
	{
		Array.Clear(pending, 0, pending.Length);
	}

	internal object Snapshot()
	{
		int num = 0;
		Pending[] array = pending;
		for (int i = 0; i < array.Length; i++)
		{
			if (array[i] != null)
			{
				num++;
			}
		}
		return new
		{
			restorations = num,
			error = LastError
		};
	}
}
