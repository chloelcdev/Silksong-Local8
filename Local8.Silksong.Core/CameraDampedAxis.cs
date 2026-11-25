using System;

namespace Local8.Silksong.Core;

internal struct CameraDampedAxis
{
	internal double Value { get; private set; }

	internal double Velocity { get; private set; }

	internal void Reset(double value)
	{
		Value = (PartyMath.Finite(value) ? value : 0.0);
		Velocity = 0.0;
	}

	internal double Step(double target, double smooth, double delta, double maxSpeed = 100.0)
	{
		if (!PartyMath.Finite(target) || !PartyMath.Finite(smooth) || !PartyMath.Finite(delta) || !PartyMath.Finite(maxSpeed) || smooth <= 0.0 || delta <= 0.0 || maxSpeed <= 0.0)
		{
			return Value;
		}
		double num = Math.Min(0.05, delta);
		double num2 = 2.0 / Math.Max(0.02, smooth);
		double num3 = Value - target;
		double num4 = Math.Exp((0.0 - num2) * num);
		double num5 = (Velocity + num2 * num3) * num;
		double num6 = target + (num3 + num5) * num4;
		double num7 = (Velocity - num2 * num5) * num4;
		if (!PartyMath.Finite(num6) || !PartyMath.Finite(num7))
		{
			return Value;
		}
		if ((target - Value) * (num6 - target) > 0.0)
		{
			num6 = target;
			num7 = 0.0;
		}
		double num8 = PartyMath.Clamp(num6, Value - maxSpeed * num, Value + maxSpeed * num);
		if (num8 != num6)
		{
			num7 = PartyMath.Clamp(num7, 0.0 - maxSpeed, maxSpeed);
		}
		Value = num8;
		Velocity = num7;
		if (Math.Abs(Value - target) < 0.0005 && Math.Abs(Velocity) < 0.005)
		{
			Value = target;
			Velocity = 0.0;
		}
		return Value;
	}

	internal void Correct(double value)
	{
		if (PartyMath.Finite(value) && Math.Abs(value - Value) > 2E-07 * Math.Max(1.0, Math.Abs(value)))
		{
			Reset(value);
		}
	}
}
