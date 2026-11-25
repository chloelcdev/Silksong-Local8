using System.Collections;

namespace Local8.Silksong.Native;

internal abstract class TriggerBackend
{
	internal abstract bool Blocked { get; }

	internal abstract bool Alive(object target);

	internal abstract bool Active(object target);

	internal abstract bool ContactAlive(object contact);

	internal abstract PlayerSlot? Owner(object contact);

	internal abstract bool Rejected(object contact);

	internal abstract bool GroundGate(object target);

	internal abstract bool Grounded(PlayerSlot player);

	internal abstract bool NativeGrounded(object target);

	internal abstract IList? Entered(object target);

	internal abstract IList? Exited(object target);

	internal abstract bool Waiting(object target);

	internal abstract void Schedule(object target);

	internal virtual void Cancel(object target)
	{
		Entered(target)?.Clear();
		Exited(target)?.Clear();
	}
}
