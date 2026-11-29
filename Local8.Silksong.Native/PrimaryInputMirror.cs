using System.Collections.Generic;
using System.IO;
using System.Linq;
using InControl;

namespace Local8.Silksong.Native;

// Testing aid (Controls/MirrorPrimaryInput): every joined guest also reacts to P1's gameplay input, so
// one controller drives all Hornets. Implemented as an extra InControl binding on each guest action
// that reads the matching P1 action, so the game sees ordinary input (WasPressed etc. behave natively)
// and each player keeps its own HeroActions object (ownership checks compare references).
// Menu, pause, inventory and quick-map actions are never mirrored.
internal static class PrimaryInputMirror
{
	private sealed class MirrorBinding : BindingSource
	{
		internal readonly PlayerAction Source;

		// Read only the source's own (non-mirror) bindings: lets P1 read a follower's real controller
		// while that follower also mirrors P1, without the two feeding each other.
		internal readonly bool OwnOnly;

		// Added by MergeParty (shared script prompts), removed only by it.
		internal readonly bool Party;

		// The device the source player's bindings read from. Guests' HeroActions.Device is not set
		// (the mod tracks the pad on PlayerSlot.Device), so reading Owner.Device saw no input at all
		// and P2 could not press Bind in the opening.
		private readonly System.Func<InputDevice>? device;

		internal MirrorBinding(PlayerAction source, bool ownOnly = false, System.Func<InputDevice>? device = null, bool party = false)
		{
			Source = source;
			OwnOnly = ownOnly;
			Party = party;
			this.device = device;
		}

		private float Own()
		{
			InputDevice inputDevice = device?.Invoke() ?? Source.Owner?.Device ?? InputManager.ActiveDevice;
			float num = 0f;
			foreach (BindingSource unfilteredBinding in Source.UnfilteredBindings)
			{
				if (!(unfilteredBinding is MirrorBinding))
				{
					num = System.Math.Max(num, unfilteredBinding.GetValue(inputDevice));
				}
			}
			return num;
		}

		public override string Name => "P1 " + Source.Name;

		public override string DeviceName => "P1 mirror";

		public override InputDeviceClass DeviceClass => InputDeviceClass.Unknown;

		public override InputDeviceStyle DeviceStyle => InputDeviceStyle.Unknown;

		// None: InControl's loader skips it, so a profile saved while mirroring still loads.
		public override BindingSourceType BindingSourceType => BindingSourceType.None;

		public override float GetValue(InputDevice inputDevice)
		{
			if (!OwnOnly)
			{
				return Source.Value;
			}
			return Own();
		}

		public override bool GetState(InputDevice inputDevice)
		{
			if (!OwnOnly)
			{
				return Source.IsPressed;
			}
			return Own() > 0.5f;
		}

		public override bool Equals(BindingSource other)
		{
			if (other is MirrorBinding mirrorBinding)
			{
				if (mirrorBinding.Source == Source)
				{
					return mirrorBinding.OwnOnly == OwnOnly && mirrorBinding.Party == Party;
				}
				return false;
			}
			return false;
		}

		public override bool Equals(object obj)
		{
			return obj is BindingSource other && Equals(other);
		}

		public override int GetHashCode()
		{
			return Source.GetHashCode();
		}

		public override void Save(BinaryWriter writer)
		{
		}

		public override void Load(BinaryReader reader, ushort dataFormatVersion)
		{
		}
	}

	private static readonly Dictionary<HeroActions, HeroActions> mirrored = new Dictionary<HeroActions, HeroActions>();

	private static PlayerAction[] Gameplay(HeroActions a)
	{
		return new PlayerAction[17]
		{
			a.Left, a.Right, a.Up, a.Down, a.Jump, a.Attack, a.Dash, a.Cast, a.QuickCast, a.SuperDash,
			a.DreamNail, a.Evade, a.Taunt, a.RsUp, a.RsDown, a.RsLeft, a.RsRight
		};
	}

