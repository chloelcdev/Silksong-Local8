using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class ActorMarker : MonoBehaviour
{
	internal PlayerSlot? Slot;

	internal ActorHandle Handle;

	internal bool IsBody;

	internal bool IsBodyVisual;

	internal bool IsSceneStrike;

	private void OnDisable()
	{
		if (IsSceneStrike)
		{
			LocalSession.Active?.ForgetPooled(gameObject);
		}
	}
}
