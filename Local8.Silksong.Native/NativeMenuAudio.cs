using System;
using BepInEx.Configuration;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal static class NativeMenuAudio
{
	private static readonly MenuSoundGate gate = new MenuSoundGate();

	private static ConfigEntry<bool>? preference;

	internal static string LastError = "";

	internal static void Configure(ConfigEntry<bool>? enabled)
	{
		preference = enabled;
		gate.Reset();
		LastError = "";
	}

	internal static void Play(MenuSound sound)
	{
		ConfigEntry<bool>? configEntry = preference;
		if (configEntry != null && !configEntry.Value)
		{
			return;
		}
		try
		{
			UIManager uI = NativeSceneObjects.UI;
			if ((object)uI == null || !uI)
			{
				return;
			}
			MenuAudioController uiAudioPlayer = uI.uiAudioPlayer;
			if ((object)uiAudioPlayer != null && (bool)uiAudioPlayer && gate.Accept(sound, Time.frameCount, Time.unscaledTime))
			{
				switch (sound)
				{
				case MenuSound.Select:
					uiAudioPlayer.PlaySelect();
					break;
				case MenuSound.Submit:
					uiAudioPlayer.PlaySubmit();
					break;
				case MenuSound.Cancel:
					uiAudioPlayer.PlayCancel();
					break;
				case MenuSound.Slider:
					uiAudioPlayer.PlaySlider();
					break;
				case MenuSound.Open:
					uiAudioPlayer.PlayPause();
					break;
				case MenuSound.Close:
					uiAudioPlayer.PlayUnpause();
					break;
				}
			}
		}
		catch (Exception ex)
		{
			LastError = ex.GetBaseException().Message;
		}
	}
}
