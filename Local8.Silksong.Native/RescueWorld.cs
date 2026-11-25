using System;
using GlobalEnums;
using InControl;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal class RescueWorld
{
	private static readonly Action<HeroController> ResetRegen = FieldAccess.OpenMethod<Action<HeroController>>(typeof(HeroController), "ResetSilkRegen", Array.Empty<Type>());

	protected readonly LocalSession s;

	internal virtual float Now => Time.unscaledTime;

	internal virtual float Delta => Time.deltaTime;

	internal virtual float HoldDelta => Time.unscaledDeltaTime;

	internal RescueWorld(LocalSession s)
	{
		this.s = s;
	}

	internal virtual bool Held(PlayerSlot p)
	{
		if (p.Index != 0)
		{
			return LocalControls.RescueHeld(p.Actions, p.Device);
		}
		InputDevice inputDevice = EquipmentPanelInput.DeviceFor(s, p);
		if (!Input.GetKey(s.Settings.RescueKey.Value))
		{
			if (inputDevice != InputDevice.Null && inputDevice.IsAttached)
			{
				return inputDevice.GetControl(InputControlType.RightStickButton).IsPressed;
			}
			return false;
		}
		return true;
	}

	internal virtual bool Alive(PlayerSlot p)
	{
		if (p.Requested && p.Ready)
		{
			return p.Alive;
		}
		return false;
	}

	internal virtual bool CanStart(PlayerSlot p)
	{
		if (!SharedWeakness.Active(s) && Alive(p) && p.Connected && !p.Suspended && !p.WaitingForExit && s.Count > 1 && s.GameplayAllowed && !p.Data.atBench && !p.Data.isInventoryOpen && !p.Hero.cState.transitioning && !p.Hero.cState.hazardDeath && !p.Hero.cState.hazardRespawning && !p.Hero.cState.isInCutsceneMovement && !p.Hero.controlReqlinquished && p.Hero.Body.simulated)
		{
			return !p.Hero.IsInputBlocked();
		}
		return false;
	}

	internal virtual bool CanPlace(PlayerSlot p)
	{
		if (s.GameplayAllowed && p.Connected && !p.Suspended && !p.WaitingForExit)
		{
			PartySequences sequences = s.Sequences;
			if (sequences == null || !sequences.Cinematic)
			{
				PartyTransports transports = s.Transports;
				if ((transports == null || !transports.Has(p)) && !p.Hero.controlReqlinquished && !p.Hero.cState.isInCutsceneMovement && !p.Hero.cState.transitioning && !p.Hero.cState.hazardDeath && !p.Hero.cState.hazardRespawning)
				{
					return !p.Hero.IsBlocked(HeroLockStates.ControlLocked);
				}
			}
		}
		return false;
	}

	internal virtual bool CanReturn(PlayerSlot p)
	{
		if (s.RoomReady && p.Connected && !p.Suspended)
		{
			PartySequences sequences = s.Sequences;
			if (sequences == null || !sequences.Cinematic)
			{
				PartyTransports transports = s.Transports;
				if ((transports == null || !transports.Has(p)) && !p.Hero.controlReqlinquished && !p.Hero.cState.isInCutsceneMovement && !p.Hero.cState.transitioning && !p.Hero.cState.hazardDeath && !p.Hero.cState.hazardRespawning)
				{
					return !p.Hero.IsBlocked(HeroLockStates.ControlLocked);
				}
			}
		}
		return false;
	}

	internal virtual Vector3 Position(PlayerSlot p)
	{
		return p.Hero.transform.position;
	}

	internal virtual void Position(PlayerSlot p, Vector3 at)
	{
		p.Hero.transform.position = at;
	}

	internal virtual bool Simulated(PlayerSlot p)
	{
		return p.Hero.Body.simulated;
	}

	internal virtual void Simulation(PlayerSlot p, bool value)
	{
		s.SetSimulation(p, value);
	}

	internal virtual bool NativeOwnsBody(PlayerSlot p)
	{
		PartyTransports transports = s.Transports;
		if ((transports == null || !transports.Has(p)) && !p.Hero.controlReqlinquished && !p.Hero.cState.isInCutsceneMovement && !p.Hero.cState.transitioning)
		{
			return p.Hero.IsBlocked(HeroLockStates.ControlLocked);
		}
		return true;
	}

	internal virtual void SpendSilk(PlayerSlot p, int amount)
	{
		if (amount > 0)
		{
			p.Data.TakeSilk(amount);
			GameCameras silentInstance = GameCameras.SilentInstance;
			if ((bool)silentInstance && (bool)silentInstance.silkSpool)
			{
				silentInstance.silkSpool.RefreshSilk(SilkSpool.SilkAddSource.Normal, SilkSpool.SilkTakeSource.Normal);
			}
			ResetRegen(p.Hero);
		}
	}

	internal virtual void Freeze(PlayerSlot p)
	{
		p.Hero.ResetVelocity();
	}

	internal virtual Vector2 Steering(PlayerSlot p)
	{
		return p.Actions.MoveVector.Value;
	}

	internal virtual void Prepare(ActorPreparation identity)
	{
		identity.CancelActions(preserveDamage: true);
	}

	internal virtual RescueVeil Capture(PlayerSlot p)
	{
		return new ActorVeil(p.Hero.gameObject);
	}

	internal virtual bool Near(PlayerSlot target, PlayerSlot actor, out Vector3 point, float preferred = float.NaN)
	{
		return s.Landing.RescueNear(target, actor, out point, preferred);
	}

	internal virtual bool Supported(Vector3 point, PlayerSlot p)
	{
		return s.Landing.Supported(point, p);
	}

	internal virtual bool Route(PlayerSlot p, Vector3 from, Vector3 to)
	{
		return s.Landing.Flight(from, to, p);
	}

	internal virtual Vector3 Bound(Vector3 from, Vector2 delta)
	{
		Vector3 result = from;
		if (s.Camera.TryView(out var min, out var max))
		{
			result.x = (float)PartyPresence.Leash(result.x, delta.x, min.x, max.x);
			result.y = (float)PartyPresence.Leash(result.y, delta.y, min.y, max.y);
		}
		else
		{
			result += (Vector3)delta;
		}
		result.x = Mathf.Clamp(result.x, 0.75f, Mathf.Max(0.75f, s.Manager.sceneWidth - 0.75f));
		result.y = Mathf.Clamp(result.y, 0.75f, Mathf.Max(0.75f, s.Manager.sceneHeight - 0.75f));
		return result;
	}

	internal virtual void Restore(PlayerSlot p)
	{
		s.RestoreActor(p, preserveDamage: true);
	}

	internal virtual void ClearInput(PlayerSlot p)
	{
		p.Actions.ClearInputState();
		Array.Clear(p.Queue, 0, p.Queue.Length);
		p.ForceDreamRepress = true;
	}

	internal virtual RescueReveal? Reveal(PlayerSlot p)
	{
		return new NativeRescueReveal(s, p);
	}

	internal virtual RescueVisual? Visual(PlayerSlot p, Vector3 at)
	{
		return new NativeRescueVisual(s, p, at);
	}
}
