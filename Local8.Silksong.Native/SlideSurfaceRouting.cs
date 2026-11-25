using System;
using System.Collections.Generic;
using GlobalEnums;
using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

internal sealed class SlideSurfaceRouting
{
	private sealed class Claim
	{
		internal readonly PlayerSlot Player;

		internal readonly ActorPreparation Identity;

		internal int ControlVersion;

		internal int AnimationVersion;

		internal bool ControlTaken;

		internal bool AnimationTaken;

		internal bool ReleasePending;

		internal bool Managed;

		internal Claim(LocalSession s, PlayerSlot p, bool managed = false)
		{
			Player = p;
			Identity = new ActorPreparation(s, p);
			Managed = managed;
		}
	}

	private sealed class NativeBackend : SlideOwnerBackend
	{
		private readonly LocalSession s;

		private static readonly Action<SlideSurface> CancelNative = FieldAccess.OpenMethod<Action<SlideSurface>>(typeof(SlideSurface), "Cancel", Array.Empty<Type>());

		private static readonly Action<SlideSurface> ClearNative = FieldAccess.OpenMethod<Action<SlideSurface>>(typeof(SlideSurface), "HeroNotInside", Array.Empty<Type>());

		internal NativeBackend(LocalSession s)
		{
			this.s = s;
		}

		internal override PlayerSlot? Owner(SlideSurface surface)
		{
			return s.Resolve(Hero.Get(surface));
		}

		internal override bool Retired(SlideSurface surface)
		{
			HeroController heroController = Hero.Get(surface);
			if ((object)heroController != null)
			{
				if ((bool)heroController)
				{
					return s.RetiredSource(heroController.gameObject);
				}
				return true;
			}
			return false;
		}

		internal override bool Exists(SlideSurface surface)
		{
			return surface;
		}

		internal override void Cancel(SlideSurface surface)
		{
			CancelNative(surface);
		}

		internal override void ClearContact(SlideSurface surface)
		{
			ClearNative(surface);
		}
	}

	private readonly LocalSession s;

	private readonly SlideOwnerBackend backend;

	private readonly Dictionary<SlideSurface, Claim> claims = new Dictionary<SlideSurface, Claim>(ReferenceComparer<SlideSurface>.Instance);

	private static readonly FieldAccess.InstanceField<SlideSurface, HeroController?> Hero = FieldAccess.Instance<SlideSurface, HeroController>("hc");

	private static readonly FieldAccess.InstanceField<SlideSurface, bool> Attached = FieldAccess.Instance<SlideSurface, bool>("isHeroAttached");

	private static readonly FieldAccess.InstanceField<SlideSurface, bool> Inside = FieldAccess.Instance<SlideSurface, bool>("isHeroInside");

	private static readonly FieldAccess.InstanceField<SlideSurface, float> Grace = FieldAccess.Instance<SlideSurface, float>("jumpGraceTimeLeft");

	private static readonly FieldAccess.StaticField<List<SlideSurface>> Surfaces = FieldAccess.Static<List<SlideSurface>>(typeof(SlideSurface), "_slideSurfaces");

	internal string LastError = "";

	internal SlideSurfaceRouting(LocalSession s, SlideOwnerBackend? backend = null)
	{
		this.s = s;
		this.backend = backend ?? new NativeBackend(s);
	}

	private static bool Busy(SlideSurface surface)
	{
		if (!Attached.Get(surface) && !Inside.Get(surface))
		{
			return Grace.Get(surface) > 0f;
		}
		return true;
	}

	private Claim? Owner(SlideSurface surface)
	{
		PlayerSlot playerSlot = backend.Owner(surface);
		if (claims.TryGetValue(surface, out Claim value))
		{
			if (playerSlot == value.Player && value.Identity.Current)
			{
				return value;
			}
			if (Busy(surface))
			{
				return null;
			}
			claims.Remove(surface);
		}
		if (playerSlot == null || !s.IsCurrent(playerSlot))
		{
			return null;
		}
		value = new Claim(s, playerSlot);
		claims[surface] = value;
		return value;
	}

