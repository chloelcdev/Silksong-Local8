using System;
using Steamworks;

namespace Local8.Silksong.Native;

internal static class SteamRemoteInvites
{
	internal enum Result
	{
		Ready,
		Rejected,
		OverlayUnavailable
	}

	internal static Result CreateGuestInvite()
	{
		try
		{
			return Request(() => SteamAPI.IsSteamRunning() && SteamUtils.GetAppID().m_AppId == 1030300 && SteamUtils.IsOverlayEnabled(), () => SteamRemotePlay.BSendRemotePlayTogetherInvite(default), (bool ready) =>
			{
				if (ready)
				{
					SteamFriends.ActivateGameOverlayRemotePlayTogetherInviteDialog(default);
				}
				else
				{
					SteamFriends.ActivateGameOverlay("friends");
				}
			});
		}
		catch (Exception ex) when ((ex is InvalidOperationException || ex is DllNotFoundException || ex is EntryPointNotFoundException || ex is BadImageFormatException) ? true : false)
		{
			return Result.OverlayUnavailable;
		}
	}

	internal static Result Request(Func<bool> canOpen, Func<bool> invite, Action<bool> open)
	{
		if (!canOpen())
		{
			return Result.OverlayUnavailable;
		}
		bool flag = invite();
		open(flag);
		if (!flag)
		{
			return Result.Rejected;
		}
		return Result.Ready;
	}
}
