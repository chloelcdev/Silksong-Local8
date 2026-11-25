using System;
using System.Collections.Generic;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartyLighting : IDisposable
{
	private readonly struct Snapshot
	{
		internal readonly SpriteRenderer Renderer;

		internal readonly bool Enabled;

		internal readonly Color Color;

		internal Snapshot(SpriteRenderer r)
		{
			Renderer = r;
			Enabled = r.enabled;
			Color = r.color;
		}
	}

	private readonly LocalSession s;

	private bool installed;

	private bool faulted;

	private readonly List<SpriteRenderer>[] layers = new List<SpriteRenderer>[8];

	private readonly List<Snapshot> changed = new List<Snapshot>();

	private static readonly FieldAccess.InstanceField<HeroLight, SpriteRenderer> Light = FieldAccess.Instance<HeroLight, SpriteRenderer>("spriteRenderer");

	private static readonly FieldAccess.InstanceField<CharacterLightDust, SpriteRenderer> Foreground = FieldAccess.Instance<CharacterLightDust, SpriteRenderer>("fgSprite");

	private static readonly FieldAccess.InstanceField<CharacterLightDust, SpriteRenderer> Background = FieldAccess.Instance<CharacterLightDust, SpriteRenderer>("bgSprite");

	internal PartyLighting(LocalSession s)
	{
		this.s = s;
		for (int i = 0; i < 8; i++)
		{
			layers[i] = new List<SpriteRenderer>(4);
		}
	}

	internal void Install()
	{
		if (!installed)
		{
			installed = true;
			Camera.onPreCull = (Camera.CameraCallback)Delegate.Combine(Camera.onPreCull, new Camera.CameraCallback(Before));
			Camera.onPostRender = (Camera.CameraCallback)Delegate.Combine(Camera.onPostRender, new Camera.CameraCallback(After));
		}
	}

	internal void Register(PlayerSlot p)
	{
		layers[p.Index].Clear();
		if ((bool)p.Hero)
		{
			if ((bool)p.Hero.heroLight)
			{
				Add(Light.Get(p.Hero.heroLight));
			}
			CharacterLightDust component = p.Hero.GetComponent<CharacterLightDust>();
			if ((bool)component)
			{
				Add(Foreground.Get(component));
				Add(Background.Get(component));
			}
		}
		void Add(SpriteRenderer? r)
		{
			if ((bool)r && (p.Index == 0 || r.transform.IsChildOf(p.Hero.transform)) && !layers[p.Index].Contains(r))
			{
				layers[p.Index].Add(r);
			}
		}
	}

	private void Before(Camera camera)
	{
		GameCameras cameras = NativeSceneObjects.Cameras;
		if (!cameras || camera != cameras.mainCamera)
		{
			if (!cameras)
			{
				Restore();
			}
			return;
		}
		Restore();
		if (faulted || !s.Bound || !s.RoomReady || s.Count < 2)
		{
			return;
		}
		try
		{
			int num = 0;
			int num2 = -1;
			bool flag = Available(s.Primary);
			PlayerSlot[] slots = s.Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				if (Available(playerSlot))
				{
					if (flag)
					{
						num2 = 0;
					}
					else if (num == 0)
					{
						num2 = playerSlot.Index;
					}
					num++;
				}
			}
			float num3 = 1f / (float)Math.Max(1, num);
			slots = s.Slots;
			foreach (PlayerSlot playerSlot2 in slots)
			{
				if (!playerSlot2.Ready || !playerSlot2.Hero)
				{
					continue;
				}
				foreach (SpriteRenderer item in layers[playerSlot2.Index])
				{
					if (!item || !item.enabled || !item.gameObject.activeInHierarchy)
					{
						continue;
					}
					if (!Available(playerSlot2))
					{
						Hide(item);
					}
					else if (s.Settings.Lighting.Value == 0)
					{
						if (playerSlot2.Index != num2)
						{
							Hide(item);
						}
					}
					else
					{
						changed.Add(new Snapshot(item));
						Color color = item.color;
						color.a *= num3;
						item.color = color;
					}
				}
			}
		}
		catch (Exception ex)
		{
			Restore();
			faulted = true;
			s.Status = "Iluminación compartida suspendida: " + ex.Message;
		}
		bool Available(PlayerSlot p)
		{
			if (p.Alive && p.Connected && !p.Suspended && !p.WaitingForExit)
			{
				return !s.Rescue.IsGhost(p);
			}
			return false;
		}
	}

	private void Hide(SpriteRenderer r)
	{
		changed.Add(new Snapshot(r));
		r.enabled = false;
	}

	private void After(Camera camera)
	{
		GameCameras cameras = NativeSceneObjects.Cameras;
		if (!cameras || camera == cameras.mainCamera)
		{
			Restore();
		}
	}

	private void Restore()
	{
		foreach (Snapshot item in changed)
		{
			if ((bool)item.Renderer)
			{
				item.Renderer.enabled = item.Enabled;
				item.Renderer.color = item.Color;
			}
		}
		changed.Clear();
	}

	internal void Retire(PlayerSlot p)
	{
		Restore();
		if (p.Index != 0 && (bool)p.Hero && (bool)p.Hero.heroLight && s.Resolve(p.Hero.heroLight) == p)
		{
			p.Hero.heroLight.Reattach();
		}
		layers[p.Index].Clear();
	}

	internal void Reset()
	{
		Restore();
		faulted = false;
		List<SpriteRenderer>[] array = layers;
		for (int i = 0; i < array.Length; i++)
		{
			array[i].Clear();
		}
	}

	internal object SnapshotStatus()
	{
		return new
		{
			mode = ((s.Settings.Lighting.Value == 0) ? "shared-primary" : "divided"),
			ambientRenderers = CountLayers(),
			pendingRenderLeases = changed.Count,
			suspended = faulted
		};
	}

	private int CountLayers()
	{
		int num = 0;
		List<SpriteRenderer>[] array = layers;
		foreach (List<SpriteRenderer> list in array)
		{
			num += list.Count;
		}
		return num;
	}

	public void Dispose()
	{
		if (installed)
		{
			Camera.onPreCull = (Camera.CameraCallback)Delegate.Remove(Camera.onPreCull, new Camera.CameraCallback(Before));
			Camera.onPostRender = (Camera.CameraCallback)Delegate.Remove(Camera.onPostRender, new Camera.CameraCallback(After));
			installed = false;
		}
		Reset();
	}
}
