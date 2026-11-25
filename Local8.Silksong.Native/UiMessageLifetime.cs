using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class UiMessageLifetime : MonoBehaviour
{
	internal UIMsgProxy? Source;

	private void OnDisable()
	{
		if ((object)Source != null)
		{
			UiMessages.Disabled(Source);
		}
	}

	private void OnDestroy()
	{
		if ((object)Source != null)
		{
			UiMessages.Disabled(Source);
		}
	}
}
