using System;
using System.Collections.Generic;

namespace Local8.Silksong.Native;

internal sealed class PartyStoryEquipment
{
	internal sealed class Entry
	{
		internal PlayerData Data;

		internal string Crest = "";

		internal string Previous = "";

		internal string Owned = "";

		internal bool Temporary;

		internal ToolCrestsData? SlabCrests;

		internal FloatingCrestSlotsData? SlabExtras;
	}

	internal sealed class Change
	{
		internal PlayerSlot Player;

		internal PlayerData Data;

		internal string Before = "";

		internal Entry?[]? Candidates;

		internal bool Temporary;

		internal bool RemoveTools;
	}

	private sealed class NativeBackend : StoryEquipmentBackend
	{
		internal override void Apply(PlayerSlot p, string crest, bool temporary, bool removeTools)
		{
			ToolCrest toolCrest = (string.IsNullOrEmpty(crest) ? null : CrestVersions.Latest(ToolItemManager.GetCrestByName(crest)));
			if (!toolCrest && !EquipmentRestrictions.Forced(crest))
			{
				foreach (ToolCrest allCrest in ToolItemManager.GetAllCrests())
				{
					if ((bool)allCrest && allCrest.IsUnlocked && allCrest.IsVisible && !EquipmentRestrictions.Forced(allCrest.name))
					{
						toolCrest = allCrest;
						break;
					}
				}
			}
			if (!toolCrest)
			{
				throw new InvalidOperationException("Blasón de historia no disponible: " + crest);
			}
			ToolItemManager.AutoEquip(toolCrest, temporary, removeTools);
			p.Hero.CharmUpdate();
		}
	}

	private readonly LocalSession s;

	private readonly StoryEquipmentBackend backend;

	private readonly Action<PlayerSlot> checkpoint;

	private readonly Action<PlayerSlot> restore;

	private readonly Entry?[] entries = new Entry[8];

	private bool busy;

	private bool releasing;

	private string forced = "";

	private bool temporary;

	private bool removeTools;

	internal string LastError = "";

	internal PartyStoryEquipment(LocalSession session)
		: this(session, new NativeBackend(), session.Save, (PlayerSlot p) =>
		{
			session.Profiles.RestoreDeferred(p);
		})
	{
	}

	internal PartyStoryEquipment(LocalSession session, StoryEquipmentBackend backend, Action<PlayerSlot> checkpoint, Action<PlayerSlot> restore)
	{
		s = session;
		this.backend = backend;
		this.checkpoint = checkpoint;
		this.restore = restore;
	}

	private static Entry Capture(PlayerSlot p, bool slab = false)
	{
		PlayerData data = p.Data;
		string text = ((!EquipmentRestrictions.Forced(data.CurrentCrestID)) ? data.CurrentCrestID : (p.DeferredProfile?.Crest ?? data.PreviousCrestID));
		if (EquipmentRestrictions.Forced(text))
		{
			text = "";
		}
		Entry entry = new Entry
		{
			Data = data,
			Crest = (text ?? ""),
			Previous = (data.PreviousCrestID ?? ""),
			Temporary = (!EquipmentRestrictions.Forced(data.CurrentCrestID) && data.IsCurrentCrestTemp)
		};
		if (slab && p.Index != 0 && !EquipmentRestrictions.Forced(data.CurrentCrestID))
		{
			PlayerData playerData = PlayerDataPartition.Create(data);
			entry.SlabCrests = playerData.ToolEquips;
			entry.SlabExtras = playerData.ExtraToolEquips;
		}
		return entry;
	}

