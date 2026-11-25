using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartyNailClashes
{
	private sealed class NativeBackend : NailClashBackend
	{
		private readonly LocalSession s;

		internal NativeBackend(LocalSession s)
		{
			this.s = s;
		}

		internal override bool Read(object contact, out AlliedSlash slash)
		{
			slash = default;
			GameObject gameObject2;
			if (!(contact is GameObject gameObject))
			{
				if (!(contact is Component component) || !component)
				{
					goto IL_0049;
				}
				gameObject2 = component.gameObject;
			}
			else
			{
				if (!gameObject)
				{
					goto IL_0049;
				}
				gameObject2 = gameObject;
			}
			goto IL_004c;
			IL_0049:
			gameObject2 = null;
			goto IL_004c;
			IL_004c:
			GameObject gameObject3 = gameObject2;
			if (!gameObject3)
			{
				return false;
			}
			NailAttackBase componentInParent = gameObject3.GetComponentInParent<NailAttackBase>();
			if (!componentInParent)
			{
				return false;
			}
			PlayerSlot playerSlot = s.Resolve(componentInParent);
			if (playerSlot == null || s.Resolve(gameObject3) != playerSlot)
			{
				return false;
			}
			ActorPreparation identity = new ActorPreparation(s, playerSlot);
			DamageEnemies damageEnemies = gameObject3.GetComponent<DamageEnemies>();
			if (!damageEnemies)
			{
				damageEnemies = componentInParent.EnemyDamager;
			}
			if (!damageEnemies || damageEnemies.CircleDirection)
			{
				return false;
			}
			float direction = damageEnemies.GetDirection();
			slash = new AlliedSlash(playerSlot, identity, componentInParent, damageEnemies, direction, componentInParent.IsDamagerActive && damageEnemies.isActiveAndEnabled);
			return true;
		}

		internal override bool Current(AlliedSlash slash)
		{
			if (slash.Attack is NailAttackBase nailAttackBase && (bool)nailAttackBase && nailAttackBase.IsDamagerActive && slash.Damager is DamageEnemies damageEnemies && (bool)damageEnemies && damageEnemies.isActiveAndEnabled && s.Resolve(nailAttackBase) == slash.Player)
			{
				return s.Resolve(damageEnemies) == slash.Player;
			}
			return false;
		}
	}

	private readonly LocalSession s;

	private readonly NailClashBackend backend;

	private int reports;

	internal PartyNailClashes(LocalSession s, NailClashBackend? backend = null)
	{
		this.s = s;
		this.backend = backend ?? new NativeBackend(s);
	}

	private bool Ready(AlliedSlash a)
	{
		if (a.Identity.Current && a.Active && a.Player.Requested && a.Player.Ready && a.Player.Connected && !a.Player.Suspended && !a.Player.Down && !a.Player.WaitingForExit)
		{
			return a.Player.Data.health > 0;
		}
		return false;
	}

	internal bool Block(object source, object target)
	{
		if (!backend.Read(source, out var slash) || !backend.Read(target, out var slash2) || slash.Player == slash2.Player)
		{
			return false;
		}
		if (!Ready(slash) || !Ready(slash2) || !backend.Current(slash) || !backend.Current(slash2) || !Ready(slash) || !Ready(slash2))
		{
			return true;
		}
		if (!PartyMath.Finite(slash.Direction) || !PartyMath.Finite(slash2.Direction))
		{
			return true;
		}
		if (DirectionUtils.GetCardinalDirection(slash.Direction) != DirectionUtils.GetCardinalDirection(slash2.Direction))
		{
			return false;
		}
		if (s.FlowDiagnosticsEnabled && reports++ < 32)
		{
			s.ReportFlow("clash", "same-direction cancelled vs P" + (slash2.Player.Index + 1) + " angles=" + slash.Direction + "," + slash2.Direction + " generation=" + slash.Player.Handle.Generation + "," + slash2.Player.Handle.Generation, slash.Player.Index + 1);
		}
		return true;
	}
}
