using System;
using System.Collections.Generic;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class EnemyTargets
{
	private struct Target
	{
		internal PlayerSlot Player;

		internal ActorHandle Handle;

		internal int Frame;
	}

	private readonly LocalSession s;

	private readonly Func<PlayerSlot, Vector3> position;

	private readonly Dictionary<Component, HealthManager?> roots = new Dictionary<Component, HealthManager>(ReferenceComparer<Component>.Instance);

	private readonly Dictionary<object, Target> targets = new Dictionary<object, Target>(ReferenceComparer<object>.Instance);

	private readonly Dictionary<object, ActorHandle> senses = new Dictionary<object, ActorHandle>(ReferenceComparer<object>.Instance);

	private static readonly FieldAccess.InstanceField<Walker, bool> WaitForX = FieldAccess.Instance<Walker, bool>("waitForHeroX");

	private static readonly FieldAccess.InstanceField<Walker, float> WaitX = FieldAccess.Instance<Walker, float>("waitHeroX");

	internal EnemyTargets(LocalSession s)
		: this(s, (PlayerSlot p) => p.Hero.transform.position)
	{
	}

	internal EnemyTargets(LocalSession s, Func<PlayerSlot, Vector3> position)
	{
		this.s = s;
		this.position = position;
	}

	internal PlayerSlot? For(Component c, bool waiting = false)
	{
		if (s.Registry.Count < 2)
		{
			return null;
		}
		if (!roots.TryGetValue(c, out HealthManager value))
		{
			value = c.GetComponentInParent<HealthManager>();
			roots[c] = value;
		}
		if (!value)
		{
			return null;
		}
		if (!waiting || !(c is Walker instance) || !WaitForX.Get(instance))
		{
			return Select(value, value.transform.position, Time.frameCount);
		}
		return SelectWaiting(value, WaitX.Get(instance), Time.frameCount);
	}

	internal PlayerSlot? SelectWaiting(object root, float x, int frame)
	{
		PlayerSlot playerSlot = null;
		float num = float.PositiveInfinity;
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot2 in slots)
		{
			if (Eligible(playerSlot2))
			{
				float num2 = Math.Abs(position(playerSlot2).x - x);
				if (num2 < num)
				{
					num = num2;
					playerSlot = playerSlot2;
				}
			}
		}
		if (playerSlot != null)
		{
			targets[root] = new Target
			{
				Player = playerSlot,
				Handle = playerSlot.Handle,
				Frame = frame
			};
		}
		else
		{
			targets.Remove(root);
		}
		return playerSlot;
	}

	internal bool NeedsRefresh(object sensor, PlayerSlot p)
	{
		if (senses.TryGetValue(sensor, out var value))
		{
			return value != p.Handle;
		}
		return true;
	}

	internal void Refreshed(object sensor, PlayerSlot p)
	{
		if (s.IsCurrent(p) && Eligible(p))
		{
			senses[sensor] = p.Handle;
		}
		else
		{
			senses.Remove(sensor);
		}
	}

	internal void Refresh(object sensor, PlayerSlot p, Action refresh)
	{
		if (!NeedsRefresh(sensor, p) || !s.IsCurrent(p) || !Eligible(p))
		{
			return;
		}
		ActorHandle handle = p.Handle;
		using (s.Context.Enter(p, targetSelection: true))
		{
			refresh();
			if (handle == p.Handle)
			{
				Refreshed(sensor, p);
			}
			else
			{
				senses.Remove(sensor);
			}
		}
	}

	internal PlayerSlot? Select(object root, Vector3 point, int frame)
	{
		if (targets.TryGetValue(root, out var value) && value.Frame == frame && Valid(value))
		{
			return value.Player;
		}
		PlayerSlot playerSlot = null;
		float num = float.PositiveInfinity;
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot2 in slots)
		{
			if (Eligible(playerSlot2))
			{
				float sqrMagnitude = (position(playerSlot2) - point).sqrMagnitude;
				if (!float.IsNaN(sqrMagnitude) && !float.IsInfinity(sqrMagnitude) && sqrMagnitude < num)
				{
					num = sqrMagnitude;
					playerSlot = playerSlot2;
				}
			}
		}
		if (Valid(value) && (position(value.Player) - point).sqrMagnitude <= num * 1.35f + 1f)
		{
			playerSlot = value.Player;
		}
		if (playerSlot != null)
		{
			targets[root] = new Target
			{
				Player = playerSlot,
				Handle = playerSlot.Handle,
				Frame = frame
			};
		}
		else
		{
			targets.Remove(root);
		}
		return playerSlot;
	}

	private bool Eligible(PlayerSlot p)
	{
		return PartySwitches.Eligible(s, p);
	}

	private bool Valid(Target t)
	{
		if (t.Player != null && t.Player.Handle == t.Handle && s.IsCurrent(t.Player))
		{
			return Eligible(t.Player);
		}
		return false;
	}

	internal void Clear()
	{
		roots.Clear();
		targets.Clear();
		senses.Clear();
	}
}
