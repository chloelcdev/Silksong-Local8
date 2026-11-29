using BepInEx.Configuration;
using BepInEx.Logging;
using GlobalEnums;
using UnityEngine;

namespace Local8.Silksong.Diagnostics;

// Testing aid: a hotkey that loads a chosen scene directly (default: the Bell Beast silk heart
// memory, one of the first memory sequences). If the entry gate does not exist in that scene the
// game falls back to the first available transition point.
internal sealed class TestWarp
{
	private readonly ConfigEntry<KeyboardShortcut> hotkey;

	private readonly ConfigEntry<string> scene;

	private readonly ConfigEntry<string> gate;

	private readonly ManualLogSource log;

	internal TestWarp(ConfigFile config, ManualLogSource log)
	{
		this.log = log;
		hotkey = config.Bind("Testing", "WarpHotkey", new KeyboardShortcut(KeyCode.F10, KeyCode.LeftControl, KeyCode.LeftShift), "Testing: load WarpScene directly.");
		scene = config.Bind("Testing", "WarpScene", "Memory_Silk_Heart_BellBeast", "Scene the warp hotkey loads (default: the Bell Beast silk heart memory).");
		gate = config.Bind("Testing", "WarpEntryGate", "", "Entry gate in WarpScene; empty or unknown uses the scene's first transition point.");
	}

	internal void Tick()
	{
		if (!hotkey.Value.IsDown())
		{
			return;
		}
		GameManager gm = GameManager.SilentInstance;
		if (!gm || !gm.IsGameplayScene() || gm.IsInSceneTransition || gm.GameState != GameState.PLAYING || string.IsNullOrEmpty(scene.Value))
		{
			log.LogInfo("TESTWARP ignored: not in gameplay");
			return;
		}
		log.LogInfo("TESTWARP loading " + scene.Value + " gate='" + gate.Value + "' from " + gm.sceneName);
		gm.BeginSceneTransition(new GameManager.SceneLoadInfo
		{
			SceneName = scene.Value,
			EntryGateName = string.IsNullOrEmpty(gate.Value) ? "left1" : gate.Value,
			EntryDelay = 0f,
			Visualization = GameManager.SceneLoadVisualizations.Default,
			AlwaysUnloadUnusedAssets = true
		});
	}
}
