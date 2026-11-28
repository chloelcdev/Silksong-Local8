using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using BepInEx.Configuration;
using InControl;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class LocalControls
{
	private sealed class ActionOwner : IDisposable
	{
		internal readonly HeroActions Value;

		internal ActionOwner(HeroActions value)
		{
			Value = value;
		}

		public void Dispose()
		{
			Value.Destroy();
		}
	}

	private readonly LocalSession session;

	private readonly ConfigEntry<string>[] profiles = new ConfigEntry<string>[8];

	private readonly ConfigEntry<string>[] nativeKeyboard = new ConfigEntry<string>[8];

	private readonly ConfigEntry<string>[] nativeController = new ConfigEntry<string>[8];

	private readonly ConfigEntry<int>[] keyboardRevision = new ConfigEntry<int>[8];

	private readonly ConfigEntry<int>[] controllerRevision = new ConfigEntry<int>[8];

	internal readonly ConfigEntry<bool> SharedKeyboard;

	internal readonly ConfigEntry<bool> MirrorPrimary;

	internal const string DefaultKeyboard2 = "G,H,Y,B,Space,E,R,W,U,O,N,P";

	internal static readonly string[] Labels = new string[18]
	{
		"Izquierda", "Derecha", "Arriba / interactuar", "Abajo", "Saltar", "Atacar", "Esprintar", "Seda / curación", "Habilidad / herramienta", "Arpón",
		"Needolin", "Rescate / pestaña siguiente", "Inventario", "Equipo", "Mapa", "Diario", "Misiones", "Pestaña anterior"
	};

	internal LocalControls(LocalSession session, ConfigFile config)
	{
		this.session = session;
		SharedKeyboard = config.Bind("Controls", "AllowSharedKeyboardForTesting", defaultValue: false, "Permite solapar teclado y ratón entre jugadores para pruebas.");
		MirrorPrimary = config.Bind("Controls", "MirrorPrimaryInput", defaultValue: false, "Testing aid: every joined player also follows P1's gameplay input (not menus), so one controller can drive both Hornets.");
		string[] array = new string[5] { "", "G,H,Y,B,Space,E,R,W,U,O,N,P", "Pad4,Pad6,Pad8,Pad5,Pad0,Pad1,Pad2,Pad3,Pad7,Pad9,PadDivide,PadEnter", "Key1,Key3,Key5,Key2,Key0,Key4,Key6,Key7,Key8,Key9,Minus,Equals", "G,H,Y,B,Space,E,R,W,U,O,N,P" };
		for (int i = 1; i < 8; i++)
		{
			profiles[i] = config.Bind("Keyboard", "Player" + (i + 1), array[Math.Min(i, 4)], "Perfil de teclado anterior; se conserva para migrar.");
			nativeKeyboard[i] = config.Bind("KeyboardNative", "Player" + (i + 1), "", "Asignaciones nativas de teclado y ratón.");
			nativeController[i] = config.Bind("ControllerNative", "Player" + (i + 1), "", "Asignaciones nativas del mando por plaza.");
			keyboardRevision[i] = config.Bind("KeyboardNativeSchema", "Player" + (i + 1), 0, "Versión de las acciones configurables.");
			controllerRevision[i] = config.Bind("ControllerNativeSchema", "Player" + (i + 1), 0, "Versión de las acciones configurables.");
		}
		if (profiles[1].Value == "J,L,I,K,O,U,P,Y,H,N,M,RightBracket")
		{
			profiles[1].Value = "G,H,Y,B,Space,E,R,W,U,O,N,P";
		}
	}

	internal static PlayerAction[] Actions(HeroActions a)
	{
		return new PlayerAction[18]
		{
			a.Left, a.Right, a.Up, a.Down, a.Jump, a.Attack, a.Dash, a.Cast, a.QuickCast, a.SuperDash,
			a.DreamNail, a.PaneRight, a.OpenInventory, a.OpenInventoryTools, a.OpenInventoryMap, a.OpenInventoryJournal, a.OpenInventoryQuests, a.PaneLeft
		};
	}

	internal static string Hint(PlayerAction action, bool controller)
	{
		return Hint(action, controller, controller ? PromptDevice(action) : null);
	}

	internal static InputDevice PromptDevice(PlayerAction action)
	{
		InputDevice device = action.Owner.Device;
		if (device == null || device == InputDevice.Null)
		{
			return action.ActiveDevice;
		}
		return device;
	}

	internal static string Hint(PlayerAction action, InputDevice device)
	{
		return Hint(action, device != InputDevice.Null, device);
	}

	private static string Hint(PlayerAction action, bool controller, InputDevice? device)
	{
		BindingSource bindingSource = null;
		foreach (BindingSource unfilteredBinding in action.UnfilteredBindings)
		{
			if ((object)bindingSource == null)
			{
				bindingSource = unfilteredBinding;
			}
			bool num;
			if (!controller)
			{
				if (unfilteredBinding is KeyBindingSource)
				{
					goto IL_0040;
				}
				num = unfilteredBinding is MouseBindingSource;
			}
			else
			{
				num = unfilteredBinding is DeviceBindingSource;
			}
			if (!num)
			{
				continue;
			}
			goto IL_0040;
			IL_0040:
			return Display(unfilteredBinding, device);
		}
		if (!(bindingSource == null))
		{
			return Display(bindingSource, device);
		}
		return "—";
	}

	internal static bool Pressed(PlayerAction action, InputDevice device)
	{
		ReadOnlyCollection<BindingSource> unfilteredBindings = action.UnfilteredBindings;
		for (int i = 0; i < unfilteredBindings.Count; i++)
		{
			BindingSource bindingSource = unfilteredBindings[i];
			if ((!(bindingSource is DeviceBindingSource) || device != InputDevice.Null) && bindingSource.GetState(device))
			{
				return true;
			}
		}
		return false;
	}

	internal string Binding(int index)
	{
		return profiles[index].Value;
	}

	internal Key[] Parse(int index)
	{
		string[] array = profiles[index].Value.Split(',');
		if (array.Length != 12)
		{
			throw new InvalidOperationException("El perfil anterior debe contener 12 teclas.");
		}
		Key[] array2 = new Key[12];
		for (int i = 0; i < 12; i++)
		{
			if (!Enum.TryParse<Key>(array[i].Trim(), ignoreCase: true, out array2[i]) || array2[i] == Key.None || Reserved(array2[i]))
			{
				throw new InvalidOperationException("Tecla inválida: " + array[i]);
			}
		}
		return array2;
	}

	internal static bool Overlaps(Key a, Key b)
	{
		if (a == b)
		{
			return true;
		}
		if (!Family(Key.Control, Key.LeftControl, Key.RightControl) && !Family(Key.Shift, Key.LeftShift, Key.RightShift) && !Family(Key.Alt, Key.LeftAlt, Key.RightAlt))
		{
			return Family(Key.Command, Key.LeftCommand, Key.RightCommand);
		}
		return true;
		bool Family(Key generic, Key left, Key right)
		{
			if (a != generic || (b != left && b != right))
			{
				if (b == generic)
				{
					if (a != left)
					{
						return a == right;
					}
					return true;
				}
				return false;
			}
			return true;
		}
	}

	internal static bool Overlaps(BindingSource a, BindingSource b)
	{
		if (a is KeyBindingSource keyBindingSource && b is KeyBindingSource keyBindingSource2)
		{
			if (!Subset(keyBindingSource.Control, keyBindingSource2.Control))
			{
				return Subset(keyBindingSource2.Control, keyBindingSource.Control);
			}
			return true;
		}
		if (a is MouseBindingSource mouseBindingSource && b is MouseBindingSource mouseBindingSource2)
		{
			return mouseBindingSource.Control == mouseBindingSource2.Control;
		}
		if (a is DeviceBindingSource deviceBindingSource && b is DeviceBindingSource deviceBindingSource2)
		{
			return deviceBindingSource.Control == deviceBindingSource2.Control;
		}
		return false;
		static bool Subset(KeyCombo x, KeyCombo y)
		{
			if (x.IncludeCount == 0)
			{
				return false;
			}
			for (int i = 0; i < x.IncludeCount; i++)
			{
				bool flag = false;
				for (int j = 0; j < y.IncludeCount; j++)
				{
					if (Overlaps(x.GetInclude(i), y.GetInclude(j)))
					{
						flag = true;
						break;
					}
				}
				if (!flag)
				{
					return false;
				}
			}
			return true;
		}
	}

	internal static Key NativeKey(KeyCode code)
	{
		string text = code.ToString();
		if (text.StartsWith("Alpha", StringComparison.Ordinal))
		{
			text = "Key" + text.Substring(5);
		}
		if (text.StartsWith("Keypad", StringComparison.Ordinal))
		{
			text = "Pad" + text.Substring(6);
		}
		if (!Enum.TryParse<Key>(text, out var result))
		{
			return Key.None;
		}
		return result;
	}

	private bool Reserved(Key key)
	{
		if (key != Key.Escape && key != NativeKey(session.Settings.MenuKey.Value.MainKey))
		{
			return key == NativeKey(session.Settings.RescueKey.Value);
		}
		return true;
	}

	private void ValidateBinding(int index, HeroActions draft, PlayerAction action, BindingSource candidate, bool controller)
	{
		if (controller && !(candidate is DeviceBindingSource))
		{
			throw new InvalidOperationException("El perfil de mando debe usar controles del mando.");
		}
		if (!controller && !(candidate is KeyBindingSource) && !(candidate is MouseBindingSource))
		{
			throw new InvalidOperationException("El perfil de teclado debe usar teclado o ratón.");
		}
		if (candidate is KeyBindingSource { Control: var control } keyBindingSource)
		{
			if (control.IncludeCount == 0)
			{
				throw new InvalidOperationException("La combinación está vacía.");
			}
			for (int i = 0; i < keyBindingSource.Control.IncludeCount; i++)
			{
				if (keyBindingSource.Control.GetInclude(i) == Key.None || Reserved(keyBindingSource.Control.GetInclude(i)))
				{
					throw new InvalidOperationException("Tecla reservada para el menú o el rescate de P1.");
				}
			}
		}
		PlayerAction[] array = Actions(draft);
		foreach (PlayerAction playerAction in array)
		{
			if (playerAction == action || SharedTabButton(draft, action, playerAction))
			{
				continue;
			}
			foreach (BindingSource unfilteredBinding in playerAction.UnfilteredBindings)
			{
				if (Overlaps(candidate, unfilteredBinding))
				{
					throw new InvalidOperationException("También está asignado a " + Labels[Array.IndexOf(Actions(draft), playerAction)] + ". Cambia esa acción primero.");
				}
			}
		}
		if (controller || SharedKeyboard.Value)
		{
			return;
		}
		if (!session.Bound && session.Lobby != null)
		{
			foreach (var item in session.Lobby.Inputs())
			{
				if (item.Index == index || (item.Index > 0 && session.Lobby.Get(item.Index).Device != InputDevice.Null))
				{
					continue;
				}
				foreach (PlayerAction action2 in item.Actions.Actions)
				{
					foreach (BindingSource unfilteredBinding2 in action2.UnfilteredBindings)
					{
						if (Overlaps(candidate, unfilteredBinding2))
						{
							throw new InvalidOperationException("Ese control lo utiliza " + session.Settings.Name(item.Index) + ".");
						}
					}
				}
			}
		}
		PlayerSlot[] slots = session.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (!playerSlot.Requested || playerSlot.Index == index || (playerSlot.Index != 0 && playerSlot.Device != InputDevice.Null))
			{
				continue;
			}
			foreach (PlayerAction action3 in playerSlot.Actions.Actions)
			{
				foreach (BindingSource unfilteredBinding3 in action3.UnfilteredBindings)
				{
					if (Overlaps(candidate, unfilteredBinding3))
					{
						throw new InvalidOperationException("Ese control lo utiliza " + session.Settings.Name(playerSlot.Index) + ".");
					}
				}
			}
		}
	}

	internal string? CheckCandidate(int index, HeroActions draft, PlayerAction action, BindingSource candidate, bool controller)
	{
		try
		{
			ValidateBinding(index, draft, action, candidate, controller);
			return null;
		}
		catch (InvalidOperationException ex)
		{
			return ex.Message;
		}
	}

	internal void Validate(int index, HeroActions draft, bool controller)
	{
		PlayerAction[] array = Actions(draft);
		for (int i = 0; i < array.Length; i++)
		{
			if (i < 9 && array[i].UnfilteredBindings.Count == 0)
			{
				throw new InvalidOperationException("Asigna un control a " + Labels[i] + ".");
			}
			foreach (BindingSource unfilteredBinding in array[i].UnfilteredBindings)
			{
				ValidateBinding(index, draft, array[i], unfilteredBinding, controller);
			}
		}
	}

	private static void Sanitize(HeroActions a, bool controller)
	{
		PlayerAction[] source = Actions(a);
		foreach (PlayerAction action in a.Actions)
		{
			if (!source.Contains(action))
			{
				action.ClearBindings();
				continue;
			}
			for (int num = action.UnfilteredBindings.Count - 1; num >= 0; num--)
			{
				BindingSource bindingSource = action.UnfilteredBindings[num];
				bool flag;
				if (controller)
				{
					flag = !(bindingSource is DeviceBindingSource);
				}
				else
				{
					bool flag2 = ((bindingSource is KeyBindingSource || bindingSource is MouseBindingSource) ? true : false);
					flag = !flag2;
				}
				if (flag)
				{
					action.RemoveBinding(bindingSource);
				}
			}
		}
	}

	internal HeroActions Draft(int index, bool controller, InputDevice? device = null, bool defaults = false)
	{
		if (index < 1 || index > 7)
		{
			throw new ArgumentOutOfRangeException("index");
		}
		HeroActions heroActions = new HeroActions
		{
			Device = (controller ? (device ?? InputDevice.Null) : InputDevice.Null),
			Enabled = false
		};
		try
		{
			string value = (controller ? nativeController[index] : nativeKeyboard[index]).Value;
			if (!defaults && value.Length > 0)
			{
				heroActions.Load(value);
			}
			else if (controller)
			{
				ControllerDefaults(heroActions);
			}
			else
			{
				string[] array = new string[4] { "G,H,Y,B,Space,E,R,W,U,O,N,P", "G,H,Y,B,Space,E,R,W,U,O,N,P", "Pad4,Pad6,Pad8,Pad5,Pad0,Pad1,Pad2,Pad3,Pad7,Pad9,PadDivide,PadEnter", "Key1,Key3,Key5,Key2,Key0,Key4,Key6,Key7,Key8,Key9,Minus,Equals" };
				Key[] array2 = (defaults ? (from k in array[Math.Min(index, 3)].Split(',')
					select (Key)Enum.Parse(typeof(Key), k)).ToArray() : Parse(index));
				PlayerAction[] array3 = Actions(heroActions);
				for (int num = 0; num < array2.Length; num++)
				{
					array3[num].AddDefaultBinding(array2[num]);
				}
			}
			Sanitize(heroActions, controller);
			if ((defaults || value.Length == 0 || (controller ? controllerRevision[index] : keyboardRevision[index]).Value < 2) && heroActions.OpenInventory.UnfilteredBindings.Count == 0)
			{
				BindingSource bindingSource = (controller ? ((BindingSource)new DeviceBindingSource(InputControlType.Back)) : ((BindingSource)new KeyBindingSource(index switch
				{
					3 => Key.Backspace, 
					2 => Key.PadMultiply, 
					_ => Key.L, 
				})));
				if (CheckCandidate(index, heroActions, heroActions.OpenInventory, bindingSource, controller) == null)
				{
					heroActions.OpenInventory.AddBinding(bindingSource);
				}
			}
			if (controller)
			{
				AliasBackButton(heroActions);
			}
			MirrorQuickMap(heroActions);
			MirrorTabRight(heroActions);
			heroActions.ClearInputState();
			return heroActions;
		}
		catch
		{
			heroActions.Destroy();
			throw;
		}
	}

	// Vanilla puts the quick map on the same button as "pane left" (LB on a pad). Extra players had no
	// QuickMap binding at all (Sanitize strips actions outside Actions()), so LB did nothing for them.
	// The Back/Select button has a different name per controller backend (XInput: View, native Xbox
	// 360: Back, PlayStation: Share, Switch: Minus). Bind whichever siblings the player isn't using
	// elsewhere so "Back opens the inventory" works on any pad.
	private static readonly InputControlType[] BackControls = new InputControlType[5]
	{
		InputControlType.Back,
		InputControlType.View,
		InputControlType.Select,
		InputControlType.Share,
		InputControlType.Minus
	};

	internal static void AliasBackButton(HeroActions a)
	{
		PlayerAction[] all = Actions(a);
		foreach (PlayerAction action in all)
		{
			if (!action.UnfilteredBindings.Any((BindingSource b) => b is DeviceBindingSource d && BackControls.Contains(d.Control)))
			{
				continue;
			}
			foreach (InputControlType type in BackControls)
			{
				if (!all.Any((PlayerAction other) => other.UnfilteredBindings.Any((BindingSource b) => b is DeviceBindingSource d && d.Control == type)))
				{
					action.AddBinding(new DeviceBindingSource(type));
				}
			}
		}
	}

	// Like vanilla, the skill/tool button (RB) is also "next tab" in menus. It may share a binding with
	// PaneRight; rescue ignores the shared binding (see RescueHeld) so using a tool never starts a rescue.
	internal static bool SharedTabButton(HeroActions a, PlayerAction x, PlayerAction y)
	{
		if (x != a.PaneRight || y != a.QuickCast)
		{
			if (x == a.QuickCast)
			{
				return y == a.PaneRight;
			}
			return false;
		}
		return true;
	}

	internal static void MirrorTabRight(HeroActions a)
	{
		foreach (BindingSource binding in a.QuickCast.UnfilteredBindings.ToArray())
		{
			if (a.PaneRight.UnfilteredBindings.Any((BindingSource b) => Overlaps(b, binding)))
			{
				continue;
			}
			BindingSource? copy = binding switch
			{
				DeviceBindingSource d => new DeviceBindingSource(d.Control),
				KeyBindingSource k => new KeyBindingSource(k.Control),
				MouseBindingSource m => new MouseBindingSource(m.Control),
				_ => null,
			};
			if (copy != null)
			{
				a.PaneRight.AddBinding(copy);
			}
		}
	}

	private static List<BindingSource> RescueBindings(HeroActions a)
	{
		return a.PaneRight.UnfilteredBindings.Where((BindingSource b) => !a.QuickCast.UnfilteredBindings.Any((BindingSource q) => Overlaps(b, q))).ToList();
	}

	internal static bool RescueHeld(HeroActions a, InputDevice device)
	{
		List<BindingSource> list = RescueBindings(a);
		if (list.Count == 0)
		{
			if (device != InputDevice.Null && device.IsAttached)
			{
				return device.GetControl(InputControlType.RightStickButton).IsPressed;
			}
			return false;
		}
		return list.Any((BindingSource b) => (!(b is DeviceBindingSource) || device != InputDevice.Null) && b.GetState(device));
	}

	internal static string RescueHint(HeroActions a, InputDevice device)
	{
		bool controller = device != InputDevice.Null;
		BindingSource? binding = RescueBindings(a).FirstOrDefault((BindingSource b) => controller == b is DeviceBindingSource);
		if (binding is DeviceBindingSource d)
		{
			return ControllerLabels.Name(d.Control, device.DeviceStyle);
		}
		if (binding != null)
		{
			return binding.Name;
		}
		if (controller)
		{
			return ControllerLabels.Name(InputControlType.RightStickButton, device.DeviceStyle);
		}
		return Hint(a.PaneRight, device);
	}

	internal static void MirrorQuickMap(HeroActions a)
	{
		a.QuickMap.ClearBindings();
		foreach (BindingSource binding in a.PaneLeft.UnfilteredBindings.ToArray())
		{
			BindingSource? copy = binding switch
			{
				DeviceBindingSource d => new DeviceBindingSource(d.Control),
				KeyBindingSource k => new KeyBindingSource(k.Control),
				MouseBindingSource m => new MouseBindingSource(m.Control),
				_ => null,
			};
			if (copy != null)
			{
				a.QuickMap.AddBinding(copy);
			}
		}
	}

	internal HeroActions ForJoin(int index, bool controller, InputDevice? device = null)
	{
		HeroActions heroActions;
		try
		{
			heroActions = Draft(index, controller, device);
		}
		catch (Exception ex) when ((ex is ArgumentException || ex is InvalidOperationException || ex is FormatException || ex is OverflowException) ? true : false)
		{
			heroActions = Draft(index, controller, device, defaults: true);
			session.ReportFlow("join", "saved bindings could not be read; loaded defaults", index + 1);
		}
		try
		{
			Validate(index, heroActions, controller);
		}
		catch (InvalidOperationException ex2)
		{
			session.ReportFlow("join", "binding warning: " + ex2.Message, index + 1);
		}
		return heroActions;
	}

	internal HeroActions Keyboard(int index)
	{
		return ForJoin(index, controller: false);
	}

	internal HeroActions Controller(int index, InputDevice device)
	{
		PlayerSlot[] slots = session.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if ((playerSlot.Requested || playerSlot.ExitPending) && playerSlot.Device == device)
			{
				throw new InvalidOperationException("Este mando ya tiene jugador.");
			}
		}
		if ((session.Bound ? session.Primary.Actions : session.Lobby?.PrimaryActions)?.Device != device)
		{
			PartyLobby lobby = session.Lobby;
			if (lobby == null || !lobby.Reserved(device, index))
			{
				return ForJoin(index, controller: true, device);
			}
		}
		throw new InvalidOperationException("Este mando está fijado a P1.");
	}

	private static void ControllerDefaults(HeroActions a)
	{
		a.Left.AddDefaultBinding(InputControlType.LeftStickLeft);
		a.Left.AddDefaultBinding(InputControlType.DPadLeft);
		a.Right.AddDefaultBinding(InputControlType.LeftStickRight);
		a.Right.AddDefaultBinding(InputControlType.DPadRight);
		a.Up.AddDefaultBinding(InputControlType.LeftStickUp);
		a.Up.AddDefaultBinding(InputControlType.DPadUp);
		a.Down.AddDefaultBinding(InputControlType.LeftStickDown);
		a.Down.AddDefaultBinding(InputControlType.DPadDown);
		a.Jump.AddDefaultBinding(InputControlType.Action1);
		a.Attack.AddDefaultBinding(InputControlType.Action3);
		a.Dash.AddDefaultBinding(InputControlType.RightTrigger);
		a.Cast.AddDefaultBinding(InputControlType.Action2);
		a.QuickCast.AddDefaultBinding(InputControlType.RightBumper);
		a.SuperDash.AddDefaultBinding(InputControlType.LeftTrigger);
		a.DreamNail.AddDefaultBinding(InputControlType.Action4);
		a.PaneRight.AddDefaultBinding(InputControlType.RightStickButton);
		a.OpenInventory.AddDefaultBinding(InputControlType.Back);
		a.PaneLeft.AddDefaultBinding(InputControlType.LeftBumper);
	}

	internal void Apply(int index, HeroActions draft, bool controller)
	{
		if (!session.PanelOpen)
		{
			throw new InvalidOperationException("Abre F8 para aplicar los controles.");
		}
		Validate(index, draft, controller);
		MirrorQuickMap(draft);
		MirrorTabRight(draft);
		string text = draft.Save();
		PlayerSlot playerSlot = session.Slots[index];
		bool flag = playerSlot.Requested && (controller ? (playerSlot.Device != InputDevice.Null) : (playerSlot.Device == InputDevice.Null));
		string text2 = (flag ? playerSlot.Actions.Save() : null);
		try
		{
			if (flag)
			{
				playerSlot.Actions.Load(text);
				playerSlot.Actions.ClearInputState();
				Array.Clear(playerSlot.Queue, 0, playerSlot.Queue.Length);
				playerSlot.ForceDreamRepress = true;
			}
			session.Lobby?.Edited(index, text, controller);
			(controller ? nativeController[index] : nativeKeyboard[index]).Value = text;
			(controller ? controllerRevision[index] : keyboardRevision[index]).Value = 2;
			if (session.FlushConfig())
			{
				session.Status = "Controles de " + session.Settings.Name(index) + " guardados.";
			}
		}
		catch
		{
			if (text2 != null)
			{
				playerSlot.Actions.Load(text2);
			}
			throw;
		}
	}

	internal void FillFree(int index, HeroActions draft)
	{
		List<Key> used = new List<Key>();
		if (!session.Bound && session.Lobby != null)
		{
			foreach (var item in session.Lobby.Inputs())
			{
				if (item.Index == index || (item.Index != 0 && session.Lobby.Get(item.Index).Device != InputDevice.Null))
				{
					continue;
				}
				foreach (PlayerAction action in item.Actions.Actions)
				{
					foreach (BindingSource unfilteredBinding in action.UnfilteredBindings)
					{
						if (unfilteredBinding is KeyBindingSource keyBindingSource)
						{
							for (int i = 0; i < keyBindingSource.Control.IncludeCount; i++)
							{
								used.Add(keyBindingSource.Control.GetInclude(i));
							}
						}
					}
				}
			}
		}
		PlayerSlot[] slots = session.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (!playerSlot.Requested || playerSlot.Index == index || (playerSlot.Index != 0 && playerSlot.Device != InputDevice.Null))
			{
				continue;
			}
			foreach (PlayerAction action2 in playerSlot.Actions.Actions)
			{
				foreach (BindingSource unfilteredBinding2 in action2.UnfilteredBindings)
				{
					if (unfilteredBinding2 is KeyBindingSource keyBindingSource2)
					{
						for (int k = 0; k < keyBindingSource2.Control.IncludeCount; k++)
						{
							used.Add(keyBindingSource2.Control.GetInclude(k));
						}
					}
				}
			}
		}
		Key[] array = (from value in "G,H,Y,B,Space,E,R,W,U,O,N,P,L,K,Semicolon,Comma,Period,LeftShift".Split(',')
			select (Key)Enum.Parse(typeof(Key), value)).ToArray();
		for (int num = 0; num < array.Length; num++)
		{
			Key key = array[num];
			if (!Free(key))
			{
				key = Key.None;
				foreach (Key value in Enum.GetValues(typeof(Key)))
				{
					string text = value.ToString();
					if (((text.Length == 1 && char.IsLetter(text[0])) || text.StartsWith("Key", StringComparison.Ordinal) || text.StartsWith("Pad", StringComparison.Ordinal) || (text.StartsWith("F", StringComparison.Ordinal) && text.Length <= 3 && text.Length > 1 && char.IsDigit(text[1])) || value == Key.Space || value == Key.Comma || value == Key.Period || value == Key.Semicolon || value == Key.Slash || value == Key.Minus || value == Key.Equals) && Free(value))
					{
						key = value;
						break;
					}
				}
			}
			if (key == Key.None)
			{
				throw new InvalidOperationException("No quedan teclas libres para todas las acciones. Usa un mando o el modo de teclas compartidas.");
			}
			array[num] = key;
			used.Add(key);
		}
		PlayerAction[] array2 = Actions(draft);
		for (int num2 = 0; num2 < array2.Length; num2++)
		{
			array2[num2].ClearBindings();
			array2[num2].AddBinding(new KeyBindingSource(array[num2]));
		}
		bool Free(Key key3)
		{
			if (key3 == Key.None || Reserved(key3))
			{
				return false;
			}
			foreach (Key item2 in used)
			{
				if (Overlaps(key3, item2))
				{
					return false;
				}
			}
			return true;
		}
	}

	internal void SuggestFree(int index)
	{
		using ActionOwner actionOwner = new ActionOwner(Draft(index, controller: false));
		FillFree(index, actionOwner.Value);
		Apply(index, actionOwner.Value, controller: false);
	}

	internal static string Display(BindingSource binding)
	{
		return Display(binding, null);
	}

	internal static string Display(BindingSource binding, InputDevice? device)
	{
		if (binding is MouseBindingSource { Control: var control } mouseBindingSource)
		{
			return control switch
			{
				Mouse.LeftButton => "Ratón izq.", 
				Mouse.RightButton => "Ratón der.", 
				Mouse.MiddleButton => "Ratón central", 
				Mouse.Button4 => "Ratón 4", 
				Mouse.Button5 => "Ratón 5", 
				_ => mouseBindingSource.Control.ToString(), 
			};
		}
		if (binding is DeviceBindingSource { Control: var control2 })
		{
			return ControllerLabels.Name(control2, device?.DeviceStyle ?? InputDeviceStyle.Unknown);
		}
		if (binding is KeyBindingSource { Control: var control3 })
		{
			return control3.ToString().Replace("LeftShift", "Mayús izq.").Replace("RightShift", "Mayús der.")
				.Replace("LeftControl", "Ctrl izq.")
				.Replace("RightControl", "Ctrl der.")
				.Replace("Space", "Espacio")
				.Replace("PadPlus", "Num +")
				.Replace("PadMinus", "Num −")
				.Replace("PadMultiply", "Num ×")
				.Replace("PadDivide", "Num /")
				.Replace("PadEnter", "Intro num.")
				.Replace("PadPeriod", "Num .")
				.Replace("Keypad", "Num ")
				.Replace("Pad", "Num ")
				.Replace("Key0", "0")
				.Replace("Key1", "1")
				.Replace("Key2", "2")
				.Replace("Key3", "3")
				.Replace("Key4", "4")
				.Replace("Key5", "5")
				.Replace("Key6", "6")
				.Replace("Key7", "7")
				.Replace("Key8", "8")
				.Replace("Key9", "9");
		}
		return binding.Name;
	}
}
