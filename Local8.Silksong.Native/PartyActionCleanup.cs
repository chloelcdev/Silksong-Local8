using System;
using System.Collections.Generic;
using System.Linq;
using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

internal sealed class PartyActionCleanup
{
	private sealed class NativeBackend : ActionCleanupBackend
	{
		private readonly LocalSession session;

		internal NativeBackend(LocalSession session)
		{
			this.session = session;
		}

		internal override void Apply(PlayerSlot player, ActionCleanupPhase phase)
		{
			switch (phase)
			{
			case ActionCleanupPhase.Performance:
				session.Performances.Cancel(player);
				break;
			case ActionCleanupPhase.Attack:
				player.Hero.CancelAttack();
				break;
			case ActionCleanupPhase.Recoil:
				player.Hero.CancelDamageRecoil();
				break;
			case ActionCleanupPhase.Cancellables:
				HeroUtility.CancelCancellables();
				break;
			case ActionCleanupPhase.Crest:
				player.Hero.ResetAllCrestState();
				break;
			default:
				throw new ArgumentOutOfRangeException("phase");
			}
		}
	}

	private readonly LocalSession session;

	private readonly ActionCleanupBackend backend;

	private readonly HashSet<PlayerSlot> active = new HashSet<PlayerSlot>(ReferenceComparer<PlayerSlot>.Instance);

	internal PartyActionCleanup(LocalSession session)
		: this(session, new NativeBackend(session))
	{
	}

	internal PartyActionCleanup(LocalSession session, ActionCleanupBackend backend)
	{
		this.session = session;
		this.backend = backend;
	}

	internal bool IsActive(PlayerSlot player)
	{
		return active.Contains(player);
	}

	internal void Cancel(PlayerSlot player, bool preserveDamage)
	{
		if (!active.Add(player))
		{
			return;
		}
		RoutineErrors routineErrors = default;
		try
		{
			using (session.Context.Enter(player))
			{
				ActorHandle handle = player.Handle;
				HeroController hero = player.Hero;
				PlayerData data = player.Data;
				OwnedRoutine[] array = player.Routines.ToArray();
				bool flag = Current(player, handle, hero, data);
				ActorDamageState actorDamageState = (flag ? new ActorDamageState(session, player) : default(ActorDamageState));
				try
				{
					for (int i = 0; i < 4; i++)
					{
						if (Current(player, handle, hero, data))
						{
							try
							{
								backend.Apply(player, (ActionCleanupPhase)i);
							}
							catch (Exception error)
							{
								routineErrors.Add(error);
							}
						}
					}
					OwnedRoutine[] array2 = array;
					foreach (OwnedRoutine ownedRoutine in array2)
					{
						if (!Current(player, handle, hero, data))
						{
							break;
						}
						try
						{
							ownedRoutine.Dispose();
						}
						catch (Exception error2)
						{
							routineErrors.Add(error2);
						}
					}
					if (Current(player, handle, hero, data))
					{
						try
						{
							backend.Apply(player, ActionCleanupPhase.Crest);
						}
						catch (Exception error3)
						{
							routineErrors.Add(error3);
						}
					}
				}
				finally
				{
					if (preserveDamage & flag)
					{
						try
						{
							actorDamageState.Restore();
						}
						catch (Exception error4)
						{
							routineErrors.Add(error4);
						}
					}
				}
			}
		}
		catch (Exception error5)
		{
			routineErrors.Add(error5);
		}
		finally
		{
			active.Remove(player);
		}
		routineErrors.Throw("Actor action cleanup failed.");
	}

	private bool Current(PlayerSlot player, ActorHandle handle, HeroController hero, PlayerData data)
	{
		if (LocalSession.Active == session && player.Handle == handle && (object)player.Hero == hero && player.Data == data && session.IsCurrent(player) && session.Context.Current == player && !session.Context.IsTargetSelection)
		{
			return session.NativeStateCurrent;
		}
		return false;
	}
}
