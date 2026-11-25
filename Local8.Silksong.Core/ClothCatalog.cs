namespace Local8.Silksong.Core;

internal static class ClothCatalog
{
	internal readonly struct Entry
	{
		internal readonly string Collection;

		internal readonly string Texture;

		internal readonly int Width;

		internal readonly int Height;

		internal readonly int Mask;

		internal Entry(string collection, string texture, int width, int height, int mask)
		{
			Collection = collection;
			Texture = texture;
			Width = width;
			Height = height;
			Mask = mask;
		}
	}

	internal const int Count = 27;

	internal static readonly Entry[] Entries = new Entry[39]
	{
		new Entry("Knight", "atlas0", 4096, 4096, 0),
		new Entry("Knight", "atlas1", 4096, 4096, 1),
		new Entry("Knight", "atlas2", 4096, 4096, 2),
		new Entry("Knight", "atlas3", 4096, 4096, 3),
		new Entry("Tools Cln", "atlas0", 4096, 4096, 4),
		new Entry("Hornet Cln", "atlas0", 2048, 2048, 5),
		new Entry("Hornet CrestWeapon Dagger Cln", "atlas0", 2048, 2048, 6),
		new Entry("Hornet CrestWeapon Drill Lance Cln", "atlas0", 2048, 2048, 7),
		new Entry("Hornet CrestWeapon Scythe", "atlas0", 2048, 4096, 8),
		new Entry("Hornet CrestWeapon Shaman Cln", "atlas0", 2048, 2048, 9),
		new Entry("Hornet CrestWeapon Warrior Cln", "atlas0", 2048, 4096, 10),
		new Entry("Hornet CrestWeapon Whip Cln", "atlas0", 1024, 2048, 11),
		new Entry("Hornet Heart Grab Cln", "atlas0", 1024, 2048, 12),
		new Entry("Hornet Strung Up Cln", "atlas0", 1024, 1024, 13),
		new Entry("Hornet_Needolin_Windy", "atlas0", 1024, 2048, 14),
		new Entry("Texture2D", "cursed_death0000", 2048, 2048, 15),
		new Entry("Texture2D", "cursed_death0001", 2048, 2048, 15),
		new Entry("Texture2D", "cursed_death0002", 4096, 4096, 16),
		new Entry("Texture2D", "cursed_death0003", 4096, 4096, 16),
		new Entry("Texture2D", "cursed_death0004", 4096, 4096, 16),
		new Entry("Texture2D", "cursed_death0005", 4096, 4096, 16),
		new Entry("Texture2D", "cursed_death0006", 4096, 4096, 16),
		new Entry("Texture2D", "cursed_death0007", 4096, 4096, 16),
		new Entry("Texture2D", "diving_bell_bench_grab0001", 264, 387, 17),
		new Entry("Texture2D", "diving_bell_bench_grab0002", 264, 387, 18),
		new Entry("Texture2D", "diving_bell_bench_grab0003", 264, 387, 19),
		new Entry("Texture2D", "diving_bell_bench_grab0004", 264, 387, 20),
		new Entry("Texture2D", "diving_bell_bench_grab0005", 264, 387, 21),
		new Entry("Texture2D", "diving_bell_bench_grab0006", 264, 387, 22),
		new Entry("Texture2D", "diving_bell_bench_grab0007", 264, 387, 23),
		new Entry("Texture2D", "diving_bell_bench_grab0008", 264, 387, 24),
		new Entry("Texture2D", "witch_down_slash_follow_up0001", 4096, 4096, 16),
		new Entry("Texture2D", "witch_down_slash_follow_up0002", 4096, 4096, 16),
		new Entry("Texture2D", "witch_down_slash_follow_up0003", 4096, 4096, 16),
		new Entry("Texture2D", "witch_down_slash_follow_up0004", 4096, 4096, 16),
		new Entry("Texture2D", "witch_down_slash_follow_up0005", 2048, 2048, 15),
		new Entry("Texture2D", "witch_down_slash_follow_up0006", 2048, 2048, 15),
		new Entry("Texture2D", "witch_down_slash_follow_up0007", 241, 916, 25),
		new Entry("Texture2D", "witch_down_slash_follow_up0008", 223, 1150, 26)
	};

	internal static int Resolve(string collection, string texture, int width, int height)
	{
		if (collection == "Player Prefab")
		{
			collection = "Knight";
		}
		Entry[] entries = Entries;
		for (int i = 0; i < entries.Length; i++)
		{
			Entry entry = entries[i];
			if (entry.Collection == collection && entry.Texture == texture && entry.Width == width && entry.Height == height)
			{
				return entry.Mask;
			}
		}
		return -1;
	}
}
