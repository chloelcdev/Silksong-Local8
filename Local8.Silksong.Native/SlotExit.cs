using System;
using InControl;
using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

internal sealed class SlotExit
{
	private sealed class NativeBackend : SlotExitBackend
	{
		private readonly LocalSession session;

		internal NativeBackend(LocalSession session)
		{
			this.session = session;
		}

		internal override void Apply(PlayerSlot player, SlotExitPhase phase, HeroActions? actions, HeroActions? primaryActions, InputDevice device)
		{
			switch (phase)
			{
			case SlotExitPhase.Memory:
				session.Memories.Forget(player);
				break;
			case SlotExitPhase.Story:
				session.StoryEquipment.Forget(player);
				break;
			case SlotExitPhase.DisableInput:
				(actions ?? throw Changed()).Enabled = false;
				break;
			case SlotExitPhase.DestroyInput:
				(actions ?? throw Changed()).Destroy();
				break;
			case SlotExitPhase.ReleaseDevice:
				(primaryActions ?? throw Changed()).ExcludeDevices.Remove(device);
				break;
			default:
				throw new ArgumentOutOfRangeException("phase");
			}
		}
	}

	private readonly LocalSession session;

	private readonly LocalSession? active;

	private readonly PlayerSlot player;

	private readonly ActorHandle handle;

	private readonly HeroController hero;

	private readonly PlayerData data;

	private readonly HeroActions? actions;

	private readonly HeroActions? primaryActions;

	private readonly InputDevice device;

	private readonly bool owned;

	private readonly bool excluded;

	private readonly SlotExitBackend backend;

	internal SlotExit(LocalSession session, PlayerSlot player)
		: this(session, player, new NativeBackend(session))
	{
	}

	internal SlotExit(LocalSession session, PlayerSlot player, SlotExitBackend backend)
	{
		if (player.Index < 1 || player.Index > 7)
		{
			throw new ArgumentOutOfRangeException("player");
		}
		this.session = session;
		this.player = player;
		this.backend = backend;
		active = LocalSession.Active;
		handle = player.Handle;
		hero = player.Hero;
		data = player.Data;
		actions = player.Actions;
		primaryActions = session.Primary.Actions;
		device = player.Device;
		owned = player.OwnsActions;
		excluded = player.ExcludedDeviceAdded;
	}

	private bool Current(bool afterBody)
	{
		if (LocalSession.Active == active && session.Slots[player.Index] == player && player.Handle == handle && player.Data == data && player.Actions == actions && player.Device == device && session.Primary.Actions == primaryActions)
		{
			if ((object)player.Hero != hero)
			{
				if (afterBody && (object)player.Hero == null)
				{
					return !session.Registry.IsCurrent(handle);
				}
				return false;
			}
			return true;
		}
		return false;
	}

	internal void Require()
	{
		if (!Current(afterBody: false) || player.OwnsActions != owned || player.ExcludedDeviceAdded != excluded)
		{
			throw Changed();
		}
	}

	private static InvalidOperationException Changed()
	{
		return new InvalidOperationException("La retirada se interrumpió porque cambió la plaza o sus controles.");
	}

	internal void RetireAndRelease(Action retire)
	{
		Require();
		RoutineErrors errors = default;
		bool stale = false;
		bool inputReleased = false;
		try
		{
			retire();
		}
		catch (Exception error)
		{
			errors.Add(error);
		}
		if (Continue())
		{
			Apply(SlotExitPhase.Memory);
			if (Continue())
			{
				Apply(SlotExitPhase.Story);
				if (Continue())
				{
					player.ProfileLoaded = false;
					player.DeferredProfile = null;
					if (owned)
					{
						if (!player.OwnsActions || actions == null || actions == primaryActions)
						{
							errors.Add(Changed());
						}
						else
						{
							Apply(SlotExitPhase.DisableInput);
							if (Continue() && Apply(SlotExitPhase.DestroyInput) && Continue())
							{
								player.OwnsActions = false;
								inputReleased = true;
							}
						}
					}
					if (Continue())
					{
						bool flag = !excluded;
						if (excluded)
						{
							if (!player.ExcludedDeviceAdded || primaryActions == null)
							{
								errors.Add(Changed());
							}
							else
							{
								flag = Apply(SlotExitPhase.ReleaseDevice);
							}
						}
						if (Continue())
						{
							if (flag)
							{
								player.ExcludedDeviceAdded = false;
								player.Device = InputDevice.Null;
							}
							player.Down = (player.Suspended = false);
							Exception ex = errors.Result("Slot exit cleanup failed.");
							player.Error = ((ex == null) ? "" : ("Retirada incompleta: " + ex.GetBaseException().Message));
							session.Status = ((ex == null) ? ("P" + (player.Index + 1) + " retirado.") : ("P" + (player.Index + 1) + ": retirada incompleta; revisa el registro."));
						}
					}
				}
			}
		}
		errors.Throw("Slot exit cleanup failed.");
		bool Apply(SlotExitPhase phase)
		{
			try
			{
				backend.Apply(player, phase, actions, primaryActions, device);
				return true;
			}
			catch (Exception error2)
			{
				errors.Add(error2);
				return false;
			}
		}
		bool Continue()
		{
			if (stale)
			{
				return false;
			}
			if (Current(afterBody: true) && player.OwnsActions == (!inputReleased && owned) && player.ExcludedDeviceAdded == excluded)
			{
				return true;
			}
			stale = true;
			errors.Add(Changed());
			return false;
		}
	}
}
