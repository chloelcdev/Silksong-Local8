using System;
using System.Reflection;

namespace Local8.Silksong.Native;

internal sealed class ToolRuntime
{
	private ToolItem[]? bound;

	private bool attackChanged;

	private bool equipsChanged;

	private bool cursed;

	private string? previous;

	private ToolItem? custom;

	private ToolItem? last;

	private int amount;

	private int active;

	private ControlReminder.ConfigBase? reminder;

	private static readonly FieldAccess.InstanceField<ToolItemManager, ToolItem[]> Bound = FieldAccess.Instance<ToolItemManager, ToolItem[]>("boundAttackTools");

	private static readonly FieldAccess.InstanceField<ToolItemManager, bool> Attack = FieldAccess.Instance<ToolItemManager, bool>("queueAttackToolsChanged");

	private static readonly FieldAccess.InstanceField<ToolItemManager, bool> Equips = FieldAccess.Instance<ToolItemManager, bool>("queueEquipsChanged");

	private static readonly FieldAccess.InstanceField<ToolItemManager, string> Previous = FieldAccess.Instance<ToolItemManager, string>("previousEquippedCrest");

	private static readonly FieldAccess.InstanceField<ToolItemManager, ToolItem> Custom = FieldAccess.Instance<ToolItemManager, ToolItem>("customToolOverride");

	private static readonly FieldAccess.InstanceField<ToolItemManager, ToolItem> Last = FieldAccess.Instance<ToolItemManager, ToolItem>("lastEquippedAttackTool");

	private static readonly FieldAccess.InstanceField<ToolItemManager, int> Amount = FieldAccess.Instance<ToolItemManager, int>("customToolAmount");

	private static readonly FieldAccess.InstanceField<ToolItemManager, ControlReminder.ConfigBase> Reminder = FieldAccess.Instance<ToolItemManager, ControlReminder.ConfigBase>("queuedReminder");

	private static readonly FieldAccess.StaticField<bool> Cursed = FieldAccess.Static<bool>(typeof(ToolItemManager), "<IsCursed>k__BackingField");

	private static readonly FieldAccess.StaticField<int> Active = FieldAccess.Static<int>(typeof(ToolItemManager), "_activeState");

	private static readonly Action Invalidate = (Action)Delegate.CreateDelegate(typeof(Action), typeof(ToolItemManager).GetMethod("ClearToolCache", BindingFlags.Static | BindingFlags.NonPublic));

	internal void Capture(ToolItemManager m)
	{
		bound = Bound.Get(m);
		attackChanged = Attack.Get(m);
		equipsChanged = Equips.Get(m);
		previous = Previous.Get(m);
		custom = Custom.Get(m);
		last = Last.Get(m);
		amount = Amount.Get(m);
		reminder = Reminder.Get(m);
		cursed = Cursed.Get();
		active = Active.Get();
	}

	internal void Apply(ToolItemManager m)
	{
		Bound.Set(m, bound);
		Attack.Set(m, attackChanged);
		Equips.Set(m, equipsChanged);
		Previous.Set(m, previous);
		Custom.Set(m, custom);
		Last.Set(m, last);
		Amount.Set(m, amount);
		Reminder.Set(m, reminder);
		Cursed.Set(cursed);
		Active.Set(active);
		Invalidate();
		ToolItemManager.IncrementVersion();
	}

	internal void Seed(ToolItemManager m)
	{
		Capture(m);
		bound = null;
		attackChanged = (equipsChanged = false);
		previous = null;
		custom = (last = null);
		amount = 0;
		reminder = null;
	}

	internal void SetCursed(bool value)
	{
		cursed = value;
	}

	internal static void SetNativeCursed(bool value)
	{
		Cursed.Set(value);
	}

	internal static void MarkEquipmentChanged(ToolItemManager m)
	{
		Attack.Set(m, value: true);
		Equips.Set(m, value: true);
		Invalidate();
		ToolItemManager.IncrementVersion();
	}
}
