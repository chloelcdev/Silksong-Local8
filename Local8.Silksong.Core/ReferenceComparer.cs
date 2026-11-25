using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Local8.Silksong.Core;

internal sealed class ReferenceComparer<T> : IEqualityComparer<T> where T : class
{
	internal static readonly ReferenceComparer<T> Instance = new ReferenceComparer<T>();

	public bool Equals(T? x, T? y)
	{
		return x == y;
	}

	public int GetHashCode(T value)
	{
		return RuntimeHelpers.GetHashCode(value);
	}
}