	internal bool Contact(SlideSurface surface, PlayerSlot? source, bool retired, string method, out NativeContext.Lease scope)
	{
		scope = default;
		if (retired || backend.Retired(surface))
		{
			return false;
		}
		Claim claim = Owner(surface);
		bool flag = Busy(surface);
		if (flag && (claim == null || claim.Player != source))
		{
			return false;
		}
		bool flag2 = method == "OnTriggerEnter2D";
		if (!flag2 && (claim == null || claim.Player != source))
		{
			return false;
		}
		if (source == null)
		{
			if (flag2)
			{
				return !flag;
			}
			return false;
		}
		if (!s.IsCurrent(source) || !source.Requested || !source.Ready || source.Error.Length > 0)
		{
			return false;
		}
		if (method != "OnTriggerExit2D")
		{
			HeroControllerStates cState = source.Hero.cState;
			if (cState == null || !cState.isInCutsceneMovement)
			{
				HeroControllerStates cState2 = source.Hero.cState;
				if ((cState2 == null || !cState2.transitioning) && !source.Hero.IsBlocked(HeroLockStates.ControlLocked))
				{
					goto IL_00e4;
				}
			}
			return false;
		}
		goto IL_00e4;
		IL_00e4:
		if (flag2 && !PartySwitches.Eligible(s, source))
		{
			return false;
		}
		if (flag2 && !flag)
		{
			claims[surface] = new Claim(s, source, managed: true);
		}
		scope = s.Context.Enter(source);
		return true;
	}

