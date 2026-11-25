using System;
using System.Reflection;
using TeamCherry.SharedUtils;
using UnityEngine;

namespace Local8.Silksong.Native;

internal static class ParticleScaleLifecycle
{
	private sealed class NativeBackend : ParticleScaleBackend
	{
		internal override bool Alive(UnityEngine.Object? value)
		{
			return value;
		}

		internal override GameObject? Parent(SetParticleScale effect)
		{
			Transform parent = effect.transform.parent;
			int num = (Grand.Get(effect) ? 2 : ((!Great.Get(effect)) ? 1 : 3));
			for (int i = 1; i < num; i++)
			{
				if (!parent)
				{
					break;
				}
				parent = parent.parent;
			}
			if (!parent)
			{
				return null;
			}
			return parent.gameObject;
		}

		internal override Rigidbody2D? Body(SetParticleScale effect)
		{
			return effect.GetComponentInParent<Rigidbody2D>();
		}
	}

	private static readonly FieldAccess.InstanceField<SetParticleScale, GameObject?> Parent = FieldAccess.Instance<SetParticleScale, GameObject>("parent");

	private static readonly FieldAccess.InstanceField<SetParticleScale, Rigidbody2D?> Body = FieldAccess.Instance<SetParticleScale, Rigidbody2D>("parentBody");

	private static readonly FieldAccess.InstanceField<SetParticleScale, bool> HasParent = FieldAccess.Instance<SetParticleScale, bool>("hasParent");

	private static readonly FieldAccess.InstanceField<SetParticleScale, bool> HasBody = FieldAccess.Instance<SetParticleScale, bool>("hasParentBody");

	private static readonly FieldAccess.InstanceField<SetParticleScale, bool> Started = FieldAccess.Instance<SetParticleScale, bool>("started");

	private static readonly FieldAccess.InstanceField<SetParticleScale, bool> Unparented = FieldAccess.Instance<SetParticleScale, bool>("unparented");

	private static readonly FieldAccess.InstanceField<SetParticleScale, bool> Grand = FieldAccess.Instance<SetParticleScale, bool>("grandParent");

	private static readonly FieldAccess.InstanceField<SetParticleScale, bool> Great = FieldAccess.Instance<SetParticleScale, bool>("greatGrandParent");

	private static readonly FieldAccess.StaticField<SetParticleScaleCallbackHooks?> Hooks = FieldAccess.Static<SetParticleScaleCallbackHooks>(typeof(ComponentSingleton<SetParticleScaleCallbackHooks>), "s_Instance");

	private static readonly MethodInfo Update = typeof(SetParticleScale).GetMethod("OnUpdate", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

	private static readonly ParticleScaleBackend Native = new NativeBackend();

	internal static int Repaired { get; private set; }

	internal static int Removed { get; private set; }

	internal static bool Refresh(SetParticleScale effect, bool enabled, ParticleScaleBackend? backend = null)
	{
		if (backend == null)
		{
			backend = Native;
		}
		if (enabled && !Started.Get(effect))
		{
			return false;
		}
		bool num = enabled || (HasParent.Get(effect) && !backend.Alive(Parent.Get(effect)));
		bool flag = enabled || (HasBody.Get(effect) && !backend.Alive(Body.Get(effect)));
		if (num)
		{
			GameObject value = backend.Parent(effect);
			Parent.Set(effect, value);
			HasParent.Set(effect, backend.Alive(value));
		}
		if (flag)
		{
			Rigidbody2D value2 = backend.Body(effect);
			Body.Set(effect, value2);
			HasBody.Set(effect, backend.Alive(value2));
		}
		if (enabled)
		{
			Unparented.Set(effect, value: false);
		}
		if (num | flag)
		{
			Repaired++;
		}
		return num | flag;
	}

	internal static void RemoveDead(SetParticleScale effect)
	{
		SetParticleScaleCallbackHooks setParticleScaleCallbackHooks = Hooks.Get();
		if ((bool)setParticleScaleCallbackHooks)
		{
			Unsubscribe(setParticleScaleCallbackHooks, effect);
		}
	}

	internal static void Unsubscribe(SetParticleScaleCallbackHooks hooks, SetParticleScale effect)
	{
		hooks.OnUpdate -= (Action)Delegate.CreateDelegate(typeof(Action), effect, Update);
		Removed++;
	}
}
