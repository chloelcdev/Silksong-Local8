using System.Collections.Generic;

namespace Local8.Silksong.Native;

internal abstract class AppearanceMaterialBackend<T> where T : class
{
	internal abstract bool Available { get; }

	internal abstract bool Current { get; }

	internal abstract void Read(List<T> materials);

	internal abstract void Write(List<T> materials);

	internal abstract T? Tint(int slot, T? source);
}
