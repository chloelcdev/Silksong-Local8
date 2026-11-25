using System;
using System.Runtime.CompilerServices;
using InControl;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class NativeMenuInput
{
	private sealed class Interrupted
	{
		internal readonly PlayerSlot Owner;

		internal readonly ActorHandle Handle;

		internal readonly HeroActions Actions;

		internal readonly long InventoryVersion;

		internal readonly long InteractionVersion;

		internal readonly long TravelVersion;

		internal readonly long ReleaseVersion;

		internal bool Submit;

		internal bool Extra;

		internal bool SubmitReleased;

		internal bool ExtraReleased;

		internal bool Dispatching;

		internal Interrupted(LocalSession s, PlayerSlot p, InventoryPaneInput input)
		{
			Owner = p;
			Handle = p.Handle;
			Actions = p.Actions;
			InventoryVersion = s.Inventory.Version;
			InteractionVersion = s.InteractionRouting?.Version ?? 0;
			TravelVersion = s.Transports?.Menus.Version ?? 0;
			ReleaseVersion = s.PanelInput.ReleaseVersion(p.Index, p.Actions);
			Submit = NativeMenuInput.Submit.Get(input);
			Extra = NativeMenuInput.Extra.Get(input);
		}
	}

	private readonly LocalSession s;

	private readonly Func<bool> focused;

	private readonly Func<bool> externalBlocked;

	private readonly Action<InventoryPaneInput, string> send;

	private readonly ConditionalWeakTable<InventoryPaneInput, Interrupted> interrupted = new ConditionalWeakTable<InventoryPaneInput, Interrupted>();

	private static readonly FieldAccess.InstanceField<InventoryPaneInput, InputHandler?> Handler = FieldAccess.Instance<InventoryPaneInput, InputHandler>("ih");

	private static readonly FieldAccess.InstanceField<InventoryPaneInput, bool> Submit = FieldAccess.Instance<InventoryPaneInput, bool>("wasSubmitPressed");

	private static readonly FieldAccess.InstanceField<InventoryPaneInput, bool> Extra = FieldAccess.Instance<InventoryPaneInput, bool>("wasExtraPressed");

	private static readonly FieldAccess.InstanceField<InventoryPaneInput, bool> RepeatSubmit = FieldAccess.Instance<InventoryPaneInput, bool>("isRepeatingSubmit");

	private static readonly FieldAccess.InstanceField<InventoryPaneInput, bool> RepeatDirection = FieldAccess.Instance<InventoryPaneInput, bool>("isRepeatingDirection");

	internal NativeMenuInput(LocalSession session, Func<bool>? focused = null, Func<bool>? externalBlocked = null, Action<InventoryPaneInput, string>? send = null)
	{
		s = session;
		this.focused = focused ?? ((Func<bool>)(() => Application.isFocused));
		this.externalBlocked = externalBlocked ?? ((Func<bool>)(() => s.Compatibility.BlocksInput));
		this.send = send ?? ((Action<InventoryPaneInput, string>)((InventoryPaneInput input, string name) =>
		{
			FSMUtility.SendEventToGameObject(input.gameObject, name);
		}));
	}

	internal PlayerSlot? Owner(HeroActions? actions)
	{
		if (actions == null)
		{
			return null;
		}
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot.Actions == actions)
			{
				return playerSlot;
			}
		}
		return null;
	}

	internal bool ActionsAllowed(PlayerSlot p, bool gameplayAllowed)
	{
		if (!gameplayAllowed && !UiMessages.InputFor(s, p) && !MenuWindows.InputFor(s, p) && !s.Inventory.InputFor(p))
		{
			PartyTransports transports = s.Transports;
			if (transports == null || !transports.Menus.InputFor(p))
			{
				PartyInteractionRouting interactionRouting = s.InteractionRouting;
				if (interactionRouting == null || !interactionRouting.InputFor(p))
				{
					goto IL_0097;
				}
			}
		}
		if (Allows(p) && !p.WaitingForExit)
		{
			PartyTransports transports2 = s.Transports;
			if (transports2 == null)
			{
				return true;
			}
			return !transports2.Has(p);
		}
		goto IL_0097;
		IL_0097:
		return false;
	}

	internal bool TryAction(HeroActions? actions, bool ignoreAttack, bool continuous, out Platform.MenuActions value)
	{
		value = Platform.MenuActions.None;
		PlayerSlot playerSlot = Owner(actions);
		if (playerSlot == null)
		{
			return false;
		}
		if (playerSlot.Index == 0)
		{
			if (s.Inventory.Owner != playerSlot)
			{
				PartyTransports transports = s.Transports;
				if (transports == null || !transports.Menus.InputFor(playerSlot))
				{
					PartyInteractionRouting interactionRouting = s.InteractionRouting;
					if ((interactionRouting == null || !interactionRouting.InputFor(playerSlot)) && !UiMessages.InputFor(s, playerSlot) && !MenuWindows.InputFor(s, playerSlot))
					{
						goto IL_00af;
					}
				}
			}
			if (s.Context.Current != playerSlot || s.Context.IsTargetSelection)
			{
				goto IL_00af;
			}
		}
		if (Allows(playerSlot))
		{
			value = PartyInventory.MenuAction(actions, ignoreAttack, continuous);
		}
		return true;
		IL_00af:
		return false;
	}

	private void RequireRelease(PlayerSlot? owner)
	{
		if (owner != null && owner.Requested && s.IsCurrent(owner) && owner.Actions != null)
		{
			InputDevice device = ((owner.Index == 0) ? (owner.Actions.Device ?? owner.Actions.ActiveDevice ?? InputDevice.Null) : owner.Device);
			s.PanelInput.Sync(owner.Index, owner.Actions, device, open: true, focused: false);
		}
	}

	internal bool Allows(PlayerSlot? owner)
	{
		if (owner != null && (!owner.Requested || !owner.Ready || !s.IsCurrent(owner) || owner.Down || owner.Suspended || !owner.Connected || owner.Error.Length > 0))
		{
			return false;
		}
		if (s.PanelOpen || s.Inventory.EquipmentVisible)
		{
			RequireRelease(owner);
			return false;
		}
		if (!focused())
		{
			RequireRelease(owner);
			return false;
		}
		if (externalBlocked())
		{
			return false;
		}
		if (owner != null)
		{
			return !s.PanelInput.Blocked(owner.Index, owner.Actions);
		}
		return true;
	}

	private bool Current(Interrupted entry, PlayerSlot? p)
	{
		if (entry.Owner == p && entry.Handle == p.Handle && entry.Actions == p.Actions && entry.InventoryVersion == s.Inventory.Version && entry.InteractionVersion == (s.InteractionRouting?.Version ?? 0) && entry.TravelVersion == (s.Transports?.Menus.Version ?? 0) && p.Requested && p.Ready && s.IsCurrent(p) && !p.Down && !p.Suspended && p.Connected)
		{
			return p.Error.Length == 0;
		}
		return false;
	}

	private bool Registered(InventoryPaneInput input, Interrupted entry)
	{
		if (interrupted.TryGetValue(input, out Interrupted value))
		{
			return value == entry;
		}
		return false;
	}

	private void ObserveRelease(Interrupted entry)
	{
		PlayerSlot owner = entry.Owner;
		HeroActions actions = entry.Actions;
		InputDevice device = ((owner.Index == 0) ? (actions.Device ?? actions.ActiveDevice ?? InputDevice.Null) : owner.Device);
		bool flag = entry.ReleaseVersion != s.PanelInput.ReleaseVersion(owner.Index, actions);
		entry.SubmitReleased |= flag || (!LocalControls.Pressed(actions.MenuSubmit, device) && !LocalControls.Pressed(actions.Jump, device));
		entry.ExtraReleased |= flag || (!LocalControls.Pressed(actions.MenuExtra, device) && !LocalControls.Pressed(actions.Dash, device));
	}

	internal void Reset(InventoryPaneInput input, bool opening = false)
	{
		interrupted.Remove(input);
		if (opening)
		{
			RepeatSubmit.Set(input, value: false);
		}
	}

	internal bool BeforeRead(InventoryPaneInput input, PlayerSlot? p, bool allowed)
	{
		if ((object)Handler.Get(input) != s.Input || p == null)
		{
			interrupted.Remove(input);
			return allowed;
		}
		interrupted.TryGetValue(input, out Interrupted value);
		if (value != null && !Current(value, p))
		{
			interrupted.Remove(input);
			value = null;
		}
		if (!allowed)
		{
			if (value == null && (Submit.Get(input) || Extra.Get(input)))
			{
				value = new Interrupted(s, p, input);
				if (!Current(value, p))
				{
					return false;
				}
				interrupted.Add(input, value);
			}
			if (value != null && !value.Dispatching)
			{
				ObserveRelease(value);
			}
			return false;
		}
		if (value == null)
		{
			return true;
		}
		if (value.Dispatching)
		{
			return false;
		}
		if (s.Input.inputActions != value.Actions)
		{
			interrupted.Remove(input);
			return true;
		}
		ObserveRelease(value);
		if ((value.Submit && !value.SubmitReleased) || (value.Extra && !value.ExtraReleased))
		{
			return false;
		}
		value.Dispatching = true;
		try
		{
			if (value.Submit)
			{
				value.Submit = false;
				if (Submit.Get(input))
				{
					Submit.Set(input, value: false);
					RepeatSubmit.Set(input, value: false);
					RepeatDirection.Set(input, value: false);
					send(input, "UI CONFIRM RELEASED");
				}
				if (!Registered(input, value) || !Current(value, p))
				{
					return false;
				}
				if (Submit.Get(input))
				{
					interrupted.Remove(input);
					return false;
				}
				if (!Allows(p))
				{
					return false;
				}
			}
			if (value.Extra)
			{
				value.Extra = false;
				if (Extra.Get(input))
				{
					Extra.Set(input, value: false);
					RepeatDirection.Set(input, value: false);
					send(input, "UI EXTRA RELEASED");
				}
				if (!Registered(input, value) || !Current(value, p))
				{
					return false;
				}
				if (Extra.Get(input))
				{
					interrupted.Remove(input);
					return false;
				}
			}
			interrupted.Remove(input);
			return Allows(p);
		}
		finally
		{
			value.Dispatching = false;
		}
	}
}
