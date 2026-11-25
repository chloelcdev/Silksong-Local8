using System;
using Local8.Silksong.Native;
using UnityEngine;

namespace Local8.Silksong;

public static class Local8Api
{
	public const int Capacity = 8;

	public const string Version = "0.145.0-preview147";

	public static int PlayerCount => LocalSession.Active?.Count ?? (((bool)HeroController.UnsafeInstance) ? 1 : 0);

	public static int CurrentPlayer => (LocalSession.Active?.Context.Current?.Index).GetValueOrDefault() + 1;

	public static bool TryGetHero(int player, out HeroController? hero)
	{
		hero = null;
		LocalSession active = LocalSession.Active;
		if (active == null || player < 1 || player > 8)
		{
			return false;
		}
		PlayerSlot playerSlot = active.Slots[player - 1];
		if (!playerSlot.Ready || !active.IsCurrent(playerSlot))
		{
			return false;
		}
		hero = playerSlot.Hero;
		return true;
	}

	public static bool TryResolve(GameObject body, out int player)
	{
		PlayerSlot playerSlot = LocalSession.Active?.Resolve(body);
		player = ((playerSlot != null) ? (playerSlot.Index + 1) : 0);
		return playerSlot != null;
	}

	public static IDisposable EnterPlayer(int player)
	{
		LocalSession active = LocalSession.Active;
		if (active == null || player < 1 || player > 8 || !active.Slots[player - 1].Ready)
		{
			throw new InvalidOperationException("Player unavailable.");
		}
		return active.Context.Enter(active.Slots[player - 1]);
	}
}
