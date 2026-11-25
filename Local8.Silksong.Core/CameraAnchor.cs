namespace Local8.Silksong.Core;

internal struct CameraAnchor
{
	private bool ready;

	internal double Value { get; private set; }

	internal void Reset()
	{
		ready = false;
		Value = 0.0;
	}

	internal double Step(double value, double band)
	{
		if (!PartyMath.Finite(value) || !PartyMath.Finite(band) || band < 0.0)
		{
			return Value;
		}
		if (!ready)
		{
			ready = true;
			Value = value;
		}
		else if (value > Value + band)
		{
			Value = value - band;
		}
		else if (value < Value - band)
		{
			Value = value + band;
		}
		return Value;
	}
}
