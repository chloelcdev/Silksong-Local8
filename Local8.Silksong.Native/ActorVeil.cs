using System;
using System.Collections.Generic;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class ActorVeil : RescueVeil
{
	private readonly Renderer[] renderers;

	private readonly Collider2D[] colliders;

	private readonly bool[] rendered;

	private readonly bool[] collided;

	private readonly GameObject body;

	internal ActorVeil(GameObject body)
	{
		this.body = body;
		renderers = body.GetComponentsInChildren<Renderer>(includeInactive: true);
		colliders = body.GetComponentsInChildren<Collider2D>(includeInactive: true);
		rendered = new bool[renderers.Length];
		collided = new bool[colliders.Length];
		for (int i = 0; i < renderers.Length; i++)
		{
			rendered[i] = renderers[i].enabled;
		}
		for (int j = 0; j < colliders.Length; j++)
		{
			collided[j] = colliders[j].enabled;
		}
	}

	internal override void Hide()
	{
		MovementDiagnostics.Veil(body, hidden: true);
		Renderer[] array = renderers;
		foreach (Renderer renderer in array)
		{
			if ((bool)renderer)
			{
				renderer.enabled = false;
			}
		}
		Collider2D[] array2 = colliders;
		foreach (Collider2D collider2D in array2)
		{
			if ((bool)collider2D)
			{
				collider2D.enabled = false;
			}
		}
	}

	internal override void Restore()
	{
		MovementDiagnostics.Veil(body, hidden: false);
		List<Exception> list = null;
		for (int i = 0; i < renderers.Length; i++)
		{
			try
			{
				if ((bool)renderers[i])
				{
					renderers[i].enabled = rendered[i];
				}
			}
			catch (Exception item)
			{
				(list ?? (list = new List<Exception>())).Add(item);
			}
		}
		for (int j = 0; j < colliders.Length; j++)
		{
			try
			{
				if ((bool)colliders[j])
				{
					colliders[j].enabled = collided[j];
				}
			}
			catch (Exception item2)
			{
				(list ?? (list = new List<Exception>())).Add(item2);
			}
		}
		if (list != null)
		{
			throw new AggregateException("Actor visibility cleanup", list);
		}
	}
}
