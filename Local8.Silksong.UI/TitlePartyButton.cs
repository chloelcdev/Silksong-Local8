using GlobalEnums;
using InControl;
using Local8.Silksong.Core;
using Local8.Silksong.Native;
using UnityEngine;

namespace Local8.Silksong.UI;

internal sealed class TitlePartyButton
{
	private GUIStyle? button;

	private GUIStyle? hint;

	private bool hovered;

	internal static bool HomeVisible => IsVisible(pause: false);

	internal static bool Visible => IsVisible(pause: true);

	internal static bool Eligible(GameState game, UIState ui, MainMenuState menu, bool fading)
	{
		if (game == GameState.MAIN_MENU && ui == UIState.MAIN_MENU_HOME && menu == MainMenuState.MAIN_MENU)
		{
			return !fading;
		}
		return false;
	}

	internal static bool PauseEligible(GameState game, UIState ui, MainMenuState menu, bool fading)
	{
		if (game == GameState.PAUSED && ui == UIState.PAUSED && menu == MainMenuState.PAUSE_MENU)
		{
			return !fading;
		}
		return false;
	}

	private static bool IsVisible(bool pause)
	{
		GameManager unsafeInstance = GameManager.UnsafeInstance;
		UIManager uI = NativeSceneObjects.UI;
		if ((bool)unsafeInstance && (bool)uI && InputManager.IsSetup && (bool)unsafeInstance.inputHandler)
		{
			if (!Eligible(unsafeInstance.GameState, uI.uiState, uI.menuState, uI.IsFadingMenu))
			{
				if (pause)
				{
					return PauseEligible(unsafeInstance.GameState, uI.uiState, uI.menuState, uI.IsFadingMenu);
				}
				return false;
			}
			return true;
		}
		return false;
	}

	internal static Rect Bounds(int width, int height)
	{
		float num = Mathf.Clamp(Mathf.Min((float)width / 1920f, (float)height / 1080f), 0.65f, 1.3f);
		return new Rect((float)width - 280f * num - 24f * num, (float)height - 72f * num - 28f * num, 280f * num, 72f * num);
	}

	internal bool Draw(string shortcut)
	{
		if (!Visible || Screen.width < 320 || Screen.height < 240)
		{
			return false;
		}
		Rect rect = Bounds(Screen.width, Screen.height);
		float num = rect.width / 280f;
		if (button == null)
		{
			button = MenuArt.ButtonStyle(GUI.skin.button);
		}
		if (hint == null)
		{
			hint = MenuArt.LabelStyle(15, TextAnchor.MiddleCenter);
		}
		GUIStyle? gUIStyle = button;
		Font font = (hint.font = MenuArt.Font);
		gUIStyle.font = font;
		button.fontSize = Mathf.RoundToInt(20f * num);
		hint.fontSize = Mathf.Max(11, Mathf.RoundToInt(13f * num));
		MenuArt.Prepare();
		bool flag = rect.Contains(Event.current.mousePosition);
		if (flag && !hovered)
		{
			NativeMenuAudio.Play(MenuSound.Select);
		}
		hovered = flag;
		MenuArt.Surface(rect, flag, selected: false);
		MenuArt.Ornament(new Rect(rect.center.x - 62f * num, rect.y + 3f * num, 124f * num, 16f * num));
		bool flag2 = GUI.Button(rect, new GUIContent("", LocalText.T(MenuHints.For("title:party", "Jugar en cooperativo"))), GUIStyle.none);
		MenuArt.LabelFitted(new Rect(rect.x + 14f * num, rect.y + 18f * num, rect.width - 28f * num, 30f * num), "Jugar en cooperativo", button);
		MenuArt.LabelFitted(new Rect(rect.x + 12f * num, rect.y + 46f * num, rect.width - 24f * num, 20f * num), LocalText.T("Abrir menú: ") + shortcut, hint, 10, localize: false);
		if (flag2)
		{
			NativeMenuAudio.Play(MenuSound.Open);
		}
		return flag2;
	}
}
