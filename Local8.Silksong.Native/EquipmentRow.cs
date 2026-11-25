using System;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class EquipmentRow
{
	internal readonly string Id;

	internal readonly string Title;

	internal readonly string Subtitle;

	internal readonly string Description;

	internal readonly EquipmentRowKind Kind;

	internal readonly ToolCrest? Crest;

	internal readonly ToolItem? Tool;

	internal readonly int Index;

	internal readonly bool Locked;

	internal readonly bool Equipped;

	internal readonly ToolItemType? Socket;

	internal bool NativeText
	{
		get
		{
			if ((object)Crest == null)
			{
				return (object)Tool != null;
			}
			return true;
		}
	}

	internal int ToolRemaining { get; private set; } = -1;

	internal int ToolCapacity { get; private set; }

	internal int SilkCost { get; private set; }

	internal Sprite? Artwork { get; private set; }

	internal EquipmentRow(string id, string title, string subtitle, string description, EquipmentRowKind kind, int index = -1, ToolCrest? crest = null, ToolItem? tool = null, bool locked = false, bool equipped = false, ToolItemType? socket = null)
	{
		Id = id;
		Title = title;
		Subtitle = subtitle;
		Description = EquipmentText.Plain(description);
		Kind = kind;
		Index = index;
		Crest = crest;
		Tool = tool;
		Locked = locked;
		Equipped = equipped;
		Socket = socket;
	}

	internal void CapturePresentation(PlayerSlot p)
	{
		Artwork = null;
		ToolRemaining = -1;
		int toolCapacity = (SilkCost = 0);
		ToolCapacity = toolCapacity;
		if ((object)Tool != null && (bool)Tool)
		{
			Artwork = Tool.InventorySpriteModified;
			if (Tool.DisplayAmountText)
			{
				ToolRemaining = Math.Max(0, p.Data.GetToolData(Tool.name).AmountLeft);
				ToolCapacity = Math.Max(0, ToolItemManager.GetToolStorageAmount(Tool));
			}
			SilkCost = Tool.Usage.SilkRequired;
		}
		else if ((object)Crest != null && (bool)Crest)
		{
			Artwork = (Locked ? Crest.CrestSilhouette : Crest.CrestSprite);
		}
	}
}
