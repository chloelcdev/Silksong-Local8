using System;
using System.Collections.Generic;

namespace Local8.Silksong.Native;

internal sealed class AppearanceMaterials<T> where T : class
{
	private struct Lease
	{
		internal T? Source;

		internal T? Applied;
	}

	internal const int SlotLimit = 32;

	private readonly AppearanceMaterialBackend<T> backend;

	private readonly List<T> observed = new List<T>(2);

	private readonly List<T> desired = new List<T>(2);

	private readonly List<T> probe = new List<T>(2);

	private List<Lease> committed = new List<Lease>(2);

	private List<Lease> planned = new List<Lease>(2);

	internal int Count { get; private set; }

	internal AppearanceMaterials(AppearanceMaterialBackend<T> backend)
	{
		this.backend = backend;
	}

	private static bool Same(List<T> a, List<T> b)
	{
		if (a.Count != b.Count)
		{
			return false;
		}
		for (int i = 0; i < a.Count; i++)
		{
			if (a[i] != b[i])
			{
				return false;
			}
		}
		return true;
	}

	private static T? Original(T? material, List<Lease> leases)
	{
		for (int i = 0; i < leases.Count; i++)
		{
			if (leases[i].Applied != null && material == leases[i].Applied)
			{
				return leases[i].Source;
			}
		}
		return material;
	}

	private void Forget()
	{
		observed.Clear();
		desired.Clear();
		probe.Clear();
		committed.Clear();
		planned.Clear();
		Count = 0;
	}

	internal bool Draw()
	{
		if (!backend.Available)
		{
			Forget();
			return false;
		}
		if (!backend.Current)
		{
			Restore();
			return false;
		}
		try
		{
			if (planned.Count > 0)
			{
				Restore();
			}
			backend.Read(observed);
			Count = observed.Count;
			if (!backend.Current || Count > 32)
			{
				Restore();
				return false;
			}
			desired.Clear();
			planned.Clear();
			for (int i = 0; i < observed.Count; i++)
			{
				T val = Original(observed[i], committed);
				T val2 = backend.Tint(i, val);
				desired.Add(val2);
				planned.Add((val != null && val2 != null && val != val2) ? new Lease
				{
					Source = val,
					Applied = val2
				} : default(Lease));
				if (!backend.Current)
				{
					Restore();
					return false;
				}
			}
			if (!Same(observed, desired))
			{
				backend.Read(probe);
				if (!backend.Current || !Same(observed, probe))
				{
					Restore();
					return false;
				}
				backend.Write(desired);
				if (!backend.Current)
				{
					Restore();
					return false;
				}
			}
			List<Lease> list = committed;
			committed = planned;
			planned = list;
			planned.Clear();
			return true;
		}
		catch (Exception ex)
		{
			try
			{
				Restore();
			}
			catch (Exception ex2)
			{
				throw new AggregateException(ex, ex2);
			}
			throw;
		}
	}

	internal void Restore()
	{
		if (!backend.Available)
		{
			Forget();
			return;
		}
		backend.Read(observed);
		desired.Clear();
		foreach (T item in observed)
		{
			desired.Add(Original(Original(item, planned), committed));
		}
		if (!Same(observed, desired))
		{
			backend.Write(desired);
		}
		Forget();
	}

	internal void AppliedTo(HashSet<T> materials)
	{
		foreach (Lease item in committed)
		{
			if (item.Applied != null)
			{
				materials.Add(item.Applied);
			}
		}
		foreach (Lease item2 in planned)
		{
			if (item2.Applied != null)
			{
				materials.Add(item2.Applied);
			}
		}
	}
}
