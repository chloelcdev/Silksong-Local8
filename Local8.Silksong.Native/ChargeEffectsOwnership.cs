using System.Runtime.CompilerServices;

namespace Local8.Silksong.Native;

internal static class ChargeEffectsOwnership
{
	private sealed class Binding
	{
		internal readonly LocalSession Session;

		internal readonly PlayerSlot Player;

		internal readonly ActorPreparation Identity;

		internal Binding(LocalSession session, PlayerSlot player)
		{
			Session = session;
			Player = player;
			Identity = new ActorPreparation(session, player);
		}
	}

	private static readonly ConditionalWeakTable<HeroChargeEffects, Binding> owners = new ConditionalWeakTable<HeroChargeEffects, Binding>();

	internal static void Bind(LocalSession session, PlayerSlot player, HeroChargeEffects effect)
	{
		owners.Remove(effect);
		owners.Add(effect, new Binding(session, player));
	}

	internal static bool Enter(LocalSession session, HeroChargeEffects effect, out NativeContext.Lease scope)
	{
		scope = default;
		if (!owners.TryGetValue(effect, out Binding value))
		{
			return false;
		}
		if (session != value.Session || !value.Identity.Current || (object)value.Player.Charge != effect)
		{
			return false;
		}
		scope = session.Context.Enter(value.Player);
		return true;
	}

	internal static bool Known(HeroChargeEffects effect)
	{
		Binding value;
		return owners.TryGetValue(effect, out value);
	}
}
