using System;

namespace Local8.Silksong.Core;

internal readonly struct EquipmentCardLayout
{
	internal readonly MenuBounds Bounds;

	internal readonly MenuBounds Name;

	internal readonly MenuBounds Device;

	internal readonly MenuBounds Section;

	internal readonly MenuBounds Counter;

	internal readonly MenuBounds Previous;

	internal readonly MenuBounds Next;

	internal readonly MenuBounds List;

	internal readonly MenuBounds Preview;

	internal readonly MenuBounds Body;

	internal readonly MenuBounds Details;

	internal readonly MenuBounds Status;

	internal readonly MenuBounds Hint;

	internal readonly MenuBounds Loadout;

	internal readonly MenuBounds LoadoutTitle;

	internal readonly MenuBounds Target;

	internal readonly int Capacity;

	internal readonly int Columns;

	internal readonly int LoadoutCapacity;

	private readonly int cellHeight;

	private readonly int actions;

	private readonly int loadoutColumns;

	internal EquipmentCardLayout(MenuBounds card, bool grid = false, int entries = int.MaxValue, bool picker = false)
	{
		Bounds = card;
		double x = card.X;
		double y = card.Y;
		double width = card.Width;
		double height = card.Height;
		bool flag = picker && width >= 600.0 && height >= 480.0;
		double num = x + 18.0;
		double num2 = y + 94.0;
		double num3 = width - 36.0;
		Loadout = (LoadoutTitle = (Target = default));
		LoadoutCapacity = (loadoutColumns = 0);
		if (picker)
		{
			if (flag)
			{
				Loadout = new MenuBounds(x + 18.0, y + 69.0, 181.0, height - 188.0);
				num += 197.0;
				num3 -= 197.0;
				loadoutColumns = 3;
				LoadoutCapacity = 15;
			}
			else
			{
				Loadout = new MenuBounds(x + 18.0, y + 66.0, width - 36.0, 55.0);
				num2 += 59.0;
				loadoutColumns = Math.Max(1, (int)((width - 52.0) / 34.0));
				LoadoutCapacity = loadoutColumns;
			}
			LoadoutTitle = new MenuBounds(Loadout.X + 8.0, Loadout.Y + 3.0, Loadout.Width - 16.0, 17.0);
			if (flag)
			{
				Target = new MenuBounds(Loadout.X + 8.0, Loadout.Y + Loadout.Height - 49.0, Loadout.Width - 16.0, 26.0);
			}
		}
		Columns = ((!grid) ? 1 : Math.Max(3, Math.Min(9, (int)(num3 / (double)((width > 500.0) ? 77 : 53)))));
		cellHeight = ((!grid) ? 35 : ((width > 500.0) ? 64 : 48));
		actions = (grid ? 4 : 3);
		if (picker && !flag)
		{
			cellHeight = (grid ? 38 : 29);
		}
		Status = new MenuBounds(x + 22.0, y + height - 114.0, width - 44.0, 36.0);
		Hint = new MenuBounds(x + 40.0, y + height - 34.0, width - 80.0, 22.0);
		int num4 = (picker ? Math.Max(1, Math.Min(grid ? 8 : 12, (int)((Status.Y - num2 - 47.0) / (double)cellHeight))) : Math.Max(grid ? 2 : 3, Math.Min(grid ? 8 : 12, (int)((height - 249.0) / (double)cellHeight))));
		int num5 = (grid ? Math.Min(num4, 1 + Math.Max(0, entries - 1) / Columns) : num4);
		Capacity = Columns * num5;
		Name = new MenuBounds(x + 42.0, y + 11.0, width - 84.0, 29.0);
		Device = new MenuBounds(x + 34.0, y + 42.0, width - 68.0, 20.0);
		Section = new MenuBounds(num + 4.0, num2 - 27.0, num3 - 112.0, 22.0);
		Counter = new MenuBounds(x + width - 123.0, num2 - 27.0, 57.0, 22.0);
		Previous = new MenuBounds(x + width - 63.0, num2 - 26.0, 23.0, 21.0);
		Next = new MenuBounds(x + width - 37.0, num2 - 26.0, 23.0, 21.0);
		List = new MenuBounds(num, num2, num3, Capacity / Columns * cellHeight);
		Preview = new MenuBounds(num + 4.0, List.Y + List.Height + 4.0, num3 - 8.0, 30.0);
		Body = new MenuBounds(num + 6.0, Preview.Y + Preview.Height + 4.0, num3 - 12.0, Math.Max(0.0, Status.Y - 8.0 - (Preview.Y + Preview.Height + 4.0)));
		Details = new MenuBounds(x + 22.0, y + 94.0, width - 44.0, height - 216.0);
	}

	internal MenuBounds LoadoutSlot(int index)
	{
		if (index < 0 || index >= LoadoutCapacity)
		{
			return default;
		}
		double num = (Loadout.Width - 16.0) / (double)loadoutColumns;
		double num2 = ((LoadoutCapacity > loadoutColumns) ? 46 : 30);
		return new MenuBounds(Loadout.X + 8.0 + (double)(index % loadoutColumns) * num, Loadout.Y + 21.0 + (double)(index / loadoutColumns) * num2, num - 3.0, num2 - 2.0);
	}

	internal MenuBounds Row(int visibleIndex)
	{
		if (visibleIndex < 0 || visibleIndex >= Capacity)
		{
			return default;
		}
		double num = List.Width / (double)Columns;
		return new MenuBounds(List.X + (double)(visibleIndex % Columns) * num, List.Y + (double)(visibleIndex / Columns * cellHeight), num - (double)((Columns > 1) ? 4 : 0), cellHeight - 2);
	}

	internal MenuBounds Action(int index)
	{
		double num = (Bounds.Width - 36.0 - (double)((actions - 1) * 6)) / (double)actions;
		if (index >= 0 && index < actions)
		{
			return new MenuBounds(Bounds.X + 18.0 + (double)index * (num + 6.0), Bounds.Y + Bounds.Height - 73.0, num, 29.0);
		}
		return default;
	}
}
