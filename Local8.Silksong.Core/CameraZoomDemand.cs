using System;

namespace Local8.Silksong.Core;

internal struct CameraZoomDemand
{
	private double shrinking;

	private bool ready;

	internal double Value { get; private set; }

	internal void Reset()
	{
		ready = false;
		Value = (shrinking = 0.0);
	}

	internal double Step(double desired, double required, double normal, double maximum, double delta, double stability)
	{
		if (!PartyMath.Finite(desired) || !PartyMath.Finite(required) || !PartyMath.Finite(normal) || !PartyMath.Finite(maximum) || !PartyMath.Finite(delta) || !PartyMath.Finite(stability) || normal <= 0.0 || maximum < normal || delta <= 0.0)
		{
			return Value;
		}
		stability = PartyMath.Clamp(stability, 0.0, 1.0);
		double num = 0.12 * stability;
		double num2 = 0.85 * stability;
		desired = PartyMath.Clamp(desired, normal, maximum);
		required = PartyMath.Clamp(required, normal, maximum);
		if (!ready)
		{
			ready = true;
			Value = normal;
		}
		Value = PartyMath.Clamp(Value, normal, maximum);
		if (desired > Value + num)
		{
			Value = desired;
			shrinking = 0.0;
		}
		else if (desired < Value - num)
		{
			shrinking += Math.Min(delta, 0.05);
			if (shrinking + 1E-09 >= num2)
			{
				Value = desired;
			}
		}
		else
		{
			shrinking = 0.0;
		}
		if (required > Value)
		{
			Value = required;
			shrinking = 0.0;
		}
		return Value;
	}
}