	internal static void Tick(LocalSession s)
	{
		bool enabled = s.Bound && s.Controls.MirrorPrimary.Value;
		HeroActions? primary = s.Primary.Actions;
		foreach (PlayerSlot slot in s.Slots)
		{
			if (slot.Index == 0 || slot.Actions == null)
			{
				continue;
			}
			bool want = enabled && primary != null && slot.Requested && slot.Actions != primary;
			mirrored.TryGetValue(slot.Actions, out HeroActions current);
			if (current != null && !slot.Actions.Jump.UnfilteredBindings.Any((BindingSource b) => b is MirrorBinding { OwnOnly: false }))
			{
				// Something removed the testing-mirror bindings behind our back: re-add them.
				mirrored.Remove(slot.Actions);
				current = null;
				s.ReportFlow("input", "WARNING testing mirror bindings were missing; restoring them", slot.Index + 1);
			}
			if (want && current != primary)
			{
				Remove(slot.Actions);
				PlayerAction[] target = Gameplay(slot.Actions);
				PlayerAction[] source = Gameplay(primary);
				for (int i = 0; i < target.Length; i++)
				{
					target[i].AddBinding(new MirrorBinding(source[i]));
				}
				mirrored[slot.Actions] = primary;
				s.ReportFlow("input", "mirroring P1 gameplay input onto this player (testing option)", slot.Index + 1);
			}
			else if (!want && current != null)
			{
				Remove(slot.Actions);
				s.ReportFlow("input", "stopped mirroring P1 input", slot.Index + 1);
			}
		}
	}

	// During a mirrored scripted sequence (SequenceMirror) P1's actions also read each follower's
	// gameplay actions, so the script's input listeners (e.g. "press Bind") accept anyone's press.
	// P1 is held for the whole sequence, so this cannot move P1. The merged bindings read only each
	// follower's own controls, so it also works while the testing mirror (P1 -> guests) is on.
	private static readonly Dictionary<PlayerSlot, HeroActions> merged = new Dictionary<PlayerSlot, HeroActions>();

	private static HeroActions? mergedInto;

	internal static void MergeFollowers(LocalSession s, PlayerSlot owner, HashSet<PlayerSlot>? followers)
	{
		HeroActions? actions = owner.Actions;
		bool flag = followers != null && actions != null;
		if (mergedInto != null && (!flag || mergedInto != actions))
		{
			foreach (PlayerAction playerAction in Gameplay(mergedInto))
			{
				foreach (BindingSource item in new List<BindingSource>(playerAction.UnfilteredBindings))
				{
					// Only the sequence-merge bindings: the held player may also carry the testing
					// mirror (P1 -> guest), which removing all MirrorBindings used to strip.
					if (item is MirrorBinding { OwnOnly: true, Party: false })
					{
						playerAction.RemoveBinding(item);
					}
				}
			}
			s.ReportFlow("input", "stopped merging " + merged.Count + " follower(s) into P1's input", 1);
			merged.Clear();
			mergedInto = null;
		}
		if (!flag)
		{
			return;
		}
		foreach (PlayerSlot follower in followers)
		{
			HeroActions? actions2 = follower.Actions;
			if (actions2 == null || actions2 == actions || (merged.TryGetValue(follower, out HeroActions value) && value == actions2))
			{
				continue;
			}
			PlayerAction[] target = Gameplay(actions);
			PlayerAction[] source = Gameplay(actions2);
			for (int i = 0; i < target.Length; i++)
			{
				PlayerSlot pad = follower;
				target[i].AddBinding(new MirrorBinding(source[i], ownOnly: true, () => pad.Device ?? InputDevice.Null));
			}
			merged[follower] = actions2;
			mergedInto = actions;
			s.ReportFlow("input", "merged this follower's input (" + ((follower.Device == null || follower.Device == InputDevice.Null) ? "keyboard" : follower.Device.Name) + ") into P" + (owner.Index + 1) + "'s for the scripted sequence", follower.Index + 1);
		}
	}

