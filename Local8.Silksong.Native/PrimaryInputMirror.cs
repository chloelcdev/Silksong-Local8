using System.Collections.Generic;
using System.IO;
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

		internal MirrorBinding(PlayerAction source)
		{
			Source = source;
		}

		public override string Name => "P1 " + Source.Name;

		public override string DeviceName => "P1 mirror";

		public override InputDeviceClass DeviceClass => InputDeviceClass.Unknown;

		public override InputDeviceStyle DeviceStyle => InputDeviceStyle.Unknown;

		// None: InControl's loader skips it, so a profile saved while mirroring still loads.
		public override BindingSourceType BindingSourceType => BindingSourceType.None;

		public override float GetValue(InputDevice inputDevice)
		{
			return Source.Value;
		}

		public override bool GetState(InputDevice inputDevice)
		{
			return Source.IsPressed;
		}

		public override bool Equals(BindingSource other)
		{
			if (other is MirrorBinding mirrorBinding)
			{
				return mirrorBinding.Source == Source;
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
				if (item is MirrorBinding)
				{
					playerAction.RemoveBinding(item);
				}
			}
		}
	}
}
