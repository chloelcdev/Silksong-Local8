using System;

namespace Local8.Silksong.Core;

internal static class DamageRules
{
	internal const float Minimum = 0.01f;

	internal const float Maximum = 100f;

	internal static float Multiplier(float value)
	{
		if (!float.IsNaN(value) && !float.IsInfinity(value))
		{
			return Math.Max(0.01f, Math.Min(100f, value));
		}
		return 1f;
	}

	internal static double Factor(float multiplier, bool automatic, int difficulty, int living)
	{
		double num = Math.Max(0, Math.Min(3, difficulty)) switch
		{
			0 => 0.45, 
			1 => 0.65, 
			2 => 0.85, 
			_ => 1.0, 
		};
		return (double)Multiplier(multiplier) / (automatic ? (1.0 + num * (double)(Math.Max(1, Math.Min(8, living)) - 1)) : 1.0);
	}

	internal static double PartyFactor(int difficulty, int living)
	{
		return Factor(1f, automatic: true, Math.Max(0, Math.Min(3, difficulty)), living);
	}

	internal static int Scale(int damage, double factor)
	{
		if (damage <= 0 || factor == 1.0 || double.IsNaN(factor) || double.IsInfinity(factor) || factor <= 0.0)
		{
			return damage;
		}
		return (int)Math.Max(1.0, Math.Min(2147482647.0, Math.Round((double)damage * factor, MidpointRounding.ToEven)));
	}
}
