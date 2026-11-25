using System.Linq;
using UnityEngine;

namespace Local8.Silksong.Native;

internal static class ClothBodyPrefabs
{
	private static readonly FieldAccess.InstanceField<HeroController, GameObject?>[] prefabs = new string[13]
	{
		"heroDeathPrefab", "heroDeathCursedPrefab", "heroDeathNonLethalPrefab", "heroDeathMemoryPrefab", "heroDeathFrostPrefab", "spikeDeathPrefab", "acidDeathPrefab", "lavaDeathPrefab", "coalDeathPrefab", "zapDeathPrefab",
		"sinkDeathPrefab", "steamDeathPrefab", "coalSpikeDeathPrefab"
	}.Select(FieldAccess.Instance<HeroController, GameObject>).ToArray();

	internal static bool Matches(HeroController owner, GameObject? prefab)
	{
		if ((object)prefab == null)
		{
			return false;
		}
		FieldAccess.InstanceField<HeroController, GameObject>[] array = prefabs;
		for (int i = 0; i < array.Length; i++)
		{
			if ((object)array[i].Get(owner) == prefab)
			{
				return true;
			}
		}
		return false;
	}
}
