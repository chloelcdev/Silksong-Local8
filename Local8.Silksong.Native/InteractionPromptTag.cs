using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class InteractionPromptTag : MonoBehaviour
{
	internal object? Token;

	private void OnDisable()
	{
		Token = null;
	}
}
