using System;

namespace Local8.Silksong.Core;

internal readonly struct CatalogPage
{
	internal readonly int Page;

	internal readonly int Pages;

	internal readonly int Start;

	internal readonly int Count;

	internal CatalogPage(int total, int requested, int size = 12)
	{
		total = Math.Max(0, total);
		size = Math.Max(1, Math.Min(48, size));
		Pages = (int)Math.Max(1L, ((long)total + (long)size - 1) / size);
		Page = Math.Max(0, Math.Min(Pages - 1, requested));
		Start = Page * size;
		Count = Math.Min(size, total - Start);
	}
}
