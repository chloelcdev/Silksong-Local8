using System.Collections.Generic;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class NativeRescueReveal : RescueReveal
{
	private readonly ActorPreparation identity;

	private PartyAppearance.RevealLease? opacity;

	private SpriteFlash? flash;

	private SpriteFlash.FlashHandle handle;

	private bool flashing;

	private static readonly FieldAccess.InstanceField<SpriteFlash, List<SpriteFlash>> Children = FieldAccess.Instance<SpriteFlash, List<SpriteFlash>>("children");

	internal NativeRescueReveal(LocalSession s, PlayerSlot p)
	{
		identity = new ActorPreparation(s, p);
		identity.Require();
		try
		{
			opacity = s.Appearance.BeginReveal(p);
			identity.Require();
			SpriteFlash component = p.Hero.GetComponent<SpriteFlash>();
			if ((bool)component && OwnedGraph(s, p, component))
			{
				flash = component;
				handle = flash.Flash(Color.white, 1f, 0f, 0f, 0.4f, 0f, repeating: true, 1, -100, requireExplicitCancel: true);
				flashing = true;
			}
		}
		catch
		{
			Dispose();
			throw;
		}
	}

	private static bool OwnedGraph(LocalSession s, PlayerSlot p, SpriteFlash source)
	{
		List<SpriteFlash> list = new List<SpriteFlash> { source };
		HashSet<SpriteFlash> hashSet = new HashSet<SpriteFlash>(ReferenceComparer<SpriteFlash>.Instance);
		for (int i = 0; i < list.Count; i++)
		{
			SpriteFlash spriteFlash = list[i];
			if (!spriteFlash || s.Resolve(spriteFlash) != p)
			{
				return false;
			}
			if (!hashSet.Add(spriteFlash))
			{
				continue;
			}
			List<SpriteFlash> list2 = Children.Get(spriteFlash);
			if (list2 == null)
			{
				continue;
			}
			foreach (SpriteFlash item in list2)
			{
				if (list.Count >= 128)
				{
					return false;
				}
				list.Add(item);
			}
		}
		return true;
	}

	internal override void Show(float value)
	{
		if (identity.Current)
		{
			opacity?.Show(value);
		}
		else
		{
			Dispose();
		}
	}

	public override void Dispose()
	{
		try
		{
			opacity?.Dispose();
		}
		finally
		{
			opacity = null;
			if (flashing)
			{
				flashing = false;
				if ((bool)flash)
				{
					flash.CancelRepeatingFlash(handle);
				}
			}
			flash = null;
		}
	}
}
