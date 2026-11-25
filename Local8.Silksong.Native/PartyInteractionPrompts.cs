using System;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartyInteractionPrompts
{
	private sealed class Entry
	{
		internal PlayerSlot Player;

		internal ActorHandle Handle;

		internal HeroController Hero;

		internal InteractableBase Source;

		internal InteractionPromptView? View;

		internal bool Ending;

		internal bool Stepping;
	}

	private sealed class NativeBackend : InteractionPromptBackend
	{
		private readonly LocalSession s;

		private static readonly FieldAccess.InstanceField<InteractManager, PromptMarker?> Prefab = FieldAccess.Instance<InteractManager, PromptMarker>("interactPromptPrefab");

		internal NativeBackend(LocalSession s)
		{
			this.s = s;
		}

		internal override bool Allowed(PlayerSlot p)
		{
			if (!p.Alive)
			{
				return false;
			}
			using (s.Context.Enter(p))
			{
				return InteractManager.CanInteract && p.Hero.CanInteract();
			}
		}

		internal override InteractableBase? Select(PlayerSlot p)
		{
			using (s.Context.Enter(p))
			{
				return s.Interactions.Select(p);
			}
		}

		internal override InteractionPromptView? Create(PlayerSlot p, InteractableBase source)
		{
			InteractManager unsafeInstance = ManagerSingleton<InteractManager>.UnsafeInstance;
			if (!unsafeInstance)
			{
				return null;
			}
			PromptMarker promptMarker = Prefab.Get(unsafeInstance);
			if (!promptMarker)
			{
				return null;
			}
			using (s.Context.Enter(s.Primary, targetSelection: true))
			{
				PromptMarker promptMarker2 = promptMarker.Spawn();
				if (!promptMarker2)
				{
					return null;
				}
				NativeView nativeView = null;
				try
				{
					InteractionPromptTag interactionPromptTag = promptMarker2.gameObject.GetComponent<InteractionPromptTag>() ?? promptMarker2.gameObject.AddComponent<InteractionPromptTag>();
					nativeView = (NativeView)(interactionPromptTag.Token = new NativeView(s, promptMarker2, interactionPromptTag));
					promptMarker2.SetLabel(source.InteractLabelDisplay);
					promptMarker2.SetOwner(p.Hero.gameObject);
					promptMarker2.SetFollowing(p.Hero.transform, Vector3.up * 2f);
					return nativeView;
				}
				catch (Exception ex)
				{
					try
					{
						if (nativeView != null)
						{
							nativeView.Release();
						}
						else
						{
							promptMarker2.gameObject.Recycle();
						}
					}
					catch (Exception ex2)
					{
						throw new AggregateException("Guest interaction prompt creation cleanup", ex, ex2);
					}
					throw;
				}
			}
		}
	}

	private sealed class NativeView : InteractionPromptView
	{
		private readonly LocalSession s;

		private readonly PromptMarker marker;

		private readonly InteractionPromptTag tag;

		private bool shown;

		internal override bool Current
		{
			get
			{
				if ((bool)marker && (bool)tag && tag.Token == this)
				{
					if (shown)
					{
						return marker.IsVisible;
					}
					return true;
				}
				return false;
			}
		}

		internal NativeView(LocalSession s, PromptMarker marker, InteractionPromptTag tag)
		{
			this.s = s;
			this.marker = marker;
			this.tag = tag;
		}

		internal override void Show()
		{
			if (!Current)
			{
				return;
			}
			using (s.Context.Enter(s.Primary, targetSelection: true))
			{
				marker.Show();
				shown = true;
			}
		}

		internal override void Release()
		{
			if (!marker || !tag || tag.Token != this)
			{
				return;
			}
			tag.Token = null;
			using (s.Context.Enter(s.Primary, targetSelection: true))
			{
				if (!shown)
				{
					marker.gameObject.Recycle();
				}
				else
				{
					if (!marker.IsVisible)
					{
						return;
					}
					try
					{
						marker.Hide();
						return;
					}
					catch (Exception ex)
					{
						try
						{
							marker.gameObject.Recycle();
						}
						catch (Exception ex2)
						{
							throw new AggregateException("Guest interaction prompt release cleanup", ex, ex2);
						}
						throw;
					}
				}
			}
		}
	}

	private readonly LocalSession s;

	private readonly InteractionPromptBackend backend;

	private readonly Entry?[] entries = new Entry[8];

	private readonly float[] retryAt = new float[8];

	private bool updating;

	private int clearing;

	private long version;

	internal string LastError = "";

	internal int Count
	{
		get
		{
			int num = 0;
			for (int i = 1; i < 8; i++)
			{
				Entry entry = entries[i];
				if (entry != null && !entry.Ending && Current(entry))
				{
					InteractionPromptView? view = entry.View;
					if (view != null && view.Current)
					{
						num++;
					}
				}
			}
			return num;
		}
	}

	internal PartyInteractionPrompts(LocalSession s)
		: this(s, new NativeBackend(s))
	{
	}

	internal PartyInteractionPrompts(LocalSession s, InteractionPromptBackend backend)
	{
		this.s = s;
		this.backend = backend;
	}

	private bool Current(Entry e)
	{
		if (e.Handle == e.Player.Handle && (object)e.Hero == e.Player.Hero)
		{
			return s.IsCurrent(e.Player);
		}
		return false;
	}

	private bool Registered(Entry e)
	{
		if (!e.Ending && entries[e.Player.Index] == e)
		{
			return Current(e);
		}
		return false;
	}

	private bool Eligible(PlayerSlot p)
	{
		if (p.Index > 0 && s.InteractionRouting.Available(p) && !s.InteractionRouting.Busy && !s.Rescue.IsGhost(p))
		{
			PartyTransports transports = s.Transports;
			if (transports == null)
			{
				return true;
			}
			return !transports.Has(p);
		}
		return false;
	}

	private bool Selected(Entry e)
	{
		if (!Registered(e) || !Eligible(e.Player) || !backend.Allowed(e.Player) || !Registered(e) || !Eligible(e.Player))
		{
			return false;
		}
		if ((object)backend.Select(e.Player) == e.Source && Registered(e))
		{
			return Eligible(e.Player);
		}
		return false;
	}

	internal void Tick()
	{
		Tick(s.GameplayAllowed && s.Settings.GuestInteractionPrompts.Value, Time.unscaledTime);
	}

	internal void Tick(bool allowed, float now)
	{
		if (updating || clearing > 0)
		{
			return;
		}
		updating = true;
		long num = version;
		try
		{
			for (int i = 1; i < 8; i++)
			{
				if (version != num)
				{
					break;
				}
				PlayerSlot playerSlot = s.Slots[i];
				try
				{
					InteractableBase interactableBase;
					Entry entry;
					if (!allowed || !Eligible(playerSlot))
					{
						Retire(playerSlot);
					}
					else
					{
						if (!PartyMath.Finite(now) || now < retryAt[i])
						{
							continue;
						}
						bool flag = backend.Allowed(playerSlot);
						if (version != num)
						{
							break;
						}
						interactableBase = (flag ? backend.Select(playerSlot) : null);
						if (version != num)
						{
							break;
						}
						if (!Eligible(playerSlot))
						{
							Retire(playerSlot);
							continue;
						}
						entry = entries[i];
						if (entry != null)
						{
							if (Registered(entry) && (object)entry.Source == interactableBase)
							{
								InteractionPromptView? view = entry.View;
								if (view != null && view.Current)
								{
									goto IL_00fe;
								}
							}
							Release(entry);
							entry = null;
						}
						goto IL_00fe;
					}
					goto end_IL_0035;
					IL_00fe:
					if ((object)interactableBase == null || entry != null)
					{
						continue;
					}
					entry = new Entry
					{
						Player = playerSlot,
						Handle = playerSlot.Handle,
						Hero = playerSlot.Hero,
						Source = interactableBase
					};
					entries[i] = entry;
					entry.Stepping = true;
					try
					{
						entry.View = backend.Create(playerSlot, interactableBase);
						if (entry.View == null)
						{
							Release(entry);
							retryAt[i] = now + 1f;
							continue;
						}
						if (!Selected(entry))
						{
							Release(entry);
							continue;
						}
						InteractionPromptView view2 = entry.View;
						view2.Show();
						if (!Selected(entry) || !view2.Current)
						{
							Release(entry);
						}
					}
					finally
					{
						entry.Stepping = false;
						if (entry.Ending)
						{
							Release(entry);
						}
					}
					end_IL_0035:;
				}
				catch (Exception ex)
				{
					LastError = ex.ToString();
					retryAt[i] = (PartyMath.Finite(now) ? (now + 3f) : 0f);
					try
					{
						Retire(playerSlot);
					}
					catch (Exception ex2)
					{
						LastError = LastError + "\nCleanup: " + ex2;
					}
				}
			}
		}
		finally
		{
			updating = false;
		}
	}

	private void Release(Entry e)
	{
		e.Ending = true;
		if (entries[e.Player.Index] == e)
		{
			entries[e.Player.Index] = null;
		}
		if (!e.Stepping)
		{
			InteractionPromptView? view = e.View;
			e.View = null;
			view?.Release();
		}
	}

	internal void Retire(PlayerSlot p)
	{
		Entry entry = entries[p.Index];
		if (entry != null)
		{
			Release(entry);
		}
	}

	internal void Clear()
	{
		clearing++;
		version++;
		try
		{
			PlayerSlot[] slots = s.Slots;
			foreach (PlayerSlot p in slots)
			{
				try
				{
					Retire(p);
				}
				catch (Exception ex)
				{
					LastError = ex.ToString();
				}
			}
		}
		finally
		{
			Array.Clear(retryAt, 0, 8);
			clearing--;
		}
	}

	internal object Snapshot()
	{
		return new
		{
			visible = Count,
			error = LastError
		};
	}
}
