using System.Collections.Generic;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartyFrost
{
	private readonly LocalSession s;

	private readonly HashSet<FrostRegion>[] inside = new HashSet<FrostRegion>[8];

	private readonly ActorHandle[] owners = new ActorHandle[8];

	private readonly List<FrostRegion> exited = new List<FrostRegion>();

	private static readonly FieldAccess.InstanceField<FrostRegion, float> EnterAmount = FieldAccess.Instance<FrostRegion, float>("addOnEnter");

	private static readonly FieldAccess.InstanceField<HeroController, float> AmountField = FieldAccess.Instance<HeroController, float>("frostAmount");

	internal PartyFrost(LocalSession s)
	{
		this.s = s;
		for (int i = 0; i < inside.Length; i++)
		{
			inside[i] = new HashSet<FrostRegion>(ReferenceComparer<FrostRegion>.Instance);
		}
	}

	internal static bool Contains(FrostRegion region, GameObject body)
	{
		foreach (GameObject insideGameObject in region.InsideGameObjects)
		{
			if ((object)insideGameObject == body)
			{
				return true;
			}
		}
		return false;
	}

	internal static float Amount(PlayerSlot p)
	{
		if (!p.Hero)
		{
			return 0f;
		}
		return AmountField.Get(p.Hero);
	}

	internal void Sample(PlayerSlot p)
	{
		if (!s.IsCurrent(p) || !p.Alive || p.Suspended || p.Hero.cState.isTriggerEventsPaused)
		{
			return;
		}
		HashSet<FrostRegion> hashSet = inside[p.Index];
		if (owners[p.Index] != p.Handle)
		{
			hashSet.Clear();
			owners[p.Index] = p.Handle;
		}
		GameObject gameObject = p.Hero.gameObject;
		exited.Clear();
		foreach (FrostRegion item in hashSet)
		{
			if (!item || !item.isActiveAndEnabled || !Contains(item, gameObject))
			{
				exited.Add(item);
			}
		}
		foreach (FrostRegion item2 in exited)
		{
			hashSet.Remove(item2);
		}
		List<FrostRegion> frostRegions = FrostRegion.FrostRegions;
		for (int i = 0; i < frostRegions.Count; i++)
		{
			FrostRegion frostRegion = frostRegions[i];
			if ((bool)frostRegion && frostRegion.isActiveAndEnabled && !hashSet.Contains(frostRegion) && Contains(frostRegion, gameObject))
			{
				hashSet.Add(frostRegion);
				float num = EnterAmount.Get(frostRegion);
				if (PartyMath.Finite(num) && Mathf.Abs(num) > Mathf.Epsilon)
				{
					p.Hero.AddFrost(num);
				}
			}
		}
	}

	internal void Retire(PlayerSlot p)
	{
		inside[p.Index].Clear();
		owners[p.Index] = default;
	}

	internal void Clear()
	{
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot p in slots)
		{
			Retire(p);
		}
		exited.Clear();
	}
}