	internal bool Scope(SlideSurface surface, string method, out NativeContext.Lease scope)
	{
		scope = default;
		bool flag;
		switch (method)
		{
		case "OnDisable":
		case "OnDestroy":
		case "OnEnable":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		bool flag2 = flag;
		if (flag2)
		{
			Disable(surface);
		}
		if (backend.Retired(surface))
		{
			return flag2;
		}
		Claim claim = Owner(surface);
		if (claim == null)
		{
			flag = flag2;
			if (!flag)
			{
				bool flag3 = !Busy(surface);
				if (flag3)
				{
					bool flag4;
					switch (method)
					{
					case "Update":
					case "FixedUpdate":
					case "OnHeroInterrupted":
						flag4 = true;
						break;
					default:
						flag4 = false;
						break;
					}
					flag3 = flag4;
				}
				flag = flag3;
			}
			return flag;
		}
		PlayerSlot player = claim.Player;
		if (method == "OnHeroInterrupted" && !NativeHooks.PersonalNotificationAllowed(s, player))
		{
			return false;
		}
		switch (method)
		{
		case "Update":
		case "FixedUpdate":
		case "JumpOff":
		case "Detach":
		case "OnAnimationCompleted":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (flag && claim.Managed && claim.ControlTaken && claim.AnimationTaken && !MovementOwned(claim))
		{
			Disable(surface);
			return false;
		}
		flag = ((method == "Update" || method == "FixedUpdate") ? true : false);
		if (flag && !PartySwitches.Eligible(s, player))
		{
			return false;
		}
		scope = s.Context.Enter(player);
		return true;
	}

	internal PlayerSlot? NotificationOwner(SlideSurface surface)
	{
		return Owner(surface)?.Player;
	}

	internal void Observe(SlideSurface surface, bool control)
	{
		Claim claim = Owner(surface);
		if (claim != null && s.Context.Current == claim.Player && !s.Context.IsTargetSelection)
		{
			claim.Managed = true;
			if (control)
			{
				claim.ControlVersion = HeroController.ControlVersion;
				claim.ControlTaken = true;
				claim.AnimationTaken = false;
			}
			else
			{
				claim.AnimationVersion = claim.Player.Hero.AnimationControlVersion;
				claim.AnimationTaken = true;
			}
		}
	}

	private int ControlVersion(PlayerSlot p)
	{
		if (s.Context.Current != p && (s.Context.Current != null || p.Index != 0))
		{
			return p.ControlVersion;
		}
		return HeroController.ControlVersion;
	}

	private bool StillOwned(Claim owner)
	{
		PlayerSlot player = owner.Player;
		HeroControllerStates cState = player.Hero.cState;
		if (owner.Identity.Current && owner.ControlTaken && owner.AnimationTaken && ControlVersion(player) == owner.ControlVersion && cState != null && !player.Down && !player.WaitingForExit && player.Error.Length == 0 && !cState.dead && !cState.hazardDeath && !cState.hazardRespawning && !cState.transitioning && !cState.isInCutsceneMovement)
		{
			PartyTransports transports = s.Transports;
			if (transports == null || !transports.Has(player))
			{
				return !player.Hero.IsBlocked(HeroLockStates.ControlLocked);
			}
		}
		return false;
	}

	private bool MovementOwned(Claim owner)
	{
		if (StillOwned(owner) && owner.Player.Hero.AnimationControlVersion == owner.AnimationVersion && !owner.Player.Hero.IsBlocked(HeroLockStates.AnimationLocked))
		{
			return !owner.Player.Hero.IsBlocked(HeroLockStates.GravityLocked);
		}
		return false;
	}

	internal bool AllowRelease(SlideSurface surface, SlideReleaseKind kind)
	{
		if (backend.Retired(surface))
		{
			return false;
		}
		Claim claim = Owner(surface);
		if (claim == null)
		{
			if (!claims.ContainsKey(surface))
			{
				return backend.Owner(surface) == null;
			}
			return false;
		}
		if (!claim.Managed)
		{
			return claim.Identity.Current;
		}
		if (!StillOwned(claim) || s.Context.Current != claim.Player || s.Context.IsTargetSelection)
		{
			return false;
		}
		HeroController hero = claim.Player.Hero;
		return kind switch
		{
			SlideReleaseKind.Animation => hero.AnimationControlVersion == claim.AnimationVersion && !hero.IsBlocked(HeroLockStates.AnimationLocked), 
			SlideReleaseKind.Gravity => !hero.IsBlocked(HeroLockStates.GravityLocked), 
			SlideReleaseKind.Collider => hero.AnimationControlVersion == claim.AnimationVersion && !hero.IsBlocked(HeroLockStates.AnimationLocked) && !hero.IsBlocked(HeroLockStates.GravityLocked), 
			_ => true, 
		};
	}

	internal bool Tracking(PlayerSlot p)
	{
		if (!s.IsCurrent(p) || !p.Requested || !p.Ready || p.Suspended || !p.Connected)
		{
			return false;
		}
		foreach (SlideSurface item in Surfaces.Get())
		{
			if (backend.Exists(item) && !backend.Retired(item) && Attached.Get(item))
			{
				Claim claim = Owner(item);
				if (claim != null && claim.Player == p && MovementOwned(claim))
				{
					return true;
				}
			}
		}
		return false;
	}

	internal void Disable(SlideSurface surface)
	{
		Claim claim = Owner(surface);
		if (claim == null || !claim.Managed || backend.Retired(surface) || (!Busy(surface) && !claim.ReleasePending))
		{
			return;
		}
		try
		{
			using (s.Context.Enter(claim.Player))
			{
				if (Attached.Get(surface) || claim.ReleasePending)
				{
					claim.ReleasePending = true;
					backend.Cancel(surface);
					claim.ReleasePending = false;
				}
				if (claim.Identity.Current && backend.Owner(surface) == claim.Player)
				{
					backend.ClearContact(surface);
					Grace.Set(surface, 0f);
					Hero.Set(surface, null);
					claims.Remove(surface);
					LastError = "";
				}
			}
		}
		catch (Exception ex)
		{
			claim.ReleasePending = true;
			LastError = ex.ToString();
		}
	}

	internal void Forget(SlideSurface surface)
	{
		claims.Remove(surface);
	}

	internal void Clear()
	{
		claims.Clear();
	}

	internal void Retire(PlayerSlot p)
	{
		HashSet<SlideSurface> hashSet = new HashSet<SlideSurface>(claims.Keys, ReferenceComparer<SlideSurface>.Instance);
		foreach (SlideSurface item in Surfaces.Get())
		{
			hashSet.Add(item);
		}
		RoutineErrors routineErrors = default;
		foreach (SlideSurface item2 in hashSet)
		{
			if (!backend.Exists(item2) || backend.Owner(item2) != p)
			{
				continue;
			}
			Claim claim = Owner(item2);
			if (claim == null || !claim.Identity.Current)
			{
				continue;
			}
			try
			{
				using (s.Context.Enter(p))
				{
					if (Attached.Get(item2))
					{
						backend.Cancel(item2);
					}
					if (claim.Identity.Current && backend.Owner(item2) == p)
					{
						backend.ClearContact(item2);
						Grace.Set(item2, 0f);
						Hero.Set(item2, null);
						claims.Remove(item2);
					}
				}
			}
			catch (Exception error)
			{
				routineErrors.Add(error);
			}
		}
		routineErrors.Throw("Native slope rider retirement failed.");
	}

	internal bool Query(string name, out bool result)
	{
		result = false;
		PlayerSlot playerSlot = s.Context.Current ?? s.Primary;
		if (!s.IsCurrent(playerSlot))
		{
			return true;
		}
		foreach (SlideSurface item in Surfaces.Get())
		{
			if (backend.Exists(item) && !backend.Retired(item))
			{
				Claim claim = Owner(item);
				if (claim != null && claim.Player == playerSlot && ((name == "get_IsHeroInside") ? Inside.Get(item) : ((name == "get_IsHeroSliding") ? Attached.Get(item) : (Grace.Get(item) > 0f))))
				{
					result = true;
					break;
				}
			}
		}
		return true;
	}
}
