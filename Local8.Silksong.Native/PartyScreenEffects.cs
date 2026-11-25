using System;
using System.Collections.Generic;
using TeamCherry.NestedFadeGroup;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartyScreenEffects : IDisposable
{
	private sealed class Frame
	{
		internal object? Camera;

		internal readonly List<object> Hidden = new List<object>(32);
	}

	private sealed class NativeBackend : ScreenEffectsBackend
	{
		private readonly LocalSession s;

		private readonly List<Renderer>[] masks = new List<Renderer>[8];

		private readonly List<object> overlays = new List<object>(24);

		private readonly List<object> all = new List<object>(32);

		private StatusVignette? status;

		private bool dirty = true;

		private static readonly FieldAccess.StaticField<StatusVignette?> Status = FieldAccess.Static<StatusVignette>(typeof(StatusVignette), "_instance");

		private static readonly FieldAccess.InstanceField<StatusVignette, Animator[]> Vignettes = FieldAccess.Instance<StatusVignette, Animator[]>("vignettes");

		private static readonly FieldAccess.InstanceField<StatusVignette, NestedFadeGroupBase?> Frost = FieldAccess.Instance<StatusVignette, NestedFadeGroupBase>("frostVignetteFadeGroup");

		private static readonly FieldAccess.InstanceField<HeroLight, Transform?> LightMask = FieldAccess.Instance<HeroLight, Transform>("vignette");

		private static readonly FieldAccess.InstanceField<HeroLight, SpriteRenderer?> LightDonut = FieldAccess.Instance<HeroLight, SpriteRenderer>("heroLightDonut");

		internal override bool Shared
		{
			get
			{
				GameCameras silentInstance = GameCameras.SilentInstance;
				if (LocalSession.Active != s || !s.Bound || !s.Manager || !silentInstance || silentInstance.IsInCinematic || !s.Manager.IsGameplayScene())
				{
					return false;
				}
				PlayerSlot[] slots = s.Slots;
				foreach (PlayerSlot playerSlot in slots)
				{
					if (playerSlot.Index > 0 && playerSlot.Requested && playerSlot.Connected)
					{
						return true;
					}
				}
				return false;
			}
		}

		internal override IReadOnlyList<object> Renderers
		{
			get
			{
				StatusVignette statusVignette = Status.Get();
				if ((object)status != statusVignette)
				{
					status = statusVignette;
					overlays.Clear();
					dirty = true;
					if ((bool)statusVignette)
					{
						Animator[] array = Vignettes.Get(statusVignette);
						if (array != null)
						{
							Animator[] array2 = array;
							foreach (Animator source in array2)
							{
								Add(source);
							}
						}
						Add(Frost.Get(statusVignette));
					}
				}
				if (dirty)
				{
					all.Clear();
					List<Renderer>[] array3 = masks;
					for (int i = 0; i < array3.Length; i++)
					{
						foreach (Renderer item in array3[i])
						{
							if ((bool)item && !all.Contains(item))
							{
								all.Add(item);
							}
						}
					}
					foreach (object overlay in overlays)
					{
						if (!all.Contains(overlay))
						{
							all.Add(overlay);
						}
					}
					dirty = false;
				}
				return all;
				void Add(Component? component)
				{
					if ((bool)component)
					{
						Renderer[] componentsInChildren = component.GetComponentsInChildren<Renderer>(includeInactive: true);
						foreach (Renderer renderer in componentsInChildren)
						{
							if ((bool)renderer && !overlays.Contains(renderer))
							{
								overlays.Add(renderer);
							}
						}
					}
				}
			}
		}

		internal NativeBackend(LocalSession s)
		{
			this.s = s;
			for (int i = 0; i < masks.Length; i++)
			{
				masks[i] = new List<Renderer>(4);
			}
		}

		internal override bool Target(object camera)
		{
			GameCameras silentInstance = GameCameras.SilentInstance;
			if ((bool)silentInstance)
			{
				if (camera != silentInstance.mainCamera)
				{
					return camera == silentInstance.hudCamera;
				}
				return true;
			}
			return false;
		}

		internal override bool Alive(object renderer)
		{
			if (renderer is Renderer renderer2)
			{
				return renderer2;
			}
			return false;
		}

		internal override bool Enabled(object renderer)
		{
			return ((Renderer)renderer).enabled;
		}

		internal override void Enable(object renderer, bool enabled)
		{
			((Renderer)renderer).enabled = enabled;
		}

		internal override void Register(PlayerSlot p)
		{
			List<Renderer> list = masks[p.Index];
			list.Clear();
			dirty = true;
			if (!p.Hero)
			{
				return;
			}
			if ((bool)p.Hero.vignette && (p.Index == 0 || s.Resolve(p.Hero.vignette) == p))
			{
				list.Add(p.Hero.vignette);
			}
			HeroLight heroLight = p.Hero.heroLight;
			if (!heroLight || (p.Index != 0 && s.Resolve(heroLight) != p))
			{
				return;
			}
			Transform transform = LightMask.Get(heroLight);
			if ((bool)transform && (p.Index == 0 || s.Resolve(transform) == p))
			{
				Renderer[] componentsInChildren = transform.GetComponentsInChildren<Renderer>(includeInactive: true);
				foreach (Renderer renderer in componentsInChildren)
				{
					if ((bool)renderer && !list.Contains(renderer))
					{
						list.Add(renderer);
					}
				}
			}
			SpriteRenderer spriteRenderer = LightDonut.Get(heroLight);
			if ((bool)spriteRenderer && (p.Index == 0 || s.Resolve(spriteRenderer) == p) && !list.Contains(spriteRenderer))
			{
				list.Add(spriteRenderer);
			}
		}

		internal override void Retire(PlayerSlot p)
		{
			masks[p.Index].Clear();
			dirty = true;
		}

		internal override void Clear()
		{
			List<Renderer>[] array = masks;
			for (int i = 0; i < array.Length; i++)
			{
				array[i].Clear();
			}
			overlays.Clear();
			all.Clear();
			status = null;
			dirty = true;
		}
	}

	private readonly LocalSession s;

	private readonly ScreenEffectsBackend backend;

	private readonly Frame[] frames = new Frame[4]
	{
		new Frame(),
		new Frame(),
		new Frame(),
		new Frame()
	};

	private int depth;

	private bool installed;

	private bool faulted;

	internal string LastError = "";

	internal PartyScreenEffects(LocalSession s, ScreenEffectsBackend? backend = null)
	{
		this.s = s;
		this.backend = backend ?? new NativeBackend(s);
	}

	internal void Install()
	{
		if (!installed)
		{
			Camera.onPreCull = (Camera.CameraCallback)Delegate.Combine(Camera.onPreCull, new Camera.CameraCallback(BeforeCamera));
			Camera.onPostRender = (Camera.CameraCallback)Delegate.Combine(Camera.onPostRender, new Camera.CameraCallback(AfterCamera));
			installed = true;
		}
	}

	private void BeforeCamera(Camera camera)
	{
		Render(camera, before: true);
	}

	private void AfterCamera(Camera camera)
	{
		Render(camera, before: false);
	}

	private void Render(Camera camera, bool before)
	{
		try
		{
			if (before)
			{
				Before(camera);
			}
			else
			{
				After(camera);
			}
		}
		catch (Exception ex)
		{
			faulted = true;
			LastError = ex.ToString();
			try
			{
				RestoreAll();
			}
			catch (Exception ex2)
			{
				LastError = LastError + "\n" + ex2;
			}
			s.Status = "No se pudieron restaurar los efectos de pantalla. Captura un informe desde F8.";
		}
	}

	internal void Before(object camera)
	{
		if (!backend.Target(camera))
		{
			return;
		}
		After(camera);
		if (!backend.Shared)
		{
			RestoreAll();
		}
		else
		{
			if (faulted || depth == frames.Length)
			{
				return;
			}
			Frame frame = frames[depth++];
			frame.Camera = camera;
			IReadOnlyList<object> renderers = backend.Renderers;
			for (int i = 0; i < renderers.Count; i++)
			{
				object obj = renderers[i];
				if (backend.Alive(obj) && backend.Enabled(obj))
				{
					frame.Hidden.Add(obj);
					backend.Enable(obj, enabled: false);
				}
			}
		}
	}

	internal void After(object camera)
	{
		int num = -1;
		for (int num2 = depth - 1; num2 >= 0; num2--)
		{
			if (frames[num2].Camera == camera)
			{
				num = num2;
				break;
			}
		}
		if (num >= 0)
		{
			RestoreFrom(num);
		}
	}

	private void RestoreFrom(int first)
	{
		List<Exception> list = null;
		for (int num = depth - 1; num >= first; num--)
		{
			Frame frame = frames[num];
			for (int num2 = frame.Hidden.Count - 1; num2 >= 0; num2--)
			{
				object renderer = frame.Hidden[num2];
				try
				{
					if (backend.Alive(renderer) && !backend.Enabled(renderer))
					{
						backend.Enable(renderer, enabled: true);
					}
					frame.Hidden.RemoveAt(num2);
				}
				catch (Exception item)
				{
					(list ?? (list = new List<Exception>())).Add(item);
				}
			}
			if (frame.Hidden.Count == 0)
			{
				frame.Camera = null;
			}
		}
		while (depth > 0 && frames[depth - 1].Camera == null)
		{
			depth--;
		}
		if (list != null)
		{
			throw new AggregateException("Shared screen render restoration", list);
		}
	}

	private void RestoreAll()
	{
		RestoreFrom(0);
	}

	internal void Register(PlayerSlot p)
	{
		RestoreAll();
		backend.Register(p);
	}

	internal void Retire(PlayerSlot p)
	{
		RestoreAll();
		backend.Retire(p);
	}

	internal void Reset()
	{
		RestoreAll();
		backend.Clear();
		faulted = false;
		LastError = "";
	}

	internal object Snapshot()
	{
		return new
		{
			renderFrames = depth,
			suspended = faulted,
			error = LastError,
			policy = "co-op: no personal darkness or screen status overlays; native body feedback and world fades retained"
		};
	}

	public void Dispose()
	{
		if (installed)
		{
			Camera.onPreCull = (Camera.CameraCallback)Delegate.Remove(Camera.onPreCull, new Camera.CameraCallback(BeforeCamera));
			Camera.onPostRender = (Camera.CameraCallback)Delegate.Remove(Camera.onPostRender, new Camera.CameraCallback(AfterCamera));
			installed = false;
		}
		Reset();
	}
}
