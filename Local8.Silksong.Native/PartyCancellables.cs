using System;
using System.Buffers;
using System.Collections.Generic;
using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

internal sealed class PartyCancellables
{
	private readonly LocalSession session;

	private readonly HashSet<UniqueList<ICancellable>> active = new HashSet<UniqueList<ICancellable>>(ReferenceComparer<UniqueList<ICancellable>>.Instance);

	private static readonly FieldAccess.StaticField<UniqueList<ICancellable>> NativeList = FieldAccess.Static<UniqueList<ICancellable>>(typeof(HeroUtility), "cancellables");

	internal PartyCancellables(LocalSession session)
	{
		this.session = session;
	}

	internal void Cancel(PlayerSlot player)
	{
		if (!session.NativeStateCurrent || session.Context.IsTargetSelection || player != (session.Context.Current ?? session.Primary))
		{
			return;
		}
		ActorHandle handle = player.Handle;
		HeroController hero = player.Hero;
		PlayerData data = player.Data;
		using (session.Context.Enter(player))
		{
			UniqueList<ICancellable> uniqueList = NativeList.Get();
			if (!active.Add(uniqueList))
			{
				return;
			}
			ICancellable[] array = null;
			RoutineErrors routineErrors = default;
			try
			{
				List<ICancellable> list = uniqueList.List;
				int count = list.Count;
				if (count == 0)
				{
					return;
				}
				array = ArrayPool<ICancellable>.Shared.Rent(count);
				list.CopyTo(array, 0);
				for (int i = 0; i < count; i++)
				{
					if (!Current(player, handle, hero, data, uniqueList))
					{
						break;
					}
					try
					{
						array[i].DoCancellation();
					}
					catch (Exception error)
					{
						routineErrors.Add(error);
					}
				}
			}
			finally
			{
				if (array != null)
				{
					ArrayPool<ICancellable>.Shared.Return(array, clearArray: true);
				}
				active.Remove(uniqueList);
			}
			routineErrors.Throw("Actor cancellation callbacks failed.");
		}
	}

	private bool Current(PlayerSlot player, ActorHandle handle, HeroController hero, PlayerData data, UniqueList<ICancellable> list)
	{
		if (LocalSession.Active == session && player.Handle == handle && (object)player.Hero == hero && player.Data == data && session.IsCurrent(player) && session.Context.Current == player && !session.Context.IsTargetSelection && session.NativeStateCurrent)
		{
			return NativeList.Get() == list;
		}
		return false;
	}
}
