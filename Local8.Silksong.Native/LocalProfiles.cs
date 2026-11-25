using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using Newtonsoft.Json;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class LocalProfiles
{
	internal sealed class Record
	{
		public int Schema = 1;

		public string Build = "0.145.0-preview147";

		public int Slot;

		public Guid Identity;

		public string Crest = "";

		public string ForcedCrest = "";

		public int Health;

		public int Blue;

		public int Silk;

		public int QueuedBlue;

		public int? ShellShards;

		public int? StoredShellShards;

		public ToolCrestsData Crests = new ToolCrestsData();

		public FloatingCrestSlotsData Extras = new FloatingCrestSlotsData();

		public ToolItemsData Tools = new ToolItemsData();

		public ToolItemLiquidsData Liquids = new ToolItemLiquidsData();
	}

	internal sealed class Campaign
	{
		internal readonly int SaveId;

		internal readonly string? DirectoryPath;

		internal Campaign(int saveId, string configPath)
		{
			SaveId = saveId;
			DirectoryPath = ((saveId <= 0) ? null : Path.Combine(Path.GetFullPath(configPath), "SilksongLocal8", "Save-" + saveId));
		}

		internal string? PathFor(int index)
		{
			if (DirectoryPath != null)
			{
				return Path.Combine(DirectoryPath, "P" + (index + 1) + ".json");
			}
			return null;
		}
	}

	private readonly LocalSession s;

	private Campaign? campaign;

	internal Campaign? CurrentCampaign => campaign;

	internal bool CampaignSelected
	{
		get
		{
			if (campaign != null && (object)s.Manager != null)
			{
				return campaign.SaveId == s.Manager.profileID;
			}
			return false;
		}
	}

	internal LocalProfiles(LocalSession s)
	{
		this.s = s;
	}

	internal Campaign BeginCampaign()
	{
		if (campaign != null)
		{
			throw new InvalidOperationException("El perfil sigue vinculado a otra sesión; termina su retirada primero.");
		}
		if ((object)s.Manager == null)
		{
			throw new InvalidOperationException("La partida no está preparada para vincular sus perfiles.");
		}
		return campaign = new Campaign(s.Manager.profileID, Paths.ConfigPath);
	}

	internal void EndCampaign(Campaign? expected)
	{
		if (expected != null && campaign == expected)
		{
			campaign = null;
		}
	}

	private string? PathFor(PlayerSlot p)
	{
		return (campaign ?? throw new InvalidOperationException("No hay una partida vinculada para este perfil.")).PathFor(p.Index);
	}

	private static bool Exists(string path)
	{
		if (!File.Exists(path))
		{
			return File.Exists(path + ".bak");
		}
		return true;
	}

	internal void Save(PlayerSlot p)
	{
		if (p.Index == 0 || p.Data == null)
		{
			return;
		}
		string text = PathFor(p);
		if (text == null)
		{
			return;
		}
		bool recovered = false;
		Record record = (Exists(text) ? ReadRecord(text, p, out recovered) : null);
		bool flag = EquipmentRestrictions.ProtectProfile(p.Data);
		Record record2 = p.DeferredProfile;
		string text2 = ((!flag) ? p.Data.CurrentCrestID : (record2?.Crest ?? s.StoryEquipment?.Baseline(p) ?? p.Data.PreviousCrestID));
		if (flag && (string.IsNullOrEmpty(text2) || EquipmentRestrictions.Forced(text2)))
		{
			if (record == null)
			{
				return;
			}
			record2 = record;
			text2 = record2.Crest;
			if (string.IsNullOrEmpty(text2) || EquipmentRestrictions.Forced(text2))
			{
				return;
			}
		}
		Directory.CreateDirectory(Path.GetDirectoryName(text));
		Record record3 = new Record
		{
			Slot = p.Index,
			Identity = p.Identity,
			Crest = p.Data.CurrentCrestID,
			Health = p.Data.health,
			Blue = p.Data.healthBlue,
			Silk = p.Data.silk,
			QueuedBlue = ((s.Context.Current == p) ? s.Manager.QueuedBlueHealth : p.QueuedBlueHealth),
			ShellShards = p.Data.ShellShards,
			StoredShellShards = p.Data.TempShellShardStore,
			Crests = p.Data.ToolEquips,
			Extras = p.Data.ExtraToolEquips,
			Tools = p.Data.Tools,
			Liquids = p.Data.ToolLiquids
		};
		if (flag)
		{
			record3.Crest = text2;
			record3.ForcedCrest = p.Data.CurrentCrestID;
			if (record2 != null)
			{
				record3.Crests = record2.Crests;
				record3.Extras = record2.Extras;
				record3.Tools = record2.Tools;
				record3.Liquids = record2.Liquids;
			}
		}
		s.Memories?.SaveVitals(p, ref record3.Health, ref record3.Silk, ref record3.Blue, ref record3.QueuedBlue);
		PartyMemories memories = s.Memories;
		if (memories != null && memories.SnapshotFor(p, out var state))
		{
			record3.ShellShards = state.ShellShards;
		}
		string text3 = text + ".tmp";
		File.WriteAllText(text3, JsonConvert.SerializeObject(record3, Formatting.None));
		if (File.Exists(text))
		{
			File.Replace(text3, text, recovered ? null : (text + ".bak"));
		}
		else
		{
			File.Move(text3, text);
		}
	}

	internal void Load(PlayerSlot p)
	{
		string text = PathFor(p);
		if (text == null || !Exists(text))
		{
			p.PendingShardPickups = 0;
			return;
		}
		Record record = ReadRecord(text, p);
		PartyShards.Restore(p, record);
		if (EquipmentRestrictions.ProtectProfile(p.Data))
		{
			p.DeferredProfile = record;
			if (ProfileEquipment.ForcedResources(record.ForcedCrest, p.Data.CurrentCrestID))
			{
				using (s.Context.Enter(p))
				{
					ApplyVitals(p, record);
				}
			}
		}
		else
		{
			Apply(p, record, vitals: true);
		}
	}

	internal void RestoreDeferred(PlayerSlot p)
	{
		Record deferredProfile = p.DeferredProfile;
		if (deferredProfile != null && !EquipmentRestrictions.ProtectProfile(p.Data))
		{
			Apply(p, deferredProfile, vitals: false);
			p.DeferredProfile = null;
		}
	}

	private void Apply(PlayerSlot p, Record saved, bool vitals)
	{
		using (s.Context.Enter(p))
		{
			foreach (KeyValuePair<string, ToolCrestsData.Data> item in saved.Crests.Enumerate())
			{
				ToolCrest toolCrest = CrestVersions.Latest(ToolItemManager.GetCrestByName(item.Key));
				if ((bool)toolCrest && toolCrest.IsUnlocked && item.Value.Slots != null)
				{
					string name = toolCrest.name;
					if (ProfileEquipment.RestoreVersion(item.Key, name, saved.Crests))
					{
						ToolCrestsData.Data data = p.Data.ToolEquips.GetData(name);
						ToolItemManager.SetEquippedTools(name, ProfileEquipment.RestoreSlots(toolCrest.Slots, data, item.Value, Valid));
					}
				}
			}
			ProfileEquipment.RestoreExtras(p.Data.ExtraToolEquips, saved.Extras, PlayerEquipment.Extras(), Valid);
			ToolRuntime.MarkEquipmentChanged(s.ToolManager);
			foreach (KeyValuePair<string, ToolItemLiquidsData.Data> item2 in saved.Liquids.Enumerate())
			{
				ToolItemLiquidsData.Data value = item2.Value;
				value.RefillsLeft = Mathf.Clamp(value.RefillsLeft, 0, 100000);
				p.Data.ToolLiquids.SetData(item2.Key, value);
			}
			ToolCrest toolCrest2 = CrestVersions.Latest(ToolItemManager.GetCrestByName(saved.Crest));
			if ((bool)toolCrest2 && toolCrest2.IsUnlocked && toolCrest2.IsVisible)
			{
				ToolItemManager.SetEquippedCrest(toolCrest2.name);
			}
			ToolItemManager.SendEquippedChangedEvent(force: true);
			p.Hero.CharmUpdate();
			foreach (KeyValuePair<string, ToolItemsData.Data> item3 in saved.Tools.Enumerate())
			{
				ToolItem toolByName = ToolItemManager.GetToolByName(item3.Key);
				if ((bool)toolByName && toolByName.IsUnlockedNotHidden)
				{
					ToolItemsData.Data data2 = p.Data.Tools.GetData(item3.Key);
					data2.AmountLeft = Mathf.Clamp(item3.Value.AmountLeft, 0, ToolItemManager.GetToolStorageAmount(toolByName));
					p.Data.Tools.SetData(item3.Key, data2);
				}
			}
			if (vitals)
			{
				ApplyVitals(p, saved);
			}
		}
		static bool Valid(string id, ToolItemType type)
		{
			ToolItem toolByName2 = ToolItemManager.GetToolByName(id);
			if ((bool)toolByName2 && toolByName2.IsUnlockedNotHidden)
			{
				return toolByName2.Type == type;
			}
			return false;
		}
	}

	private void ApplyVitals(PlayerSlot p, Record saved)
	{
		p.Data.health = ProfileEquipment.RestoreHealth(saved.Health, p.Data.CurrentMaxHealth);
		p.Data.healthBlue = Math.Max(0, saved.Blue);
		p.Data.silk = Mathf.Clamp(saved.Silk, 0, p.Data.CurrentSilkMax);
		s.Manager.QueuedBlueHealth = Math.Max(0, saved.QueuedBlue);
		if (s.Manager.QueuedBlueHealth > 0)
		{
			EventRegister.SendEvent(EventRegisterEvents.AddQueuedBlueHealth);
		}
	}

	internal static Record ReadRecord(string path, PlayerSlot p)
	{
		bool recovered;
		return ReadRecord(path, p, out recovered);
	}

	private static Record ReadRecord(string path, PlayerSlot p, out bool recovered)
	{
		recovered = false;
		try
		{
			return Read(path);
		}
		catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException || ex is JsonException) ? true : false)
		{
			if (!File.Exists(path + ".bak"))
			{
				throw new InvalidDataException("No se pudo leer el perfil: " + ex.GetBaseException().Message, ex);
			}
			try
			{
				Record result = Read(path + ".bak");
				recovered = true;
				return result;
			}
			catch (Exception ex2) when ((ex2 is IOException || ex2 is UnauthorizedAccessException || ex2 is JsonException) ? true : false)
			{
				throw new InvalidDataException("El perfil y su copia no son válidos.", new AggregateException(ex, ex2));
			}
		}
		Record Read(string file)
		{
			if (new FileInfo(file).Length > 1048576)
			{
				throw new InvalidDataException("El perfil supera 1 MiB.");
			}
			Record record = JsonConvert.DeserializeObject<Record>(File.ReadAllText(file));
			if (record == null || record.Schema != 1 || record.Slot != p.Index || record.Identity != p.Identity || record.Crests == null || record.Extras == null || record.Tools == null || record.Liquids == null)
			{
				throw new InvalidDataException("Identidad o formato del perfil incompatible.");
			}
			return record;
		}
	}
}
