using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal static class GroundSitting
{
	internal static float Offset(float floor, float spriteBottom, float bodyHeight)
	{
		if (!PartyMath.Finite(floor) || !PartyMath.Finite(bodyHeight) || bodyHeight <= 0f)
		{
			return 0f;
		}
		float num = bodyHeight * 0.15f;
		if (!PartyMath.Finite(spriteBottom) || Mathf.Abs(floor - spriteBottom) > bodyHeight)
		{
			return 0f - num;
		}
		return Mathf.Clamp(floor - spriteBottom - num, (0f - bodyHeight) * 0.65f, 0f);
	}

	internal static Vector3 Place(HeroController hero, Vector3 standing, float floor, float bodyHeight)
	{
		MeshRenderer component = hero.GetComponent<MeshRenderer>();
		float spriteBottom = (component ? component.bounds.min.y : float.NaN);
		return standing + Vector3.up * Offset(floor, spriteBottom, bodyHeight);
	}
}
