namespace Local8.Silksong.Native;

internal readonly struct BounceGlobals
{
	internal readonly int Pulls;

	internal readonly int Control;

	internal readonly int Animation;

	internal readonly int LastAttack;

	internal readonly BouncePod? Pod;

	internal readonly BounceBalloon? Balloon;

	internal static BounceGlobals Empty => new BounceGlobals(0, 0, 0, -1);

	internal BounceGlobals(int pulls, int control, int animation, int lastAttack, BouncePod? pod = null, BounceBalloon? balloon = null)
	{
		Pulls = pulls;
		Control = control;
		Animation = animation;
		LastAttack = lastAttack;
		Pod = pod;
		Balloon = balloon;
	}
}
