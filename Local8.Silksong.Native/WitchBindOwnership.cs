namespace Local8.Silksong.Native;

internal static class WitchBindOwnership
{
	private static readonly FieldAccess.InstanceField<WitchBindEffects, HeroController?> Hero = FieldAccess.Instance<WitchBindEffects, HeroController>("heroController");

	private static readonly FieldAccess.InstanceField<WitchBindEffects, SpriteFlash?> Flash = FieldAccess.Instance<WitchBindEffects, SpriteFlash>("heroSpriteFlash");

	internal static void Assign(WitchBindEffects effect, HeroController hero, SpriteFlash flash)
	{
		Hero.Set(effect, hero);
		Flash.Set(effect, flash);
	}

	internal static void Bind(LocalSession s, PlayerSlot p, WitchBindEffects effect)
	{
		if (LocalSession.Active != s || !s.IsCurrent(p) || !effect || !p.Hero)
		{
			return;
		}
		ActorMarker componentInParent = effect.GetComponentInParent<ActorMarker>(includeInactive: true);
		if ((bool)componentInParent && componentInParent.Slot == p && !(componentInParent.Handle != p.Handle))
		{
			SpriteFlash component = p.Hero.GetComponent<SpriteFlash>();
			if ((bool)component)
			{
				Assign(effect, p.Hero, component);
			}
		}
	}
}
