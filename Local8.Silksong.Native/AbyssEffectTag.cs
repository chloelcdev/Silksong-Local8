using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class AbyssEffectTag : MonoBehaviour
{
	internal object? Token;

	private void OnDisable()
	{
		Token = null;
	}
}
