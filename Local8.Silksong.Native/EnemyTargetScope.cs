using System;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal readonly struct EnemyTargetScope : IDisposable
{
	private static readonly FieldAccess.InstanceField<Walker, HeroController?> WalkerHero = FieldAccess.Instance<Walker, HeroController>("hero");

	private static readonly FieldAccess.InstanceField<WalkerV2, Transform?> WalkerTransform = FieldAccess.Instance<WalkerV2, Transform>("hero");

	private readonly Component? host;

	private readonly UnityEngine.Object? previous;

	private readonly UnityEngine.Object? assigned;

	private readonly NativeContext.Lease context;

	internal readonly PlayerSlot? Player;

	internal readonly ActorHandle Handle;

	internal Component? Host => host;

	internal EnemyTargetScope(LocalSession s, Component host, PlayerSlot player)
	{
		this.host = host;
		Player = player;
		Handle = player.Handle;
		context = s.Context.Enter(player, targetSelection: true);
		previous = null;
		assigned = null;
		try
		{
			if (host is Walker instance)
			{
				previous = WalkerHero.Get(instance);
				assigned = player.Hero;
				WalkerHero.Set(instance, player.Hero);
			}
			else if (host is WalkerV2 instance2)
			{
				previous = WalkerTransform.Get(instance2);
				assigned = player.Hero.transform;
				WalkerTransform.Set(instance2, (Transform)assigned);
			}
		}
		catch
		{
			context.Dispose();
			throw;
		}
	}

	public void Dispose()
	{
		try
		{
			if (host is Walker instance && (object)WalkerHero.Get(instance) == assigned)
			{
				WalkerHero.Set(instance, (HeroController)previous);
			}
			else if (host is WalkerV2 instance2 && (object)WalkerTransform.Get(instance2) == assigned)
			{
				WalkerTransform.Set(instance2, (Transform)previous);
			}
		}
		finally
		{
			context.Dispose();
		}
	}
}
