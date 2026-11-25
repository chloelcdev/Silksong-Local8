namespace Local8.Silksong.Core;

internal readonly struct CameraActor
{
	internal readonly ActorHandle Handle;

	internal readonly CameraBox Box;

	internal readonly double VX;

	internal readonly double VY;

	internal CameraActor(ActorHandle handle, CameraBox box, double vx = 0.0, double vy = 0.0)
	{
		Handle = handle;
		Box = box;
		VX = (PartyMath.Finite(vx) ? vx : 0.0);
		VY = (PartyMath.Finite(vy) ? vy : 0.0);
	}
}
