using System;

namespace Local8.Silksong.Native;

internal static class NativeSceneObjects
{
	private static class PublishedUI
	{
		internal static readonly FieldAccess.StaticField<UIManager?> Value = FieldAccess.Static<UIManager>(typeof(UIManager), "_instance");
	}

	private static class PublishedCameras
	{
		internal static readonly FieldAccess.StaticField<GameCameras?> Value = FieldAccess.Static<GameCameras>(typeof(GameCameras), "_instance");
	}

	internal static Func<UIManager?> ReadUI = NativeUI;

	internal static Func<GameCameras?> ReadCameras = NativeCameras;

	internal static UIManager? UI => ReadUI();

	internal static GameCameras? Cameras => ReadCameras();

	private static UIManager? NativeUI()
	{
		return PublishedUI.Value.Get();
	}

	private static GameCameras? NativeCameras()
	{
		return PublishedCameras.Value.Get();
	}
}
