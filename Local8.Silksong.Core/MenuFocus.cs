using System;

namespace Local8.Silksong.Core;

internal sealed class MenuFocus
{
	internal const int Capacity = 512;

	private MenuControl[] current = new MenuControl[512];

	private MenuControl[] next = new MenuControl[512];

	private int count;

	private int nextCount;

	private string focused = "";

	private string preferred = "";

	internal string Id => focused;

	internal int Count => count;

	internal MenuControl Selected
	{
		get
		{
			int num = Find(focused);
			if (num >= 0)
			{
				return current[num];
			}
			return default;
		}
	}

	internal void Begin(string preferred)
	{
		this.preferred = preferred;
		nextCount = 0;
	}

	internal bool Add(string id, MenuBounds bounds, MenuControlKind kind, bool scroll)
	{
		if (string.IsNullOrEmpty(id) || !bounds.Valid || nextCount >= 512)
		{
			return false;
		}
		for (int i = 0; i < nextCount; i++)
		{
			if (next[i].Id == id)
			{
				return false;
			}
		}
		next[nextCount++] = new MenuControl(id, bounds, kind, scroll);
		return true;
	}

	internal void Commit()
	{
		MenuControl[] array = current;
		current = next;
		next = array;
		count = nextCount;
		Array.Clear(next, 0, next.Length);
		if (Find(focused) < 0)
		{
			ref string reference = ref focused;
			string text;
			if (Find(preferred) >= 0)
			{
				text = preferred;
			}
			else
			{
				text = ((count > 0) ? current[0].Id : "");
			}
			reference = text;
		}
	}

	internal bool Select(string id)
	{
		if (Find(id) < 0)
		{
			return false;
		}
		focused = id;
		return true;
	}

	private int Find(string id)
	{
		for (int i = 0; i < count; i++)
		{
			if (current[i].Id == id)
			{
				return i;
			}
		}
		return -1;
	}

	internal void Clear()
	{
		count = (nextCount = 0);
		focused = (preferred = "");
		Array.Clear(current, 0, current.Length);
		Array.Clear(next, 0, next.Length);
	}

	internal bool Cycle(bool reverse)
	{
		if (count == 0)
		{
			return false;
		}
		int num = Find(focused);
		num = ((num >= 0) ? ((num + ((!reverse) ? 1 : (-1)) + count) % count) : (reverse ? (count - 1) : 0));
		focused = current[num].Id;
		return true;
	}

	internal bool Move(int x, int y)
	{
		if (count == 0 || (((x != 1 && x != -1) || y != 0) && ((y != 1 && y != -1) || x != 0)))
		{
			return false;
		}
		int num = Find(focused);
		if (num < 0)
		{
			focused = current[0].Id;
			return true;
		}
		MenuBounds bounds = current[num].Bounds;
		double num2 = double.MaxValue;
		int num3 = -1;
		for (int i = 0; i < count; i++)
		{
			if (i == num)
			{
				continue;
			}
			MenuBounds bounds2 = current[i].Bounds;
			double num4 = bounds2.CenterX - bounds.CenterX;
			double num5 = bounds2.CenterY - bounds.CenterY;
			double num6 = ((x != 0) ? (num4 * (double)x) : (num5 * (double)y));
			if (!(num6 <= 1.0))
			{
				double num7 = Math.Abs((x != 0) ? num5 : num4);
				double num8 = ((x != 0) ? ((bounds.Height + bounds2.Height) * 0.5) : ((bounds.Width + bounds2.Width) * 0.5));
				double num9 = num6 + Math.Max(0.0, num7 - num8) * 5.0 + num7 * 0.08;
				if (num9 < num2)
				{
					num2 = num9;
					num3 = i;
				}
			}
		}
		if (num3 < 0)
		{
			return false;
		}
		focused = current[num3].Id;
		return true;
	}

	internal static double Reveal(MenuBounds content, MenuBounds viewport, double padding = 10.0)
	{
		if (!content.Valid || !viewport.Valid || !PartyMath.Finite(padding))
		{
			return 0.0;
		}
		padding = PartyMath.Clamp(padding, 0.0, viewport.Height * 0.25);
		if (content.Y < viewport.Y + padding || content.Height > viewport.Height - padding * 2.0)
		{
			return content.Y - viewport.Y - padding;
		}
		if (!(content.Y + content.Height > viewport.Y + viewport.Height - padding))
		{
			return 0.0;
		}
		return content.Y + content.Height - viewport.Y - viewport.Height + padding;
	}
}
