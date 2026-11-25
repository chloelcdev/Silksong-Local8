using System;
using System.Globalization;

namespace Local8.Silksong.Core;

internal readonly struct RgbValue : IEquatable<RgbValue>
{
	internal readonly byte R;

	internal readonly byte G;

	internal readonly byte B;

	internal int Packed => (R << 16) | (G << 8) | B;

	internal string Hex => Packed.ToString("X6", CultureInfo.InvariantCulture);

	internal RgbValue(int r, int g, int b)
	{
		R = (byte)Math.Max(0, Math.Min(255, r));
		G = (byte)Math.Max(0, Math.Min(255, g));
		B = (byte)Math.Max(0, Math.Min(255, b));
	}

	internal static RgbValue From(float r, float g, float b)
	{
		return new RgbValue(Channel(r), Channel(g), Channel(b));
	}

	private static int Channel(float v)
	{
		if (!float.IsNaN(v) && !float.IsInfinity(v))
		{
			return (int)Math.Round(Math.Max(0f, Math.Min(1f, v)) * 255f, MidpointRounding.AwayFromZero);
		}
		return 0;
	}

	internal static bool TryHex(string? text, out RgbValue color)
	{
		color = default;
		if (text == null)
		{
			return false;
		}
		text = text.Trim();
		if (text.StartsWith("#", StringComparison.Ordinal))
		{
			text = text.Substring(1);
		}
		if (text.Length != 6 || !int.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var result))
		{
			return false;
		}
		color = new RgbValue((result >> 16) & 0xFF, (result >> 8) & 0xFF, result & 0xFF);
		return true;
	}

	public bool Equals(RgbValue other)
	{
		return Packed == other.Packed;
	}

	public override bool Equals(object? value)
	{
		if (value is RgbValue other)
		{
			return Equals(other);
		}
		return false;
	}

	public override int GetHashCode()
	{
		return Packed;
	}
}
