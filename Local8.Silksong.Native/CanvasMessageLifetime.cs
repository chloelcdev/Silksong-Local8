using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class CanvasMessageLifetime : MonoBehaviour
{
	internal GenericMessageCanvas? Source;

	private void OnDisable()
	{
		if ((object)Source != null)
		{
			CanvasMessages.Disabled(Source);
		}
	}

	private void OnDestroy()
	{
		if ((object)Source != null)
		{
			CanvasMessages.Disabled(Source);
		}
	}
}
