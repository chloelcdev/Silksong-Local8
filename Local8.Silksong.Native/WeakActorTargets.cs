using System;
using System.Collections.Generic;
using System.Reflection;
using HutongGames.PlayMaker;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class WeakActorTargets : IDisposable
{
	private static readonly Dictionary<Type, FieldInfo[]> fields = new Dictionary<Type, FieldInfo[]>();

	private readonly WeaknessBackend engine;

	private readonly PlayerSlot owner;

	private readonly List<(FsmStateAction action, FieldInfo field, FsmOwnerDefault original)> changes = new List<(FsmStateAction, FieldInfo, FsmOwnerDefault)>();

	private FsmOwnerDefault? pinned;

	internal WeakActorTargets(WeaknessBackend engine, PlayerSlot owner)
	{
		this.engine = engine;
		this.owner = owner;
	}

	internal static object? Stored(FsmOwnerDefault target)
	{
		FsmGameObject gameObject = target.GameObject;
		if (gameObject != null)
		{
			return (gameObject.CastVariable ?? gameObject).RawValue;
		}
		return null;
	}

	internal void Bind(FsmState state)
	{
		FsmStateAction[] array = state.Actions ?? Array.Empty<FsmStateAction>();
		foreach (FsmStateAction fsmStateAction in array)
		{
			if (!fsmStateAction.Enabled)
			{
				continue;
			}
			bool flag = WeakWalkGraph.ControlAction(fsmStateAction);
			if (!flag && !WeakWalkGraph.MovementAction(fsmStateAction))
			{
				continue;
			}
			Type type = fsmStateAction.GetType();
			if (!fields.TryGetValue(type, out FieldInfo[] value))
			{
				value = (fields[type] = Array.FindAll(type.GetFields(BindingFlags.Instance | BindingFlags.Public), (FieldInfo f) => f.FieldType == typeof(FsmOwnerDefault)));
			}
			FieldInfo[] array3 = value;
			foreach (FieldInfo fieldInfo in array3)
			{
				if (!(fieldInfo.GetValue(fsmStateAction) is FsmOwnerDefault fsmOwnerDefault) || fsmOwnerDefault == pinned || fsmOwnerDefault.OwnerOption != OwnerDefaultOption.SpecifyGameObject)
				{
					continue;
				}
				object obj = Stored(fsmOwnerDefault);
				PlayerSlot playerSlot = engine.TargetOwner(obj);
				if (playerSlot == null || obj != engine.Body(playerSlot) || (flag && playerSlot != owner))
				{
					continue;
				}
				GameObject gameObject = engine.Body(owner);
				if ((object)gameObject != null)
				{
					if (pinned == null)
					{
						pinned = new FsmOwnerDefault
						{
							OwnerOption = OwnerDefaultOption.SpecifyGameObject,
							GameObject = new FsmGameObject
							{
								Value = gameObject
							}
						};
					}
					changes.Add((fsmStateAction, fieldInfo, fsmOwnerDefault));
					fieldInfo.SetValue(fsmStateAction, pinned);
				}
			}
		}
	}

	public void Dispose()
	{
		for (int num = changes.Count - 1; num >= 0; num--)
		{
			(FsmStateAction, FieldInfo, FsmOwnerDefault) tuple = changes[num];
			if (tuple.Item2.GetValue(tuple.Item1) == pinned)
			{
				tuple.Item2.SetValue(tuple.Item1, tuple.Item3);
			}
		}
		changes.Clear();
	}
}
