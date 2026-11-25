using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class TransportLifetime : MonoBehaviour
{
	internal PartyTransports? Owner;

	internal object? Host;

	private void OnDisable()
	{
		if (Host != null)
		{
			Owner?.Disable(Host);
		}
	}

	private void OnDestroy()
	{
		OnDisable();
	}
}
