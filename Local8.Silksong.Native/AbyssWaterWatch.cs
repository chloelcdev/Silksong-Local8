using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class AbyssWaterWatch : MonoBehaviour
{
	internal PartyAbyssWater? Owner;

	internal AbyssWater? Host;

	private void OnDisable()
	{
		if ((object)Host != null)
		{
			Owner?.Disable(Host);
		}
	}

	private void OnDestroy()
	{
		if ((object)Host != null)
		{
			Owner?.Disable(Host);
		}
	}
}
