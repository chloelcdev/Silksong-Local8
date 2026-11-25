using GlobalEnums;
using HutongGames.PlayMaker;

namespace Local8.Silksong.Native;

internal static class NativeLocomotion
{
	private static readonly FieldAccess.InstanceField<HeroController, PlayMakerFSM?> Sprint = FieldAccess.Instance<HeroController, PlayMakerFSM>("sprintFSM");

	private static readonly FieldAccess.InstanceField<HeroController, PlayMakerFSM?> Harpoon = FieldAccess.Instance<HeroController, PlayMakerFSM>("harpoonDashFSM");

	private static readonly FieldAccess.InstanceField<HeroController, PlayMakerFSM?> Umbrella = FieldAccess.Instance<HeroController, PlayMakerFSM>("umbrellaFSM");

	private static readonly FieldAccess.InstanceField<HeroController, PlayMakerFSM?> Mantle = FieldAccess.Instance<HeroController, PlayMakerFSM>("mantleFSM");

	internal static bool SprintDeparture(HeroController hero)
	{
		PlayMakerFSM playMakerFSM = Sprint.Get(hero);
		if (!hero.cState.dashing && !hero.cState.isSprinting)
		{
			if ((bool)playMakerFSM)
			{
				return playMakerFSM.GetFsmBoolIfExists("Is Sprinting");
			}
			return false;
		}
		return true;
	}

	internal static void ResumeEntranceSprint(HeroController hero)
	{
		PlayMakerFSM playMakerFSM = Sprint.Get(hero);
		if ((bool)playMakerFSM)
		{
			playMakerFSM.SendEvent("ENTER SPRINTING");
		}
	}

	internal static void Observe(PlayerSlot p, Fsm? source, string method)
	{
		bool flag = !p.Hero.controlReqlinquished;
		if (!flag)
		{
			bool flag2 = ((method == "RelinquishControl" || method == "RelinquishControlNotVelocity") ? true : false);
			flag = flag2;
		}
		if (flag)
		{
			p.LocomotionControl = default;
		}
		if (!p.Hero.controlReqlinquished || source == null)
		{
			return;
		}
		string name = source.Name;
		string activeStateName = source.ActiveStateName;
		FieldAccess.InstanceField<HeroController, PlayMakerFSM> instanceField;
		switch (name)
		{
		case "Sprint":
			if (!(activeStateName == "Start Sprint") || !(method == "RelinquishControlNotVelocity"))
			{
				goto default;
			}
			instanceField = Sprint;
			break;
		case "Harpoon Dash":
			if ((!(activeStateName == "Take Control") && !(activeStateName == "Dash")) || !(method == "RelinquishControlNotVelocity"))
			{
				goto default;
			}
			instanceField = Harpoon;
			break;
		case "Umbrella Float":
			if (!(activeStateName == "Take Control") || !(method == "RelinquishControlNotVelocity"))
			{
				goto default;
			}
			instanceField = Umbrella;
			break;
		case "Mantle":
			if (!(activeStateName == "Take Control") || !(method == "RelinquishControl"))
			{
				goto default;
			}
			instanceField = Mantle;
			break;
		default:
			instanceField = null;
			break;
		}
		PlayMakerFSM playMakerFSM = instanceField?.Get(p.Hero);
		if ((object)playMakerFSM != null && (bool)playMakerFSM && playMakerFSM.Fsm == source)
		{
			p.LocomotionControl = (Actor: p.Handle, Version: HeroController.ControlVersion);
		}
	}

	internal static bool Tracking(LocalSession s, PlayerSlot p)
	{
		if (!p.Hero.controlReqlinquished || !s.IsCurrent(p))
		{
			return false;
		}
		int version = (((s.Context.Current ?? s.Primary) == p) ? HeroController.ControlVersion : p.ControlVersion);
		return Tracking(p, version);
	}

	internal static Fsm? ActiveHarpoon(LocalSession s, PlayerSlot p)
	{
		if (!p.Hero.controlReqlinquished || !s.IsCurrent(p))
		{
			return null;
		}
		PlayMakerFSM playMakerFSM = Harpoon.Get(p.Hero);
		if (!playMakerFSM || !playMakerFSM.isActiveAndEnabled)
		{
			return null;
		}
		return playMakerFSM.Fsm;
	}

	internal static bool Tracking(PlayerSlot p, int version)
	{
		HeroController hero = p.Hero;
		HeroControllerStates cState = hero.cState;
		if (p.LocomotionControl.Actor == p.Handle && p.LocomotionControl.Version == version && hero.controlReqlinquished && cState != null && !cState.dead && !cState.hazardDeath && !cState.hazardRespawning && !cState.transitioning && !cState.isInCutsceneMovement)
		{
			return !hero.IsBlocked(HeroLockStates.ControlLocked);
		}
		return false;
	}
}
