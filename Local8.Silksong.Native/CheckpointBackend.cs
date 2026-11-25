using UnityEngine;

namespace Local8.Silksong.Native;

internal abstract class CheckpointBackend
{
	internal abstract bool Available(PlayerSlot p);

	internal abstract bool Find(PlayerSlot p, out Vector3 point);

	internal abstract void Write(PlayerSlot p, Vector3 point);

	internal abstract bool Supports(PlayerSlot p, Vector3 point);
}
