using System;
using System.Collections.Generic;
using UnityEngine;

namespace Local8.Silksong.Native;

internal static class ActorReferences
{
	internal static UnityEngine.Object? Remap(LocalSession s, PlayerSlot target, UnityEngine.Object? source)
	{
		if (!source || target.Index == 0 || !s.IsCurrent(target) || !target.Hero || !s.Primary.Hero)
		{
			return source;
		}
		Transform transform;
		if (source is GameObject gameObject)
		{
			transform = gameObject.transform;
		}
		else
		{
			transform = ((source is Component component) ? component.transform : null);
		}
		if (!transform)
		{
			return source;
		}
		Transform transform2 = s.Primary.Hero.transform;
		if (transform != transform2 && !transform.IsChildOf(transform2))
		{
			return source;
		}
		if (target.References.TryGetValue(source, out UnityEngine.Object value))
		{
			if (!value)
			{
				return null;
			}
			return value;
		}
		Transform transform3 = Equivalent(transform, transform2, target.Hero.transform);
		UnityEngine.Object obj = null;
		if ((bool)transform3)
		{
			if (source is GameObject)
			{
				obj = transform3.gameObject;
			}
			else if (source is Transform)
			{
				obj = transform3;
			}
			else if (source is Component component2)
			{
				int num = Array.IndexOf(component2.GetComponents(component2.GetType()), component2);
				Component[] components = transform3.GetComponents(component2.GetType());
				if (num >= 0 && num < components.Length)
				{
					obj = components[num];
				}
			}
		}
		target.References[source] = obj;
		return obj;
	}

	// Reverse of Remap: a reference into a guest Hornet's hierarchy, mapped onto P1's equivalent object.
	internal static UnityEngine.Object? ToPrimary(LocalSession s, UnityEngine.Object source, out PlayerSlot? from)
	{
		from = null;
		Transform? transform = (source is GameObject gameObject) ? gameObject.transform : ((source is Component component) ? component.transform : null);
		if (!transform || !s.Primary.Hero)
		{
			return source;
		}
		foreach (PlayerSlot slot in s.Slots)
		{
			if (slot.Index == 0 || !slot.Hero)
			{
				continue;
			}
			Transform transform2 = slot.Hero.transform;
			if (transform != transform2 && !transform.IsChildOf(transform2))
			{
				continue;
			}
			from = slot;
			Transform transform3 = Equivalent(transform, transform2, s.Primary.Hero.transform);
			if (!transform3)
			{
				return source;
			}
			if (source is GameObject)
			{
				return transform3.gameObject;
			}
			if (source is Transform)
			{
				return transform3;
			}
			if (source is Component component2)
			{
				int num = Array.IndexOf(component2.GetComponents(component2.GetType()), component2);
				Component[] components = transform3.GetComponents(component2.GetType());
				if (num >= 0 && num < components.Length)
				{
					return components[num];
				}
			}
			return source;
		}
		return source;
	}

	// Map a reference inside `from`'s Hornet hierarchy to the same object in `to`'s. Null when the
	// reference is not part of `from`'s Hornet; the source itself when no equivalent exists.
	internal static UnityEngine.Object? Between(UnityEngine.Object? source, PlayerSlot from, PlayerSlot to)
	{
		if (!source || !from.Hero || !to.Hero)
		{
			return null;
		}
		Transform? transform = (source is GameObject gameObject) ? gameObject.transform : ((source is Component component) ? component.transform : null);
		if (!transform)
		{
			return null;
		}
		Transform transform2 = from.Hero.transform;
		if (transform != transform2 && !transform.IsChildOf(transform2))
		{
			return null;
		}
		Transform? transform3 = Equivalent(transform, transform2, to.Hero.transform);
		if (!transform3)
		{
			return source;
		}
		if (source is GameObject)
		{
			return transform3.gameObject;
		}
		if (source is Transform)
		{
			return transform3;
		}
		if (source is Component component2)
		{
			int num = Array.IndexOf(component2.GetComponents(component2.GetType()), component2);
			Component[] components = transform3.GetComponents(component2.GetType());
			if (num >= 0 && num < components.Length)
			{
				return components[num];
			}
		}
		return source;
	}

	internal static GameObject? Counterpart(GameObject source, HeroController from, HeroController to)
	{
		Transform transform = from.transform;
		Transform transform2 = source.transform;
		if (transform2 == transform || !transform2.IsChildOf(transform))
		{
			return null;
		}
		return Equivalent(transform2, transform, to.transform)?.gameObject;
	}

	private static Transform? Equivalent(Transform source, Transform root, Transform target)
	{
		if (source == root)
		{
			return target;
		}
		List<Transform> list = new List<Transform>();
		Transform transform = source;
		while ((bool)transform && transform != root)
		{
			list.Add(transform);
			transform = transform.parent;
		}
		Transform transform2 = target;
		for (int num = list.Count - 1; num >= 0; num--)
		{
			Transform transform3 = list[num];
			int num2 = 0;
			for (int i = 0; i < transform3.GetSiblingIndex(); i++)
			{
				if (transform3.parent.GetChild(i).name == transform3.name)
				{
					num2++;
				}
			}
			Transform transform4 = null;
			int num3 = 0;
			for (int j = 0; j < transform2.childCount; j++)
			{
				Transform child = transform2.GetChild(j);
				if (!(child.name != transform3.name) && num3++ == num2)
				{
					transform4 = child;
					break;
				}
			}
			if (!transform4)
			{
				return null;
			}
			transform2 = transform4;
		}
		return transform2;
	}
}
