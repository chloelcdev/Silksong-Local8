using System;
using System.Collections.Generic;
using System.Reflection;
using HutongGames.PlayMaker;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class InteractionBodyTargets : IDisposable
{
	private readonly Func<object?, object?> map;

	private readonly List<Action> restore = new List<Action>();

	private readonly HashSet<object> seen = new HashSet<object>(ReferenceComparer<object>.Instance);

	private bool disposed;

	private readonly LocalSession? session;

	internal int Count => restore.Count;

	internal InteractionBodyTargets(Func<object?, object?> map)
	{
		this.map = map;
	}

	internal InteractionBodyTargets(LocalSession s, PlayerSlot p)
		: this((object? value) => Map(s, p, value))
	{
		session = s;
	}

	private static object? Map(LocalSession s, PlayerSlot p, object? value)
	{
		PlayerSlot playerSlot = s.Resolve(value);
		if (playerSlot == null || !s.IsCurrent(playerSlot) || !s.IsCurrent(p))
		{
			return value;
		}
		if (value is HeroController)
		{
			return p.Hero;
		}
		if (value is GameObject gameObject && gameObject == playerSlot.Hero.gameObject)
		{
			return p.Hero.gameObject;
		}
		if (value is Transform transform && transform == playerSlot.Hero.transform)
		{
			return p.Hero.transform;
		}
		if (value is Component component && component.gameObject == playerSlot.Hero.gameObject)
		{
			return p.Hero.GetComponent(component.GetType());
		}
		return value;
	}

	private object? Replacement(object? value)
	{
		if (value is FsmOwnerDefault { OwnerOption: OwnerDefaultOption.SpecifyGameObject, GameObject: not null } fsmOwnerDefault)
		{
			GameObject value2 = fsmOwnerDefault.GameObject.Value;
			if (!(map(value2) is GameObject gameObject) || (object)value2 == gameObject)
			{
				return value;
			}
			return new FsmOwnerDefault
			{
				OwnerOption = OwnerDefaultOption.SpecifyGameObject,
				GameObject = new FsmGameObject
				{
					Value = gameObject
				}
			};
		}
		if (value is FsmGameObject fsmGameObject)
		{
			if (!(map(fsmGameObject.Value) is GameObject gameObject2) || (object)fsmGameObject.Value == gameObject2)
			{
				return value;
			}
			return new FsmGameObject
			{
				Value = gameObject2
			};
		}
		if (value is FsmObject fsmObject)
		{
			if (!(map(fsmObject.Value) is UnityEngine.Object obj) || (object)fsmObject.Value == obj)
			{
				return value;
			}
			return new FsmObject
			{
				Value = obj
			};
		}
		if (!(value is UnityEngine.Object))
		{
			return value;
		}
		return map(value);
	}

	internal void Bind(Fsm machine)
	{
		if (disposed)
		{
			throw new ObjectDisposedException("InteractionBodyTargets");
		}
		if (!seen.Add(machine) || (session != null && machine.Owner != null && session.Resolve(machine.Owner) != null))
		{
			return;
		}
		FsmState[] array = machine.States ?? Array.Empty<FsmState>();
		for (int i = 0; i < array.Length; i++)
		{
			FsmStateAction[] array2 = array[i].Actions ?? Array.Empty<FsmStateAction>();
			foreach (FsmStateAction action in array2)
			{
				Type type = action.GetType();
				while (type != null && typeof(FsmStateAction).IsAssignableFrom(type))
				{
					FieldInfo[] fields = type.GetFields(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
					foreach (FieldInfo field in fields)
					{
						if (field.IsInitOnly)
						{
							continue;
						}
						object old = field.GetValue(action);
						object next = Replacement(old);
						if (next == null || old == next || !field.FieldType.IsInstanceOfType(next))
						{
							continue;
						}
						field.SetValue(action, next);
						restore.Add(() =>
						{
							if (field.GetValue(action) == next)
							{
								field.SetValue(action, old);
							}
						});
					}
					type = type.BaseType;
				}
			}
		}
	}

	public void Dispose()
	{
		if (!disposed)
		{
			disposed = true;
			for (int num = restore.Count - 1; num >= 0; num--)
			{
				restore[num]();
			}
			restore.Clear();
			seen.Clear();
		}
	}
}
