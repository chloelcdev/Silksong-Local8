using System;
using System.Collections.Generic;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class ArenaPolygon
{
	private readonly struct Edge
	{
		internal readonly Vector2 A;

		internal readonly Vector2 B;

		internal readonly int Path;

		internal readonly int Index;

		internal readonly int Count;

		internal Edge(Vector2 a, Vector2 b, int path, int index, int count)
		{
			A = a;
			B = b;
			Path = path;
			Index = index;
			Count = count;
		}
	}

	internal const int MaxPaths = 32;

	internal const int MaxPoints = 1024;

	private readonly Edge[] edges;

	private ArenaPolygon(Edge[] edges)
	{
		this.edges = edges;
	}

	private static bool Finite(Vector2 p)
	{
		if (PartyMath.Finite(p.x))
		{
			return PartyMath.Finite(p.y);
		}
		return false;
	}

	internal static ArenaPolygon? Create(Matrix4x4 world, Vector2 offset, Vector2[][] paths)
	{
		double num = (double)world.m00 * (double)world.m11 - (double)world.m01 * (double)world.m10;
		if (!Finite(offset) || !PartyMath.Finite(num) || Math.Abs(num) < 1E-05 || paths == null || paths.Length == 0 || paths.Length > 32)
		{
			return null;
		}
		int num2 = 0;
		foreach (Vector2[] array in paths)
		{
			if (array == null || array.Length < 3 || array.Length > 1024 - num2)
			{
				return null;
			}
			num2 += array.Length;
		}
		List<Edge> list = new List<Edge>(num2);
		for (int j = 0; j < paths.Length; j++)
		{
			Vector2[] array2 = paths[j];
			int num3 = array2.Length;
			if (array2[0].Equals(array2[num3 - 1]))
			{
				num3--;
			}
			if (num3 < 3)
			{
				return null;
			}
			Vector2[] array3 = new Vector2[num3];
			for (int k = 0; k < num3; k++)
			{
				if (!Finite(array2[k]))
				{
					return null;
				}
				Vector3 vector = world.MultiplyPoint3x4(array2[k] + offset);
				if (!PartyMath.Finite(vector.x) || !PartyMath.Finite(vector.y) || !PartyMath.Finite(vector.z))
				{
					return null;
				}
				array3[k] = vector;
			}
			double num4 = 0.0;
			for (int l = 0; l < num3; l++)
			{
				Vector2 a = array3[l];
				Vector2 b = array3[(l + 1) % num3];
				Vector2 c = array3[(l + 2) % num3];
				double num5 = (double)b.x - (double)a.x;
				double num6 = (double)b.y - (double)a.y;
				if (num5 * num5 + num6 * num6 < 1E-12)
				{
					return null;
				}
				if (Math.Abs(Cross(a, b, c)) < 1E-09 && num5 * ((double)c.x - (double)b.x) + num6 * ((double)c.y - (double)b.y) < 0.0)
				{
					return null;
				}
				num4 += ((double)a.x - (double)array3[0].x) * ((double)b.y - (double)array3[0].y) - ((double)b.x - (double)array3[0].x) * ((double)a.y - (double)array3[0].y);
				list.Add(new Edge(a, b, j, l, num3));
			}
			if (Math.Abs(num4) < 1E-08)
			{
				return null;
			}
		}
		for (int m = 0; m < list.Count; m++)
		{
			for (int n = m + 1; n < list.Count; n++)
			{
				Edge edge = list[m];
				Edge edge2 = list[n];
				if ((edge.Path != edge2.Path || (edge2.Index != edge.Index + 1 && (edge.Index != 0 || edge2.Index != edge.Count - 1))) && Intersects(edge.A, edge.B, edge2.A, edge2.B))
				{
					return null;
				}
			}
		}
		return new ArenaPolygon(list.ToArray());
	}

	internal bool Contains(Vector3 root, Vector2 shape, Vector2 offset, Func<Vector2, bool> filled)
	{
		if (!PartyMath.Finite(root.x) || !PartyMath.Finite(root.y) || !PartyMath.Finite(root.z) || !Finite(shape) || !Finite(offset) || shape.x <= 0f || shape.y <= 0f || filled == null)
		{
			return false;
		}
		double num = (double)root.x + (double)offset.x;
		double num2 = (double)root.y + (double)offset.y;
		double num3 = num - (double)shape.x * 0.5;
		double num4 = num + (double)shape.x * 0.5;
		double num5 = num2 - (double)shape.y * 0.5;
		double num6 = num2 + (double)shape.y * 0.5;
		if (!InsideContours(num, num2) || !InsideContours(num3, num5) || !InsideContours(num4, num5) || !InsideContours(num3, num6) || !InsideContours(num4, num6))
		{
			return false;
		}
		Edge[] array = edges;
		for (int i = 0; i < array.Length; i++)
		{
			Edge edge = array[i];
			if (TouchesBox(edge.A, edge.B, num3 - 0.04, num4 + 0.04, num5 - 0.04, num6 + 0.04))
			{
				return false;
			}
		}
		if (filled(new Vector2((float)num, (float)num2)) && filled(new Vector2((float)num3, (float)num5)) && filled(new Vector2((float)num4, (float)num5)) && filled(new Vector2((float)num3, (float)num6)))
		{
			return filled(new Vector2((float)num4, (float)num6));
		}
		return false;
	}

	private bool InsideContours(double x, double y)
	{
		bool flag = false;
		Edge[] array = edges;
		for (int i = 0; i < array.Length; i++)
		{
			Edge edge = array[i];
			if ((double)edge.A.y > y != (double)edge.B.y > y && x < (double)edge.A.x + (y - (double)edge.A.y) * ((double)edge.B.x - (double)edge.A.x) / ((double)edge.B.y - (double)edge.A.y))
			{
				flag = !flag;
			}
		}
		return flag;
	}

	private static bool TouchesBox(Vector2 a, Vector2 b, double left, double right, double bottom, double top)
	{
		double enter = 0.0;
		double exit = 1.0;
		if (Slab(a.x, (double)b.x - (double)a.x, left, right, ref enter, ref exit))
		{
			return Slab(a.y, (double)b.y - (double)a.y, bottom, top, ref enter, ref exit);
		}
		return false;
	}

	private static bool Slab(double origin, double direction, double min, double max, ref double enter, ref double exit)
	{
		if (direction == 0.0)
		{
			if (origin >= min)
			{
				return origin <= max;
			}
			return false;
		}
		double num = (min - origin) / direction;
		double num2 = (max - origin) / direction;
		if (num > num2)
		{
			double num3 = num;
			num = num2;
			num2 = num3;
		}
		enter = Math.Max(enter, num);
		exit = Math.Min(exit, num2);
		return enter <= exit;
	}

	private static double Cross(Vector2 a, Vector2 b, Vector2 c)
	{
		return ((double)b.x - (double)a.x) * ((double)c.y - (double)a.y) - ((double)b.y - (double)a.y) * ((double)c.x - (double)a.x);
	}

	private static bool On(Vector2 a, Vector2 b, Vector2 p)
	{
		if (Math.Abs(Cross(a, b, p)) < 1E-09 && p.x >= Math.Min(a.x, b.x) && p.x <= Math.Max(a.x, b.x) && p.y >= Math.Min(a.y, b.y))
		{
			return p.y <= Math.Max(a.y, b.y);
		}
		return false;
	}

	private static bool Intersects(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
	{
		double num = Cross(a, b, c);
		double num2 = Cross(a, b, d);
		double num3 = Cross(c, d, a);
		double num4 = Cross(c, d, b);
		if ((((!(num > 0.0) || !(num2 < 0.0)) && (!(num < 0.0) || !(num2 > 0.0))) || ((!(num3 > 0.0) || !(num4 < 0.0)) && (!(num3 < 0.0) || !(num4 > 0.0)))) && !On(a, b, c) && !On(a, b, d) && !On(c, d, a))
		{
			return On(c, d, b);
		}
		return true;
	}
}