	internal Change? Before(PlayerSlot p, string requested, bool markTemp, bool remove)
	{
		if (busy || p.Data == null)
		{
			return null;
		}
		Change change = new Change
		{
			Player = p,
			Data = p.Data,
			Before = (p.Data.CurrentCrestID ?? ""),
			Temporary = markTemp,
			RemoveTools = remove
		};
		if (EquipmentRestrictions.Forced(requested))
		{
			change.Candidates = new Entry[8];
			PlayerSlot[] slots = s.Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				if (playerSlot.Requested && playerSlot.Data != null)
				{
					change.Candidates[playerSlot.Index] = Capture(playerSlot, requested == "Cloakless");
					checkpoint(playerSlot);
				}
			}
		}
		return change;
	}

	internal void Completed(Change? change)
	{
		if (change != null && !busy && change.Player.Requested && change.Player.Data == change.Data)
		{
			string crest = change.Data.CurrentCrestID ?? "";
			if (EquipmentRestrictions.Forced(crest))
			{
				Force(crest, change.Temporary, change.RemoveTools, change.Candidates, change.Player);
			}
			else if (forced.Length > 0 && change.Before == forced)
			{
				Release();
			}
		}
	}

	private void Force(string crest, bool markTemp, bool remove, Entry?[]? candidates, PlayerSlot? native)
	{
		if (busy)
		{
			return;
		}
		busy = true;
		forced = crest;
		temporary = markTemp;
		removeTools = remove;
		releasing = false;
		try
		{
			PlayerSlot[] slots = s.Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				if (!playerSlot.Requested || playerSlot.Data == null)
				{
					continue;
				}
				Entry entry = entries[playerSlot.Index];
				if (entry == null || entry.Data != playerSlot.Data)
				{
					Entry?[] array = entries;
					int index = playerSlot.Index;
					Entry? obj = ((candidates != null) ? candidates[playerSlot.Index] : null) ?? Capture(playerSlot, crest == "Cloakless");
					entry = obj;
					array[index] = obj;
				}
				entry.Owned = crest;
				if (playerSlot != native)
				{
					try
					{
						Apply(playerSlot, crest, markTemp, remove);
					}
					catch (Exception ex)
					{
						LastError = "P" + (playerSlot.Index + 1) + ": " + ex.GetBaseException().Message;
					}
				}
			}
			s.Trace?.Record("story-equipment", "campaign crest " + crest);
		}
		finally
		{
			busy = false;
		}
	}

	private void Apply(PlayerSlot p, string crest, bool markTemp, bool remove)
	{
		if (p.Ready && !p.Initializing && s.IsCurrent(p))
		{
			using (s.Context.Enter(p))
			{
				backend.Apply(p, crest, markTemp, remove);
				ToolRuntime.SetNativeCursed(p.Data.CurrentCrestID == "Cursed");
				p.Data.IsCurrentCrestTemp = markTemp;
				return;
			}
		}
		p.Tools.SetCursed(crest == "Cursed");
		if (p.Data.CurrentCrestID != crest)
		{
			p.Data.PreviousCrestID = p.Data.CurrentCrestID;
		}
		p.Data.CurrentCrestID = crest;
		p.Data.IsCurrentCrestTemp = markTemp;
	}

	private void Release()
	{
		if (busy)
		{
			return;
		}
		busy = true;
		releasing = true;
		forced = "";
		try
		{
			PlayerSlot[] slots = s.Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				Entry entry = entries[playerSlot.Index];
				if (entry == null)
				{
					continue;
				}
				if (!playerSlot.Requested || entry.Data != playerSlot.Data)
				{
					entries[playerSlot.Index] = null;
					continue;
				}
				try
				{
					if (playerSlot.Data.CurrentCrestID == entry.Owned)
					{
						RestoreSlabSlots(playerSlot.Data, entry);
						Apply(playerSlot, entry.Crest, entry.Temporary, remove: false);
						playerSlot.Data.PreviousCrestID = entry.Previous;
					}
					if (playerSlot.Ready && s.IsCurrent(playerSlot))
					{
						restore(playerSlot);
					}
					entries[playerSlot.Index] = null;
				}
				catch (Exception ex)
				{
					LastError = "P" + (playerSlot.Index + 1) + ": " + ex.GetBaseException().Message;
				}
			}
			releasing = false;
			Entry[] array = entries;
			for (int i = 0; i < array.Length; i++)
			{
				if (array[i] != null)
				{
					releasing = true;
					break;
				}
			}
		}
		finally
		{
			busy = false;
		}
	}

	private static void RestoreSlabSlots(PlayerData data, Entry entry)
	{
		if (entry.SlabCrests == null || entry.SlabExtras == null)
		{
			return;
		}
		foreach (KeyValuePair<string, ToolCrestsData.Data> item in entry.SlabCrests.Enumerate())
		{
			ToolCrestsData.Data data2 = data.ToolEquips.GetData(item.Key);
			if (data2.Slots != null && item.Value.Slots != null)
			{
				for (int i = 0; i < Math.Min(data2.Slots.Count, item.Value.Slots.Count); i++)
				{
					ToolCrestsData.SlotData value = data2.Slots[i];
					value.EquippedTool = item.Value.Slots[i].EquippedTool;
					data2.Slots[i] = value;
				}
				data.ToolEquips.SetData(item.Key, data2);
			}
		}
		foreach (KeyValuePair<string, ToolCrestsData.SlotData> item2 in entry.SlabExtras.Enumerate())
		{
			ToolCrestsData.SlotData data3 = data.ExtraToolEquips.GetData(item2.Key);
			data3.EquippedTool = item2.Value.EquippedTool;
			data.ExtraToolEquips.SetData(item2.Key, data3);
		}
	}

	internal void Tick()
	{
		if (busy || s.Primary.Data == null)
		{
			return;
		}
		string text = s.Primary.Data.CurrentCrestID ?? "";
		if (EquipmentRestrictions.Forced(text))
		{
			if (forced != text)
			{
				Force(text, s.Primary.Data.IsCurrentCrestTemp, remove: true, null, s.Primary);
				return;
			}
			PlayerSlot[] slots = s.Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				if (playerSlot.Index == 0 || !playerSlot.Requested || playerSlot.Data == null || (!(playerSlot.Data.CurrentCrestID != text) && entries[playerSlot.Index] != null && entries[playerSlot.Index].Data == playerSlot.Data))
				{
					continue;
				}
				busy = true;
				try
				{
					Entry entry = entries[playerSlot.Index];
					if (entry == null || entry.Data != playerSlot.Data)
					{
						entry = (entries[playerSlot.Index] = Capture(playerSlot, text == "Cloakless"));
					}
					entry.Owned = text;
					Apply(playerSlot, text, temporary, removeTools);
				}
				catch (Exception ex)
				{
					LastError = ex.GetBaseException().Message;
				}
				finally
				{
					busy = false;
				}
			}
		}
		else if (forced.Length > 0 || releasing)
		{
			Release();
		}
	}

	internal void Started(PlayerSlot p)
	{
		Tick();
		Entry entry = entries[p.Index];
		if (entry != null && entry.Data == p.Data && forced.Length > 0)
		{
			busy = true;
			try
			{
				Apply(p, forced, temporary, removeTools);
				return;
			}
			finally
			{
				busy = false;
			}
		}
		if (!EquipmentRestrictions.ProtectProfile(p.Data))
		{
			restore(p);
		}
	}

	internal void Forget(PlayerSlot p)
	{
		entries[p.Index] = null;
	}

	internal string Baseline(PlayerSlot p)
	{
		Entry entry = entries[p.Index];
		string text;
		if (entry == null || entry.Data != p.Data)
		{
			text = p.Data.PreviousCrestID;
			if (text == null)
			{
				return "";
			}
		}
		else
		{
			text = entry.Crest;
		}
		return text;
	}

	internal void Clear()
	{
		Array.Clear(entries, 0, entries.Length);
		forced = "";
		busy = (releasing = false);
	}

	internal object Snapshot()
	{
		return new
		{
			crest = forced,
			restoring = releasing,
			error = LastError
		};
	}
}
