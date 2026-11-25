namespace Local8.Silksong.Native;

internal sealed class NativeRecoveryBlink : RecoveryBlink
{
	private readonly PartyAppearance.RevealLease lease;

	internal override bool Current => lease.Attached;

	private NativeRecoveryBlink(PartyAppearance.RevealLease lease)
	{
		this.lease = lease;
	}

	internal static RecoveryBlink? Create(LocalSession s, PlayerSlot p)
	{
		PartyAppearance.RevealLease revealLease = s.Appearance.BeginBlink(p);
		if (revealLease != null)
		{
			return new NativeRecoveryBlink(revealLease);
		}
		return null;
	}

	internal override void Show(float opacity)
	{
		lease.Show(opacity);
	}

	public override void Dispose()
	{
		lease.Dispose();
	}
}
