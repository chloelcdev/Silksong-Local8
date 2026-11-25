using System;
using GlobalEnums;
using UnityEngine;
using UnityEngine.Audio;

namespace Local8.Silksong.Native;

internal sealed class CinematicBackend
{
	internal Action<GameManager, GameState> State = (GameManager manager, GameState value) =>
	{
		manager.SetState(value);
	};

	internal Action<InputHandler> Accept = (InputHandler input) =>
	{
		input.StartAcceptingInput();
	};

	internal Action<int, GameObject?> Event = (int id, GameObject? target) =>
	{
		EventRegister.SendEvent(id, target);
	};

	internal Action<UIManager, bool, Action?> Hide = (UIManager ui, bool animate, Action? done) =>
	{
		ui.HideCutscenePrompt(animate, done);
	};

	internal Action<InputHandler, SkipPromptMode> Skip = (InputHandler input, SkipPromptMode mode) =>
	{
		input.SetSkipMode(mode);
	};

	internal Action<GameCameras, bool> MainCamera = (GameCameras camera, bool active) =>
	{
		camera.SetMainCameraActive(active);
	};

	internal Action<AudioMixerSnapshot, float> Master = (AudioMixerSnapshot snapshot, float duration) =>
	{
		snapshot.TransitionTo(duration);
	};

	internal Action<Platform.ResolutionModes, bool> ScreenSnapshot = (Platform.ResolutionModes mode, bool vsync) =>
	{
		if (vsync)
		{
			Platform.Current.RestoreFrameRate();
		}
		if (mode != Platform.ResolutionModes.Native)
		{
			Platform.Current.ResolutionMode = mode;
			Platform.Current.RefreshGraphicsTier();
		}
	};

	internal Action<bool> VsyncSnapshot = (bool needed) =>
	{
		if (needed)
		{
			Platform.Current.RestoreFrameRate();
		}
	};

	internal Action<CinematicPlayer> Screen = FieldAccess.OpenMethod<Action<CinematicPlayer>>(typeof(CinematicPlayer), "RestoreScreen", Array.Empty<Type>());

	internal Action<CinematicPlayer> Vsync = FieldAccess.OpenMethod<Action<CinematicPlayer>>(typeof(CinematicPlayer), "RestoreVsync", Array.Empty<Type>());

	internal Action<CinematicPlayer> Tail = FieldAccess.OpenMethod<Action<CinematicPlayer>>(typeof(CinematicPlayer), "<FinishVideo>g__End|77_0", Array.Empty<Type>());

	internal Action<GameCameras, bool> Invoke = (GameCameras camera, bool begin) =>
	{
		if (begin)
		{
			camera.OnCinematicBegin();
		}
		else
		{
			camera.OnCinematicEnd();
		}
	};
}
