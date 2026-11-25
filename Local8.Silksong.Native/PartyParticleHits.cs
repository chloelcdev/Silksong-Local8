using System;
using System.Collections.Generic;
using Local8.Silksong.Core;
using Local8.Silksong.Diagnostics;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartyParticleHits
{
	private sealed class Emitter
	{
		internal readonly ParticleSystem System;

		internal readonly ParticleSystemColliderQueryMode QueryMode;

		internal readonly List<Collider2D> Added = new List<Collider2D>(7);

		internal Emitter(ParticleSystem system)
		{
			System = system;
			QueryMode = system.trigger.colliderQueryMode;
		}
	}

	private static readonly FieldAccess.InstanceField<HeroController, HeroBox> HeroBoxField = FieldAccess.Instance<HeroController, HeroBox>("heroBox");

	private readonly LocalSession s;

	private readonly Dictionary<ParticleDamageHero, Emitter> emitters = new Dictionary<ParticleDamageHero, Emitter>(ReferenceComparer<ParticleDamageHero>.Instance);

	private readonly List<ParticleDamageHero> retired = new List<ParticleDamageHero>();

	private readonly Collider2D?[] guests = new Collider2D[8];

	private readonly ActorHandle[] handles = new ActorHandle[8];

	private readonly List<ParticleSystem.Particle> particles = new List<ParticleSystem.Particle>(64);

	private int scene = int.MinValue;

	internal PartyParticleHits(LocalSession session)
	{
		s = session;
	}

	internal void Track(ParticleDamageHero source)
	{
		if (!source)
		{
			return;
		}
		if (emitters.TryGetValue(source, out Emitter value))
		{
			Sync(source, value);
			return;
		}
		ParticleSystem component = source.GetComponent<ParticleSystem>();
		if ((bool)component && component.trigger.enabled && component.trigger.enter == ParticleSystemOverlapAction.Callback && component.trigger.colliderCount != 0)
		{
			Emitter emitter = new Emitter(component);
			emitters.Add(source, emitter);
			Sync(source, emitter);
		}
	}

	internal void Tick(int sceneHandle)
	{
		bool flag = false;
		bool flag2 = false;
		for (int i = 1; i < guests.Length; i++)
		{
			PlayerSlot playerSlot = s.Slots[i];
			ActorHandle actorHandle = ((playerSlot.Ready && (bool)playerSlot.Hero && s.IsCurrent(playerSlot)) ? playerSlot.Handle : default(ActorHandle));
			if (actorHandle != handles[i] || (actorHandle != default(ActorHandle) && !guests[i]))
			{
				handles[i] = actorHandle;
				flag = true;
				HeroBox heroBox = ((actorHandle == default(ActorHandle)) ? null : HeroBoxField.Get(playerSlot.Hero));
				guests[i] = (heroBox ? heroBox.GetComponent<Collider2D>() : null);
			}
			if ((bool)guests[i])
			{
				flag2 = true;
			}
		}
		if (flag2 && scene != sceneHandle)
		{
			scene = sceneHandle;
			ParticleDamageHero[] array = UnityEngine.Object.FindObjectsByType<ParticleDamageHero>(FindObjectsInactive.Include, FindObjectsSortMode.None);
			foreach (ParticleDamageHero source in array)
			{
				Track(source);
			}
		}
		if (!flag)
		{
			return;
		}
		retired.Clear();
		foreach (KeyValuePair<ParticleDamageHero, Emitter> emitter in emitters)
		{
			if ((bool)emitter.Key && (bool)emitter.Value.System)
			{
				Sync(emitter.Key, emitter.Value);
			}
			else
			{
				retired.Add(emitter.Key);
			}
		}
		foreach (ParticleDamageHero item in retired)
		{
			emitters.Remove(item);
		}
		retired.Clear();
	}

	private void Sync(ParticleDamageHero source, Emitter emitter)
	{
		try
		{
			ParticleSystem.TriggerModule trigger = emitter.System.trigger;
			for (int num = emitter.Added.Count - 1; num >= 0; num--)
			{
				Collider2D collider2D = emitter.Added[num];
				if (!collider2D || Array.IndexOf(guests, collider2D) < 0)
				{
					Remove(trigger, collider2D);
					emitter.Added.RemoveAt(num);
				}
			}
			for (int i = 1; i < guests.Length; i++)
			{
				Collider2D collider2D2 = guests[i];
				if ((bool)collider2D2 && !Has(trigger, collider2D2))
				{
					trigger.AddCollider(collider2D2);
					if (!Has(trigger, collider2D2))
					{
						throw new InvalidOperationException("Unity did not register a guest collider.");
					}
					if (!emitter.Added.Contains(collider2D2))
					{
						emitter.Added.Add(collider2D2);
					}
				}
			}
			trigger.colliderQueryMode = ((emitter.Added.Count > 0) ? ParticleSystemColliderQueryMode.All : emitter.QueryMode);
		}
		catch (Exception error)
		{
			Report(source, error);
		}
	}

	internal bool Route(ParticleDamageHero source)
	{
		if (!emitters.TryGetValue(source, out Emitter value) || value.Added.Count == 0 || !value.System)
		{
			return false;
		}
		int num = 0;
		try
		{
			particles.Clear();
			int triggerParticles = value.System.GetTriggerParticles(ParticleSystemTriggerEventType.Enter, particles, out var colliderData);
			for (int i = 0; i < triggerParticles; i++)
			{
				int j = 0;
				for (int colliderCount = colliderData.GetColliderCount(i); j < colliderCount; j++)
				{
					Component collider = colliderData.GetCollider(i, j);
					PlayerSlot playerSlot = (collider ? s.Resolve(collider) : null);
					if (playerSlot != null && s.IsCurrent(playerSlot))
					{
						num |= 1 << playerSlot.Index;
					}
				}
			}
			PlayerSlot[] slots = s.Slots;
			foreach (PlayerSlot playerSlot2 in slots)
			{
				if ((num & (1 << playerSlot2.Index)) == 0 || !NativeHooks.ContactAllowed(s, playerSlot2))
				{
					continue;
				}
				using (s.Context.Enter(playerSlot2))
				{
					HeroBox heroBox = HeroBoxField.Get(playerSlot2.Hero);
					if ((bool)heroBox && !HeroBox.Inactive)
					{
						heroBox.CheckForDamage(source.gameObject);
					}
				}
			}
		}
		catch (Exception error)
		{
			Report(source, error);
		}
		finally
		{
			particles.Clear();
		}
		return true;
	}

	private static bool Has(ParticleSystem.TriggerModule trigger, Component value)
	{
		int i = 0;
		for (int colliderCount = trigger.colliderCount; i < colliderCount; i++)
		{
			if ((object)trigger.GetCollider(i) == value)
			{
				return true;
			}
		}
		return false;
	}

	private static void Remove(ParticleSystem.TriggerModule trigger, Component? value)
	{
		for (int num = trigger.colliderCount - 1; num >= 0; num--)
		{
			if ((object)trigger.GetCollider(num) == value)
			{
				trigger.RemoveCollider(num);
				break;
			}
		}
	}

	private void Report(ParticleDamageHero source, Exception error)
	{
		GameplayTrace? trace = s.Trace;
		if (trace != null && trace.Enabled)
		{
			s.Trace.RecordLimited("incoming", 0, "particle/" + source.GetInstanceID(), "particle contact error source=" + source.name + " " + error.GetBaseException().Message);
		}
	}

	internal void Clear()
	{
		Array.Clear(guests, 0, guests.Length);
		Array.Clear(handles, 0, handles.Length);
		foreach (KeyValuePair<ParticleDamageHero, Emitter> emitter in emitters)
		{
			if ((bool)emitter.Key && (bool)emitter.Value.System)
			{
				Sync(emitter.Key, emitter.Value);
			}
		}
		emitters.Clear();
		retired.Clear();
		particles.Clear();
		scene = int.MinValue;
	}
}
