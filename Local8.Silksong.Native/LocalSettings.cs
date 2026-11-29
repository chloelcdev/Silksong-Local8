using System;
using BepInEx.Configuration;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class LocalSettings
{
	internal readonly ConfigEntry<bool> ShowHud;

	internal readonly ConfigEntry<bool> ShowPrimaryHud;

	internal readonly ConfigEntry<bool> HudTools;

	internal readonly ConfigEntry<bool> HudNumbers;

	internal readonly ConfigEntry<bool> ShowBadges;

	internal readonly ConfigEntry<bool> DetailedBadges;

	internal readonly ConfigEntry<bool> EdgeMarkers;

	internal readonly ConfigEntry<bool> PartyHints;

	internal readonly ConfigEntry<bool> GuestInteractionPrompts;

	internal readonly ConfigEntry<bool> MenuSounds;

	internal readonly ConfigEntry<bool> TintPlayers;

	internal readonly ConfigEntry<bool> GroupCamera;

	internal readonly ConfigEntry<bool> AutomaticZoom;

	internal readonly ConfigEntry<bool> RescueEnabled;

	internal readonly ConfigEntry<bool> PerPlayerRumble;

	internal readonly ConfigEntry<bool> WaitForParty;

	internal const float DefaultDeathDelay = 20f;

	internal const float DefaultOffscreenDelay = 12f;

	internal readonly ConfigEntry<bool> ManualRevival;

	internal readonly ConfigEntry<bool> OffscreenRecovery;

	internal readonly ConfigEntry<float> OffscreenRecoveryDelay;

	internal readonly ConfigEntry<float> HudScale;

	internal readonly ConfigEntry<float> HudOpacity;

	internal readonly ConfigEntry<float> MaxZoom;

	internal readonly ConfigEntry<float> CameraSmooth;

	internal readonly ConfigEntry<float> CameraStability;

	internal readonly ConfigEntry<float> MarginX;

	internal readonly ConfigEntry<float> MarginY;

	internal readonly ConfigEntry<float> LookDistance;

	internal readonly ConfigEntry<float> ComfortZone;

	internal readonly ConfigEntry<float> LeaderBias;

	internal readonly ConfigEntry<bool> PrepareOnLoad;

	internal readonly ConfigEntry<bool> InstallHooksAtStartup;

	internal readonly ConfigEntry<bool> ShadowScripts;

	internal readonly ConfigEntry<float> RescueHold;

	internal readonly ConfigEntry<float> RescueCooldown;

	internal readonly ConfigEntry<float> RescueSpeed;

	internal readonly ConfigEntry<float> RescueDuration;

	internal readonly ConfigEntry<float> RumbleStrength;

	internal readonly ConfigEntry<float> ExitWait;

	internal readonly ConfigEntry<float> DeathRecovery;

	internal readonly ConfigEntry<float> HazardRecovery;

	internal readonly ConfigEntry<float> RecoveryProtection;

	internal readonly ConfigEntry<float> ExitExtraWait;

	internal readonly ConfigEntry<float> ExitSpeedBonus;

	internal readonly ConfigEntry<int> HudAnchor;

	internal readonly ConfigEntry<int> Lighting;

	internal readonly ConfigEntry<KeyboardShortcut> MenuKey;

	internal readonly ConfigEntry<bool> RecordActivity;

	internal readonly ConfigEntry<bool> ScalePartyDamage;

	internal readonly ConfigEntry<int> Difficulty;

	internal readonly ConfigEntry<float> PlayerDamage;

	private readonly ConfigEntry<string>[] customColors = new ConfigEntry<string>[8];

	private readonly ConfigEntry<string>[] clothColors = new ConfigEntry<string>[8];

	private readonly ConfigEntry<bool>[] linked = new ConfigEntry<bool>[8];

	private readonly ConfigEntry<bool>[] originalCloth = new ConfigEntry<bool>[8];

	private readonly ConfigEntry<float>[] strength = new ConfigEntry<float>[8];

	internal readonly ConfigEntry<KeyCode> RescueKey;

	private readonly ConfigEntry<string>[] names = new ConfigEntry<string>[8];

	private readonly ConfigEntry<int>[] colors = new ConfigEntry<int>[8];

	internal static readonly Color[] Palette = (Color[])PlayerSlot.Colors.Clone();

	internal LocalSettings(ConfigFile config)
	{
		ScalePartyDamage = config.Bind("Combat", "ScaleDamageWithLivingPlayers", defaultValue: true, "Entrada heredada. El ajuste por Hornets vivas está siempre activo; elige Fácil, Normal, Difícil o Experto.");
		Difficulty = config.Bind("Combat", "Difficulty", 1, new ConfigDescription("Dificultad cooperativa: 0 fácil, 1 normal, 2 difícil, 3 experto. En Experto se reparte el daño de una Hornet entre el grupo.", new AcceptableValueRange<int>(0, 3)));
		PlayerDamage = Float(config, "Combat", "PlayerDamageMultiplier", 1f, 0.01f, 100f);
		ScalePartyDamage.Value = true;
		PlayerDamage.Value = 1f;
		RecordActivity = config.Bind("Diagnostics", "RecordGameplayHistory", defaultValue: true, "Registra acciones del juego, cambios de estado y errores. Historial limitado y dos archivos rotativos; no lee teclas de otras aplicaciones.");
		ShowHud = config.Bind("Interface", "ShowPartyHud", defaultValue: true, "La misma interfaz de vida, seda y equipo para P1–P8.");
		ShowPrimaryHud = config.Bind("Interface", "IncludePrimaryInPartyHud", defaultValue: true, "Compatibilidad con perfiles antiguos. El HUD del grupo siempre incluye P1.");
		ShowPrimaryHud.Value = true;
		HudTools = config.Bind("Interface", "PartyHudTools", defaultValue: true, "Mostrar las herramientas activas de cada jugador y sus usos.");
		HudNumbers = config.Bind("Interface", "PartyHudNumbers", defaultValue: true, "Mostrar la cantidad de seda bajo el carrete. La vida se indica con máscaras.");
		ShowBadges = config.Bind("Interface", "ShowPlayerNames", defaultValue: true, "Los mismos nombres sobre P1–P8.");
		DetailedBadges = config.Bind("Interface", "DetailedPlayerNames", defaultValue: false, "Añade vida y seda a los nombres.");
		EdgeMarkers = config.Bind("Interface", "ShowOffscreenPlayers", defaultValue: true, "Indicador discreto de los compañeros fuera de cámara.");
		PartyHints = config.Bind("Interface", "PartyMessages", defaultValue: true, "Avisos breves de conexión y ayudas contextuales de rescate con los controles de cada jugador.");
		GuestInteractionPrompts = config.Bind("Interface", "GuestInteractionPrompts", defaultValue: true, "Aviso de interacción nativo sobre cada invitado, usando su contacto y selección reales.");
		MenuSounds = config.Bind("Interface", "NativeMenuSounds", defaultValue: true, "Sonidos del menú nativo al manejar F8, con el volumen del juego.");
		TintPlayers = config.Bind("Interface", "TintPlayers", defaultValue: true, "Color de la tela para P1–P8, conservando máscara, contornos y sombras.");
		HudScale = Float(config, "Interface", "PartyHudScale", 1f, 0.7f, 1.4f);
		HudOpacity = Float(config, "Interface", "PartyHudOpacity", 0.6f, 0f, 1f);
		HudAnchor = config.Bind("Interface", "PartyHudAnchor", 0, new ConfigDescription("0: arriba, centrado. 1: abajo, centrado.", new AcceptableValueRange<int>(0, 1)));
		GroupCamera = config.Bind("Camera", "GroupFollow", defaultValue: true, "La cámara sigue al grupo; desactivar conserva el seguimiento nativo de P1.");
		AutomaticZoom = config.Bind("Camera", "AutomaticZoom", defaultValue: true, "Alejar la cámara para encuadrar a los compañeros.");
		MaxZoom = Float(config, "Camera", "MaximumZoomOut", 1.7f, 1f, 2.2f);
		CameraSmooth = Float(config, "Camera", "FollowSmoothSeconds", 0.26f, 0.08f, 0.6f);
		CameraStability = Float(config, "Camera", "FramingStability", 0.8f, 0f, 1f);
		MarginX = Float(config, "Camera", "HorizontalMargin", 2.8f, 1f, 6f);
		MarginY = Float(config, "Camera", "VerticalMargin", 2.1f, 1f, 5f);
		LookDistance = config.Bind("Camera", "LookDistance", 6f, new ConfigDescription("How far the shared camera pans when a player holds up/down to look (vanilla is 6). 0 disables.", new AcceptableValueRange<float>(0f, 10f)));
		ComfortZone = config.Bind("Camera", "ComfortZone", 0.65f, new ConfigDescription("Share of the screen players are kept inside before the shared camera zooms out (0.65 = the middle 65%). Lower zooms out sooner.", new AcceptableValueRange<float>(0.4f, 0.9f)));
		LeaderBias = config.Bind("Camera", "LeaderBias", 0.25f, new ConfigDescription("How far the shared camera leans from the middle of the group toward whoever is furthest ahead (0 = exact middle, 1 = follow the leader).", new AcceptableValueRange<float>(0f, 1f)));
		PrepareOnLoad = config.Bind("Controllers", "PrepareCoopOnLoad", true, "Install the co-op hooks right after a save loads (one short hitch at load) so joining later is instant instead of freezing for several seconds.");
		ShadowScripts = config.Bind("Scripts", "PerPlayerSceneScripts", true, "When a scene script (intro, bind tutorial, weak walk, NPC/boss intro) takes one Hornet's control, every other Hornet runs its own copy of that script with its own input and body; world actions (dialogue, camera, audio, NPCs) still happen once. Off: the older behaviour that copies P1's animations onto the others.");
		InstallHooksAtStartup = config.Bind("Performance", "InstallHooksAtStartup", true, "Apply the co-op patches a few at a time during the intro and title screen instead of all at once when co-op starts. Turn off only to diagnose a startup problem.");
		Lighting = config.Bind("Visuals", "AmbientLighting", 0, new ConfigDescription("0: una luz ambiental compartida (P1). 1: repartir intensidad entre las Hornets.", new AcceptableValueRange<int>(0, 1)));
		PerPlayerRumble = config.Bind("Controllers", "PerPlayerRumble", defaultValue: true, "Envía la vibración de cada Hornet a su mando asignado.");
		RumbleStrength = Float(config, "Controllers", "RumbleStrength", 1f, 0f, 1f);
		WaitForParty = config.Bind("Transitions", "WaitForParty", defaultValue: true, "Espera al grupo antes de cambiar de sala.");
		ExitWait = Float(config, "Transitions", "MaximumWaitSeconds", 5f, 1f, 10f);
		ExitExtraWait = Float(config, "Transitions", "ExtraSecondsPerCompanion", 1f, 0f, 5f);
		ExitSpeedBonus = Float(config, "Transitions", "SpeedPercentPerCompanionAtSameExit", 50f, 0f, 300f);
		RescueEnabled = config.Bind("Rescue", "Enabled", defaultValue: true, "Rescate mediante hilo de seda.");
		RescueHold = Float(config, "Rescue", "HoldSeconds", 0.35f, 0.15f, 1f);
		RescueCooldown = Float(config, "Rescue", "CooldownSeconds", 25f, 5f, 60f);
		RescueSpeed = Float(config, "Rescue", "FlightSpeed", 22f, 8f, 32f);
		RescueDuration = Float(config, "Rescue", "MaximumFlightSeconds", 4f, 2f, 8f);
		DeathRecovery = Float(config, "Recovery", "DeathDelaySeconds", 20f, 1f, 60f);
		ConfigEntry<int> configEntry = config.Bind("Recovery", "DeathDefaultsRevision", 0, "Versión de los valores predeterminados de reanimación.");
		if (configEntry.Value == 0)
		{
			if (DeathRecovery.Value == 12f)
			{
				DeathRecovery.Value = 20f;
			}
			configEntry.Value = 1;
		}
		ManualRevival = config.Bind("Recovery", "BenchOrOverflowOnly", defaultValue: false, "Reanima a los jugadores en un banco o con máscaras sobrantes de una curación con seda.");
		OffscreenRecovery = config.Bind("Recovery", "ReturnOffscreenPlayers", defaultValue: true, "Devuelve a las Hornets vivas que se quedan fuera de cámara cuando hay suelo seguro junto al grupo.");
		OffscreenRecoveryDelay = Float(config, "Recovery", "OffscreenDelaySeconds", 12f, 1f, 60f);
		HazardRecovery = Float(config, "Recovery", "HazardDelaySeconds", 0.75f, 0.25f, 2f);
		RecoveryProtection = Float(config, "Recovery", "ProtectionSeconds", 1.25f, 0.5f, 3f);
		MenuKey = config.Bind("Interface", "MenuKey", new KeyboardShortcut(KeyCode.F8), "Abre Local8.");
		RescueKey = config.Bind("Rescue", "PrimaryKey", KeyCode.F6, "Rescate de P1.");
		for (int i = 0; i < 8; i++)
		{
			names[i] = config.Bind("Names", "Player" + (i + 1), "P" + (i + 1), "Nombre visible, hasta 20 caracteres.");
			colors[i] = config.Bind("Colors", "Player" + (i + 1), i, new ConfigDescription("Color de la paleta.", new AcceptableValueRange<int>(0, 7)));
			customColors[i] = config.Bind("Colors", "Player" + (i + 1) + "Custom", "", "Color RGB hexadecimal de la interfaz, seis dígitos; vacío usa la paleta.");
			clothColors[i] = config.Bind("Colors", "Player" + (i + 1) + "Cloth", "", "Color RGB hexadecimal de la tela cuando no está vinculado.");
			linked[i] = config.Bind("Colors", "Player" + (i + 1) + "LinkCloth", defaultValue: true, "Vincular el color de la tela con el de la interfaz.");
			originalCloth[i] = config.Bind("Colors", "Player" + (i + 1) + "OriginalCloth", defaultValue: false, "Conservar la tela roja nativa para este jugador.");
			strength[i] = Float(config, "Colors", "Player" + (i + 1) + "ClothStrength", 1f, 0f, 1f);
			SyncColor(i);
		}
	}

	private static ConfigEntry<float> Float(ConfigFile c, string section, string name, float value, float min, float max)
	{
		return c.Bind(section, name, value, new ConfigDescription(name, new AcceptableValueRange<float>(min, max)));
	}

	internal string Name(int index)
	{
		if (!string.IsNullOrWhiteSpace(names[index].Value))
		{
			return names[index].Value;
		}
		return "P" + (index + 1);
	}

	internal void Name(int index, string value)
	{
		value = value.Trim();
		names[index].Value = ((value.Length > 20) ? value.Substring(0, 20) : value);
	}

	internal int ColorIndex(int index)
	{
		return colors[index].Value;
	}

	internal void ColorIndex(int index, int value)
	{
		colors[index].Value = Math.Max(0, Math.Min(7, value));
		customColors[index].Value = "";
		if (!Linked(index))
		{
			clothColors[index].Value = RgbValue.From(Palette[colors[index].Value].r, Palette[colors[index].Value].g, Palette[colors[index].Value].b).Hex;
		}
		SyncColor(index);
	}

	internal RgbValue ColorValue(int index, bool cloth = false)
	{
		if (RgbValue.TryHex((cloth && !Linked(index)) ? clothColors[index].Value : customColors[index].Value, out var color))
		{
			return color;
		}
		Color color2 = Palette[colors[index].Value];
		return RgbValue.From(color2.r, color2.g, color2.b);
	}

	internal void ColorValue(int index, RgbValue value, bool cloth)
	{
		if (cloth && !Linked(index))
		{
			clothColors[index].Value = value.Hex;
		}
		else
		{
			customColors[index].Value = value.Hex;
		}
		SyncColor(index);
	}

	private void SyncColor(int index)
	{
		RgbValue rgbValue = ColorValue(index);
		PlayerSlot.Colors[index] = new Color((float)(int)rgbValue.R / 255f, (float)(int)rgbValue.G / 255f, (float)(int)rgbValue.B / 255f);
	}

	internal bool Linked(int index)
	{
		return linked[index].Value;
	}

	internal void Linked(int index, bool value)
	{
		if (value != Linked(index))
		{
			if (!value)
			{
				clothColors[index].Value = ColorValue(index, cloth: true).Hex;
			}
			linked[index].Value = value;
			SyncColor(index);
		}
	}

	internal bool OriginalCloth(int index)
	{
		return originalCloth[index].Value;
	}

	internal void OriginalCloth(int index, bool value)
	{
		originalCloth[index].Value = value;
	}

	private static float ValidClothStrength(float value)
	{
		if (!float.IsNaN(value) && !float.IsInfinity(value))
		{
			return Mathf.Clamp01(value);
		}
		return 1f;
	}

	internal float ClothStrength(int index)
	{
		return ValidClothStrength(strength[index].Value);
	}

	internal void ClothStrength(int index, float value)
	{
		strength[index].Value = ValidClothStrength(value);
	}

	internal void ResetAppearance(int index)
	{
		ConfigEntry<string> obj = customColors[index];
		string value = (clothColors[index].Value = "");
		obj.Value = value;
		linked[index].Value = true;
		originalCloth[index].Value = false;
		strength[index].Value = 1f;
		colors[index].Value = index;
		SyncColor(index);
	}

	internal void ResetDifficulty()
	{
		ScalePartyDamage.Value = true;
		Difficulty.Value = 1;
		PlayerDamage.Value = 1f;
	}

	internal void ResetCamera()
	{
		ConfigEntry<bool> groupCamera = GroupCamera;
		bool value = (AutomaticZoom.Value = true);
		groupCamera.Value = value;
		MaxZoom.Value = 1.7f;
		CameraSmooth.Value = 0.26f;
		CameraStability.Value = 0.8f;
		MarginX.Value = 2.8f;
		MarginY.Value = 2.1f;
		LookDistance.Value = 6f;
		ComfortZone.Value = 0.65f;
		LeaderBias.Value = 0.25f;
	}

	internal void ResetInterface()
	{
		ConfigEntry<bool> showHud = ShowHud;
		ConfigEntry<bool> showPrimaryHud = ShowPrimaryHud;
		ConfigEntry<bool> hudTools = HudTools;
		ConfigEntry<bool> hudNumbers = HudNumbers;
		ConfigEntry<bool> showBadges = ShowBadges;
		ConfigEntry<bool> edgeMarkers = EdgeMarkers;
		ConfigEntry<bool> partyHints = PartyHints;
		ConfigEntry<bool> guestInteractionPrompts = GuestInteractionPrompts;
		ConfigEntry<bool> menuSounds = MenuSounds;
		bool flag = (TintPlayers.Value = true);
		bool flag3 = (menuSounds.Value = flag);
		bool flag5 = (guestInteractionPrompts.Value = flag3);
		bool flag7 = (partyHints.Value = flag5);
		bool flag9 = (edgeMarkers.Value = flag7);
		bool flag11 = (showBadges.Value = flag9);
		bool flag13 = (hudNumbers.Value = flag11);
		bool flag15 = (hudTools.Value = flag13);
		bool value = (showPrimaryHud.Value = flag15);
		showHud.Value = value;
		DetailedBadges.Value = false;
		HudScale.Value = 1f;
		HudOpacity.Value = 0.6f;
		HudAnchor.Value = 0;
	}

	internal void ResetRescue()
	{
		RescueEnabled.Value = true;
		RescueHold.Value = 0.35f;
		RescueCooldown.Value = 25f;
		RescueSpeed.Value = 22f;
		RescueDuration.Value = 4f;
		RescueKey.Value = KeyCode.F6;
	}
}
