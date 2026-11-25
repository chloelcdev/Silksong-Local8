using System;
using GlobalEnums;

namespace Local8.Silksong.Native;

internal sealed class PartySequences
{
	private readonly LocalSession s;

	private readonly Func<PlayerSlot, bool> scripted;

	private readonly Func<bool> global;

	private readonly Func<GameCameras?>? globalCamera;

	internal bool Cinematic
	{
		get
		{
			if (s.Registry.Count > 1)
			{
				if (!UiMessages.BlocksTravel(s) && !ReceptaclePrompts.BlocksTravel(s) && (!SharedWeakness.Blocks(s) || SharedWeakness.ReadyForTravel(s)))
				{
					PartyTransports transports = s.Transports;
					if ((transports == null || !transports.Busy) && !SharedCinematic)
					{
						return Owner(benches: false) != null;
					}
				}
				return true;
			}
			return false;
		}
	}

	internal bool BlocksExitBeyondRest
	{
		get
		{
			if (s.Registry.Count > 1)
			{
				if (!UiMessages.BlocksTravel(s) && !ReceptaclePrompts.BlocksTravel(s) && !SharedWeakness.Blocks(s))
				{
					PartyTransports transports = s.Transports;
					if ((transports == null || !transports.Busy) && !SharedCinematic)
					{
						return Owner(benches: false) != null;
					}
				}
				return true;
			}
			return false;
		}
	}

	internal bool BlocksExit
	{
		get
		{
			if (!BlocksExitBeyondRest)
			{
				if (s.Registry.Count > 1)
				{
					return Owner(benches: true) != null;
				}
				return false;
			}
			return true;
		}
	}

	internal bool SharedCinematic
	{
		get
		{
			if (s.Registry.Count > 1)
			{
				if (!global() && !NativeCinematics.Any(s))
				{
					return CinematicRestoration.AnyActive(s);
				}
				return true;
			}
			return false;
		}
	}

	internal bool BlocksInventory
	{
		get
		{
			if (!SharedWeakness.Active(s))
			{
				return Cinematic;
			}
			return true;
		}
	}

	internal string ExitMessage
	{
		get
		{
			PlayerSlot playerSlot = Owner(benches: true);
			if (playerSlot == null)
			{
				return "La salida esperará a que termine la secuencia.";
			}
			return s.Settings.Name(playerSlot.Index) + " está en una secuencia. La salida esperará.";
		}
	}

	internal PartySequences(LocalSession s)
		: this(s, (PlayerSlot p) => p.Hero.cState.isInCutsceneMovement || (p.Hero.controlReqlinquished && !NativeLocomotion.Tracking(s, p)) || p.Hero.IsBlocked(HeroLockStates.ControlLocked), () => (bool)GameCameras.SilentInstance && GameCameras.SilentInstance.IsInCinematic, () => GameCameras.SilentInstance)
	{
	}

	internal PartySequences(LocalSession s, Func<PlayerSlot, bool> scripted, Func<bool> global, Func<GameCameras?>? globalCamera = null)
	{
		this.s = s;
		this.scripted = scripted;
		this.global = global;
		this.globalCamera = globalCamera;
	}

	private bool Member(PlayerSlot p)
	{
		if (p.Requested && p.Ready && s.IsCurrent(p) && !p.Down && !p.WaitingForExit && p.Error.Length == 0 && p.Data.health > 0)
		{
			return !s.Rescue.IsGhost(p);
		}
		return false;
	}

	internal PlayerSlot? Owner(bool benches)
	{
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (Member(playerSlot) && ((benches && playerSlot.Data.atBench) || (!playerSlot.Data.atBench && scripted(playerSlot) && !SharedWeakness.OwnScript(s, playerSlot))))
			{
				return playerSlot;
			}
		}
		return null;
	}

	internal bool OthersBlockExit(PlayerSlot initiator, TransitionLifetimes.Activation? owner = null)
	{
		if (s.Registry.Count < 2)
		{
			return false;
		}
		if (!UiMessages.BlocksTravel(s) && !ReceptaclePrompts.BlocksTravel(s) && !SharedWeakness.Blocks(s, owner?.WeakEvent))
		{
			PartyTransports transports = s.Transports;
			if ((transports == null || !transports.Busy) && !CinematicRestoration.Blocks(s, owner) && !NativeCinematics.Blocks(s, owner, global(), globalCamera?.Invoke()))
			{
				PlayerSlot[] slots = s.Slots;
				foreach (PlayerSlot playerSlot in slots)
				{
					if (playerSlot != initiator && Member(playerSlot) && (playerSlot.Data.atBench || (scripted(playerSlot) && !SharedWeakness.OwnScript(s, playerSlot))))
					{
						return true;
					}
				}
				return false;
			}
		}
		return true;
	}

	internal bool NativeStoryDoor(PlayerSlot p)
	{
		if (!UiMessages.BlocksTravel(s) && !ReceptaclePrompts.BlocksTravel(s))
		{
			if (!SharedWeakness.Active(s))
			{
				if (p.Index == 0 && Member(p) && !p.Data.atBench)
				{
					PartyTransports transports = s.Transports;
					if (transports == null || !transports.Busy)
					{
						return scripted(p);
					}
				}
				return false;
			}
			if (Member(p))
			{
				return SharedWeakness.Authored(s, p) != null;
			}
			return false;
		}
		return false;
	}

	internal object Snapshot()
	{
		bool blocksExit = BlocksExit;
		bool cinematic = Cinematic;
		PlayerSlot? playerSlot = Owner(benches: true);
		return new
		{
			blockedExit = blocksExit,
			cinematic = cinematic,
			player = ((playerSlot != null) ? new int?(playerSlot.Index + 1) : ((int?)null))
		};
	}
}
