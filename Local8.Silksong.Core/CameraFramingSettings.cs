namespace Local8.Silksong.Core;

internal readonly struct CameraFramingSettings
{
	internal readonly double Aspect;

	internal readonly double Normal;

	internal readonly double Ratio;

	internal readonly double MarginX;

	internal readonly double MarginY;

	internal readonly double Smooth;

	internal readonly double Stability;

	internal readonly double AuthoredY;

	internal readonly double LeaderBias;

	internal CameraFramingSettings(double aspect, double normal, double ratio, double marginX, double marginY, double smooth, double stability, double authoredY = 0.0, double leaderBias = 0.25)
	{
		Aspect = aspect;
		Normal = normal;
		Ratio = CameraFrameRules.Setting(ratio, 1.7, 1.0, 2.2);
		MarginX = CameraFrameRules.Setting(marginX, 2.8, 1.0, 6.0);
		MarginY = CameraFrameRules.Setting(marginY, 2.1, 1.0, 5.0);
		Smooth = CameraFrameRules.Setting(smooth, 0.26, 0.08, 0.6);
		Stability = CameraFrameRules.Setting(stability, 0.8, 0.0, 1.0);
		AuthoredY = (PartyMath.Finite(authoredY) ? authoredY : 0.0);
		LeaderBias = CameraFrameRules.Setting(leaderBias, 0.25, 0.0, 1.0);
	}
}