	// While players share a scene script (ShadowScripts: each runs its own copy), every member's button
	// actions also read every other member's own controls, so a prompt ("press Bind") pressed by anyone
	// advances every copy at once. Movement (left/right/up/down, right stick) stays per player: each copy
	// steers its own Hornet.
	private static readonly Dictionary<HeroActions, PlayerSlot> partyMerged = new Dictionary<HeroActions, PlayerSlot>();

	private static string partyKey = "";

	private static PlayerAction[] Buttons(HeroActions a)
	{
		return new PlayerAction[9] { a.Jump, a.Attack, a.Dash, a.Cast, a.QuickCast, a.SuperDash, a.DreamNail, a.Evade, a.Taunt };
	}

	private static InputDevice DeviceOf(PlayerSlot p)
	{
		InputDevice? inputDevice = ((p.Index == 0) ? p.NativeController : p.Device);
		if (inputDevice == null || inputDevice == InputDevice.Null)
		{
			if (p.Index != 0)
			{
				return InputDevice.Null;
			}
			return InputManager.ActiveDevice;
		}
		return inputDevice;
	}

	internal static void MergeParty(LocalSession s, ICollection<PlayerSlot>? members)
	{
		if ((members == null || members.Count < 2) && partyKey.Length == 0)
		{
			return;
		}
		string text = "";
		if (members != null && members.Count > 1)
		{
			List<string> list = new List<string>();
			foreach (PlayerSlot member in members)
			{
				if (member.Actions != null)
				{
					list.Add(member.Index + ":" + member.Actions.GetHashCode());
				}
			}
			list.Sort(System.StringComparer.Ordinal);
			text = string.Join(",", list);
		}
		if (text == partyKey)
		{
			return;
		}
		if (partyMerged.Count != 0)
		{
			foreach (HeroActions key in partyMerged.Keys)
			{
				foreach (PlayerAction playerAction in Buttons(key))
				{
					foreach (BindingSource item in new List<BindingSource>(playerAction.UnfilteredBindings))
					{
						if (item is MirrorBinding { Party: true })
						{
							playerAction.RemoveBinding(item);
						}
					}
				}
			}
			s.ReportFlow("input", "stopped sharing button presses between " + partyMerged.Count + " players in a scene script");
			partyMerged.Clear();
		}
		partyKey = text;
		if (text.Length == 0 || members == null)
		{
			return;
		}
		foreach (PlayerSlot member2 in members)
		{
			HeroActions? actions = member2.Actions;
			if (actions == null)
			{
				continue;
			}
			PlayerAction[] target = Buttons(actions);
			foreach (PlayerSlot member3 in members)
			{
				HeroActions? actions2 = member3.Actions;
				if (member3 == member2 || actions2 == null || actions2 == actions)
				{
					continue;
				}
				PlayerAction[] source = Buttons(actions2);
				PlayerSlot pad = member3;
				for (int i = 0; i < target.Length; i++)
				{
					target[i].AddBinding(new MirrorBinding(source[i], ownOnly: true, () => DeviceOf(pad), party: true));
				}
			}
			partyMerged[actions] = member2;
		}
		s.ReportFlow("input", "sharing button presses (not movement) between " + partyMerged.Count + " players while they share a scene script");
	}

	private static void Remove(HeroActions actions)
	{
		if (!mirrored.Remove(actions))
		{
			return;
		}
		foreach (PlayerAction playerAction in Gameplay(actions))
		{
			foreach (BindingSource item in new List<BindingSource>(playerAction.UnfilteredBindings))
			{
				if (item is MirrorBinding { OwnOnly: false })
				{
					playerAction.RemoveBinding(item);
				}
			}
		}
	}
}
