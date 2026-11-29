using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using BepInEx.Configuration;
using BepInEx.Logging;
using GlobalEnums;
using HarmonyLib;
using HutongGames.PlayMaker;
using InControl;
using Local8.Silksong.Core;
using Local8.Silksong.Diagnostics;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.SceneManagement;

namespace Local8.Silksong.Native;

internal sealed class LocalSession : IDisposable
{
	internal static LocalSession? Active;

	internal readonly PlayerSlot[] Slots = new PlayerSlot[8];

	internal readonly GameBuildProfile GameBuild;

	internal GameManager Manager;

	internal InputHandler Input;

	internal ToolItemManager ToolManager;

	internal NativeContext Context;

	internal readonly LocalSettings Settings;

	internal readonly PartyLighting Lighting;

	internal readonly PartyAppearance Appearance;

	internal readonly PartyHaptics Haptics;

	internal readonly NativeHudArt HudArt;

	internal readonly PartyHealing Healing;

	internal readonly PartyRecovery Recovery;

	internal readonly PartyDeath Death;

	internal readonly PartyTransports Transports;

	internal readonly PartyProtection Protection;

	internal readonly PartyBounces Bounces;

	internal readonly PartyParticleHits ParticleHits;

	internal readonly PartySwitches Switches;

	internal readonly PartyPlatforms Platforms;

	internal readonly PartyTriggers Triggers;

	internal readonly PartyLobby Lobby;

	internal readonly PartyRoomArrival Arrival;

	private bool resetting;

	private int roomHandle;

	internal readonly PersonalCheckpoints Checkpoints;

	internal readonly PartyNailClashes NailClashes;

	internal readonly Func<PlayerSlot, InteractionBodyTargets> TargetBindings;

	internal readonly PanelPause PanelPause;

	internal readonly PanelInput PanelInput = new PanelInput();

	internal readonly NativeMenuInput MenuInput;

	internal readonly PartyTransitions Transitions;

	internal readonly PartyInteractionRouting InteractionRouting;

	internal readonly PartyInteractions Interactions;

	internal readonly ActorUnloadCallbacks UnloadCallbacks;

	internal readonly PartyInventory Inventory;

	internal readonly PartyBenches Benches;

	internal readonly PartyInteractionPrompts InteractionPrompts;

	internal readonly PartyAbyssWater AbyssWater;

	internal readonly PartyMaggots Maggots;

	internal readonly PartyFrost Frost;

	internal readonly PartyFleaGames FleaGames;

	internal readonly PartyCancellables Cancellations;

	internal readonly PartyActionCleanup ActionCleanup;

	internal readonly PartyDamage Damage;

	internal readonly CameraPositioning CameraPositions;

	internal readonly PartyScreenEffects ScreenEffects;

	internal readonly SlideSurfaceRouting Slides;

	internal readonly PartyArenas Arenas;

	internal readonly SlotRemoval Removal = new SlotRemoval();

	internal readonly PartyPerformances Performances;

	internal readonly PartySequences Sequences;

	internal readonly PartyMemories Memories;

	internal readonly PartyStoryEquipment StoryEquipment;

	internal readonly PartyDeliveries Deliveries;

	internal readonly LiftCameraMoves LiftCameras;

	internal readonly CompatibilityGate Compatibility;

	internal readonly LocalControls Controls;

	internal readonly SafeLanding Landing;

	internal readonly SilkRescue Rescue;

	internal readonly GroupCamera Camera;

	internal readonly EnemyTargets Enemies;

	internal readonly WorldContacts Contacts;

	internal readonly LocalProfiles Profiles;

	internal readonly SurfaceContacts Surfaces;

	internal string Status = "Prepara el grupo y aplica los controles antes de empezar.";

	internal GameplayTrace? Trace;

	internal bool Bound;

	internal bool PanelOpen;

	internal readonly ActorRegistry<HeroController> Registry = new ActorRegistry<HeroController>();

	internal readonly HashSet<WorldRoutine> WorldRoutines = new HashSet<WorldRoutine>();

	private readonly Dictionary<Component, ActorMarker> owners = new Dictionary<Component, ActorMarker>(ReferenceComparer<Component>.Instance);

	private readonly Dictionary<GameObject, ActorMarker> pooled = new Dictionary<GameObject, ActorMarker>(ReferenceComparer<GameObject>.Instance);

	private readonly ConfigFile? configuration;

	private readonly ManualLogSource log;

	private NativeHooks? hooks;

	private bool disposed;

	private string room = "";

	private float nextSpawn;

	private readonly Action<InputHandler> updateQueue;

	private readonly Action<InputHandler> playingInput;

	internal PlayerSlot Primary => Slots[0];

	internal int Count
	{
		get
		{
			int num = 0;
			PlayerSlot[] slots = Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				if (playerSlot.Ready && (bool)playerSlot.Hero)
				{
					num++;
				}
			}
			return num;
		}
	}

	internal bool RoomReady
	{
		get
		{
			if (Bound && (bool)Manager && (bool)Primary.Hero && Manager.HasFinishedEnteringScene && Manager.IsGameplayScene() && !Manager.IsInSceneTransition && !Death.Active)
			{
				if (!Recovery.Active(Primary))
				{
					if (Primary.Hero.isHeroInPosition && !Primary.Hero.cState.transitioning)
					{
						return !Primary.Hero.cState.dead;
					}
					return false;
				}
				return true;
			}
			return false;
		}
	}

	internal bool PresentationAllowed
	{
		get
		{
			if (RoomReady && Manager.GameState == GameState.PLAYING && !Manager.isPaused && !Primary.Data.isInventoryOpen && !Inventory.Active)
			{
				if ((bool)UIManager.instance)
				{
					return UIManager.instance.uiState == UIState.PLAYING;
				}
				return true;
			}
			return false;
		}
	}

	internal bool GameplayAllowed
	{
		get
		{
			if (PresentationAllowed && !PanelOpen && Application.isFocused && !Compatibility.BlocksInput)
			{
				return !Transitions.Starting;
			}
			return false;
		}
	}

	internal bool GuestEntryAllowed
	{
		get
		{
			if (PresentationAllowed && Application.isFocused && !Compatibility.BlocksInput && !Transitions.Starting && !Transitions.Pending && !SharedWeakness.Active(this) && !Sequences.SharedCinematic && !Transports.Busy)
			{
				return !HeroMidWeakness();
			}
			return false;
		}
	}

	private string weaknessDeferral = "";

	// Joining while a Hornet is mid-stumble (Tut_01 weakness scripts) let the script be re-bound to the
	// joiner and cross-wired inputs. Hold the join until that Hornet has control again.
	private bool HeroMidWeakness()
	{
		foreach (PlayerSlot slot in Slots)
		{
			if (!slot.Requested || !IsCurrent(slot) || !slot.Hero || !slot.Hero.controlReqlinquished)
			{
				continue;
			}
			tk2dSpriteAnimator? animator = slot.Hero.GetComponent<tk2dSpriteAnimator>();
			string text = (((object)animator == null) ? null : animator.CurrentClip?.name) ?? "";
			if (text.StartsWith("Weak", StringComparison.Ordinal))
			{
				if (weaknessDeferral != text)
				{
					weaknessDeferral = text;
					ReportFlow("join", "deferring guest entry while P" + (slot.Index + 1) + " is in weakness animation " + text);
				}
				return true;
			}
		}
		weaknessDeferral = "";
		return false;
	}

	internal bool NativeStateCurrent
	{
		get
		{
			if (Context == null || (object)Manager == null)
			{
				return false;
			}
			PlayerSlot playerSlot = Context.Current ?? Primary;
			if (playerSlot.Requested && IsCurrent(playerSlot) && (object)HeroController.UnsafeInstance == playerSlot.Hero && PlayerData.instance == playerSlot.Data)
			{
				return Manager.playerData == playerSlot.Data;
			}
			return false;
		}
	}

	internal bool NativeIdentityCurrent
	{
		get
		{
			if (Context == null || (object)Manager == null)
			{
				return false;
			}
			PlayerSlot playerSlot = Context.Current ?? Primary;
			if (IsCurrent(playerSlot) && (object)HeroController.UnsafeInstance == playerSlot.Hero && PlayerData.instance == playerSlot.Data)
			{
				return Manager.playerData == playerSlot.Data;
			}
			return false;
		}
	}

	internal bool FlowDiagnosticsEnabled
	{
		get
		{
			if (log == null)
			{
				return Trace != null;
			}
			return true;
		}
	}

	internal LocalSession(ConfigFile config, ManualLogSource logger)
	{
		TargetBindings = (PlayerSlot p) => new InteractionBodyTargets(this, p);
		GameBuild = CheckContract();
		NativePreflight.Run();
		log = logger;
		configuration = config;
		config.SaveOnConfigSet = false;
		Settings = new LocalSettings(config);
		Damage = new PartyDamage(this);
		Compatibility = new CompatibilityGate();
		PanelPause = new PanelPause(null, this);
		MenuInput = new NativeMenuInput(this);
		ScreenEffects = new PartyScreenEffects(this);
		Slides = new SlideSurfaceRouting(this);
		Arenas = new PartyArenas(this);
		for (int num = 0; num < 8; num++)
		{
			ConfigEntry<string> configEntry = config.Bind("Players", "Player" + (num + 1) + "Identity", Guid.NewGuid().ToString("D"), "Identidad persistente del jugador.");
			if (!Guid.TryParse(configEntry.Value, out var result) || result == Guid.Empty)
			{
				result = Guid.NewGuid();
				configEntry.Value = result.ToString("D");
			}
			Slots[num] = new PlayerSlot(num, result);
		}
		CameraPositions = new CameraPositioning(this);
		Controls = new LocalControls(this, config);
		Lobby = new PartyLobby(this, config);
		Landing = new SafeLanding(this);
		Rescue = new SilkRescue(this);
		Camera = new GroupCamera(this);
		Enemies = new EnemyTargets(this);
		Contacts = new WorldContacts(this);
		Profiles = new LocalProfiles(this);
		Surfaces = new SurfaceContacts(this);
		Lighting = new PartyLighting(this);
		Appearance = new PartyAppearance(this);
		Haptics = new PartyHaptics(this);
		Interactions = new PartyInteractions(this);
		InteractionRouting = new PartyInteractionRouting(this);
		Transitions = new PartyTransitions(this);
		UnloadCallbacks = new ActorUnloadCallbacks(this);
		Inventory = new PartyInventory(this);
		Benches = new PartyBenches(this);
		HudArt = new NativeHudArt(this);
		Protection = new PartyProtection(this);
		Recovery = new PartyRecovery(this);
		Death = new PartyDeath(this);
		Healing = new PartyHealing(this);
		Transports = new PartyTransports(this);
		Bounces = new PartyBounces(this);
		ParticleHits = new PartyParticleHits(this);
		Switches = new PartySwitches(this);
		Platforms = new PartyPlatforms(this);
		Triggers = new PartyTriggers(this);
		Performances = new PartyPerformances(this);
		Sequences = new PartySequences(this);
		Arrival = new PartyRoomArrival(this);
		Memories = new PartyMemories(this);
		StoryEquipment = new PartyStoryEquipment(this);
		Deliveries = new PartyDeliveries(this);
		LiftCameras = new LiftCameraMoves(this);
		InteractionPrompts = new PartyInteractionPrompts(this);
		AbyssWater = new PartyAbyssWater(this);
		Maggots = new PartyMaggots(this);
		Frost = new PartyFrost(this);
		FleaGames = new PartyFleaGames(this);
		Cancellations = new PartyCancellables(this);
		ActionCleanup = new PartyActionCleanup(this);
		Checkpoints = new PersonalCheckpoints(this);
		NailClashes = new PartyNailClashes(this);
		updateQueue = AccessTools.MethodDelegate<Action<InputHandler>>(AccessTools.Method(typeof(InputHandler), "UpdateButtonQueueing"));
		playingInput = AccessTools.MethodDelegate<Action<InputHandler>>(AccessTools.Method(typeof(InputHandler), "PlayingInput"));
		FlushConfig();
	}

	private static GameBuildProfile CheckContract()
	{
		using FileStream inputStream = File.OpenRead(typeof(HeroController).Assembly.Location);
		using SHA256 sHA = SHA256.Create();
		string hash = BitConverter.ToString(sHA.ComputeHash(inputStream)).Replace("-", "").ToLowerInvariant();
		return ReviewedBuilds.Select(Application.version, hash);
	}

	internal void EnsureBound()
	{
		if (Bound)
		{
			return;
		}
		HeroController unsafeInstance = HeroController.UnsafeInstance;
		GameManager unsafeInstance2 = GameManager.UnsafeInstance;
		if (!unsafeInstance || !unsafeInstance2 || unsafeInstance.playerData == null || !unsafeInstance2.HasFinishedEnteringScene || !unsafeInstance2.IsGameplayScene() || unsafeInstance2.IsInSceneTransition)
		{
			throw new InvalidOperationException("Entra en una partida y espera a poder mover a Hornet.");
		}
		Manager = unsafeInstance2;
		Input = unsafeInstance2.inputHandler;
		ToolManager = ManagerSingleton<ToolItemManager>.UnsafeInstance;
		if (!Input || !ToolManager)
		{
			throw new InvalidOperationException("Los controles todavía no están preparados.");
		}
		Primary.Hero = unsafeInstance;
		Primary.Data = unsafeInstance.playerData;
		Primary.Actions = Input.inputActions;
		Primary.Requested = (Primary.Ready = true);
		Primary.SilkMaximum = Primary.Data.CurrentSilkMax;
		Primary.HealthMaximum = Primary.Data.CurrentMaxHealth;
		Primary.DeviceLabel = "Principal";
		Primary.Handle = Registry.Register(0, Primary.Identity, unsafeInstance);
		Context = new NativeContext(this);
		Active = this;
		LocalProfiles.Campaign expected = null;
		try
		{
			expected = Profiles.BeginCampaign();
			hooks = NativeHooks.EnsureInstalled(this);
			BindBody(Primary);
			Context.RefreshPrimaryInput();
			Bound = true;
			Inventory.Prepare();
			Scene activeScene = SceneManager.GetActiveScene();
			room = activeScene.name;
			roomHandle = activeScene.handle;
			Manager.UnloadingLevel += OnUnloadingLevel;
			hooks.WriteManifest();
			Lighting.Register(Primary);
			Lighting.Install();
			ScreenEffects.Install();
		}
		catch
		{
			try
			{
				Active = null;
				Inventory.Clear();
				ScreenEffects.Dispose();
				Lighting.Dispose();
				Appearance.Reset();
				try
				{
					// Hooks are process-lifetime (see NativeHooks.EnsureInstalled); unpatching took ~10 s.
				}
				finally
				{
					hooks = null;
					RemoveMarker(unsafeInstance);
					owners.Clear();
					Registry.Clear();
					Primary.Ready = (Primary.Requested = false);
					Primary.Hero = null;
					Primary.Charge = null;
					Bound = false;
				}
			}
			finally
			{
				Profiles.EndCampaign(expected);
			}
			throw;
		}
	}

	internal void Join(int index, InputDevice? device = null)
	{
		if (index < 1 || index > 7)
		{
			throw new ArgumentOutOfRangeException("index");
		}
		PlayerSlot playerSlot = Slots[index];
		if (Removal.Active(playerSlot))
		{
			throw new InvalidOperationException("Esta plaza todavía se está retirando; espera a que termine.");
		}
		if (playerSlot.ExitPending)
		{
			throw new InvalidOperationException("La retirada anterior no terminó. Reinténtala desde F8 antes de reutilizar esta plaza.");
		}
		EnsureBound();
		if (playerSlot.Requested)
		{
			throw new InvalidOperationException("Esta plaza ya está ocupada.");
		}
		if (device == null)
		{
			device = InputDevice.Null;
		}
		HeroActions heroActions = null;
		bool flag = false;
		if (device != InputDevice.Null && !device.IsAttached)
		{
			throw new InvalidOperationException("Conecta primero el mando.");
		}
		try
		{
			heroActions = ((device == InputDevice.Null) ? Controls.Keyboard(index) : Controls.Controller(index, device));
			heroActions.Enabled = false;
			if (device != InputDevice.Null && !Primary.Actions.ExcludeDevices.Contains(device))
			{
				Primary.Actions.ExcludeDevices.Add(device);
				flag = true;
			}
			playerSlot.Data = PlayerDataPartition.Create(Primary.Data);
			playerSlot.PendingShardPickups = 0;
			playerSlot.Data.HasStoredMemoryState = false;
			playerSlot.Data.PreMemoryState = default;
			PlayerDataPartition.ClearAmounts(playerSlot.Data);
			playerSlot.ProfileLoaded = false;
			playerSlot.DeferredProfile = null;
			Memories.Forget(playerSlot);
			playerSlot.Tools.Seed(ToolManager);
			playerSlot.Actions = heroActions;
			playerSlot.OwnsActions = true;
			playerSlot.Device = device;
			playerSlot.DeviceLabel = ((device == InputDevice.Null) ? "Teclado" : device.Name);
			playerSlot.ExcludedDeviceAdded = flag;
			playerSlot.ControllerAttached = device.IsAttached;
			playerSlot.ControllerNeedsNeutral = device != InputDevice.Null;
			playerSlot.Requested = true;
			playerSlot.Error = "";
			Lobby?.Joined(index, device);
			Status = "P" + (index + 1) + " se incorporará cuando haya un lugar seguro.";
			ReportFlow("join", "seat reserved; waiting for safe spawn", index + 1);
		}
		catch
		{
			heroActions?.Destroy();
			if (flag)
			{
				Primary.Actions.ExcludeDevices.Remove(device);
			}
			throw;
		}
	}

	internal void AssignDevice(int index, InputDevice device)
	{
		if (index < 1 || index > 7)
		{
			throw new ArgumentOutOfRangeException("index");
		}
		PlayerSlot playerSlot = Slots[index];
		if (Removal.Active(playerSlot))
		{
			throw new InvalidOperationException("Esta plaza todavía se está retirando; espera a que termine.");
		}
		if (playerSlot.ExitPending)
		{
			throw new InvalidOperationException("La retirada anterior no terminó. Reinténtala desde F8 antes de reutilizar esta plaza.");
		}
		EnsureBound();
		if (!PanelOpen || !playerSlot.Requested || playerSlot.Device == InputDevice.Null)
		{
			throw new InvalidOperationException("Selecciona en F8 un jugador de mando unido.");
		}
		if (device == InputDevice.Null || !device.IsAttached)
		{
			throw new InvalidOperationException("Conecta primero el mando.");
		}
		if (playerSlot.Device == device)
		{
			return;
		}
		PartyLobby lobby = Lobby;
		if (lobby != null && lobby.Reserved(device, index))
		{
			throw new InvalidOperationException("Ese mando está reservado para otra plaza.");
		}
		if (Primary.Actions.Device == device)
		{
			throw new InvalidOperationException("Este mando está fijado a P1.");
		}
		PlayerSlot[] slots = Slots;
		foreach (PlayerSlot playerSlot2 in slots)
		{
			if (playerSlot2 != playerSlot && (playerSlot2.Requested || playerSlot2.ExitPending) && playerSlot2.Device == device)
			{
				throw new InvalidOperationException("Ese mando tiene otro jugador.");
			}
		}
		bool flag = !Primary.Actions.ExcludeDevices.Contains(device);
		if (flag)
		{
			Primary.Actions.ExcludeDevices.Add(device);
		}
		try
		{
			Haptics.Retire(playerSlot);
			InputDevice device2 = playerSlot.Device;
			bool excludedDeviceAdded = playerSlot.ExcludedDeviceAdded;
			playerSlot.Actions.Device = device;
			PartyControllers.ClearOwnInput(playerSlot);
			playerSlot.Device = device;
			playerSlot.DeviceLabel = device.Name;
			playerSlot.ExcludedDeviceAdded = flag;
			playerSlot.ControllerAttached = true;
			playerSlot.ControllerNeedsNeutral = true;
			if (excludedDeviceAdded)
			{
				Primary.Actions.ExcludeDevices.Remove(device2);
			}
			Lobby?.Joined(index, device);
			Status = "Mando de " + Settings.Name(index) + " reasignado. Cierra F8 para continuar.";
		}
		catch
		{
			if (flag)
			{
				Primary.Actions.ExcludeDevices.Remove(device);
			}
			throw;
		}
	}

	internal void Tick()
	{
		if (!Bound)
		{
			Lobby?.Tick();
			if (!Bound)
			{
				return;
			}
		}
		Context.AssertOutside();
		if (!VerifyCampaign())
		{
			return;
		}
		if (!Manager || !Primary.Hero || HeroController.UnsafeInstance != Primary.Hero || Manager.playerData != Primary.Data)
		{
			ResetSession();
			PartyLobby lobby = Lobby;
			Status = ((lobby != null && lobby.Count > 1) ? "La partida cambió. El grupo preparado esperará a la nueva carga." : "La partida cambió. Únete de nuevo desde F8.");
			return;
		}
		Context.RefreshPrimaryInput();
		Lobby?.Tick();
		PrimaryInputMirror.Tick(this);
		SequenceMirror.Tick(this);
		PartyHeroStates.Tick(this);
		WeakWalkPuppet.Tick(this);
		ShadowScripts.Tick(this);
		PartyControllers.Sync(this);
		Appearance.Tick();
		Scene activeScene = SceneManager.GetActiveScene();
		if (activeScene.handle != roomHandle)
		{
			PartyRoomArrival arrival = Arrival;
			if (arrival == null || !arrival.LoadedDestination(activeScene.handle, activeScene.name))
			{
				BeforeUnload();
			}
			room = activeScene.name;
			roomHandle = activeScene.handle;
			Arrival?.Warm(Time.frameCount);
			return;
		}
		bool flag = Manager.isPaused || PanelOpen || !Application.isFocused;
		float unscaledDeltaTime = Time.unscaledDeltaTime;
		Inventory.Tick();
		Inventory.TrySeatedPrimaryShortcut();
		Transitions.Lifetimes.Tick((flag || Inventory.Active) ? 0f : unscaledDeltaTime);
		Transitions.TickWait(unscaledDeltaTime, flag);
		Arrival?.Warm(Time.frameCount);
		SharedWeakness.Tick(this, Time.deltaTime, !Manager.isPaused && !PanelOpen && !Inventory.Active && Application.isFocused);
		WeakEventRecovery.Tick(this, Time.deltaTime, !Manager.isPaused && !PanelOpen && !Inventory.Active && Application.isFocused);
		if (!Manager.isPaused && !PanelOpen && !Inventory.Active && Application.isFocused)
		{
			DialogueHandoff.Tick(this);
		}
		CanvasMessages.Tick(this);
		MenuWindows.Tick(this);
		UiMessages.Tick(this);
		ReceptacleUnlocks.Tick(this);
		InteractionRouting.Tick();
		Performances.Tick();
		StoryEquipment.Tick();
		Memories.Tick();
		Protection.Purge();
		Transports.Tick();
		Death.Tick();
		AbyssWater?.Tick();
		Maggots?.Tick(Time.deltaTime);
		Deliveries.Tick(Time.deltaTime, Time.frameCount, !PanelOpen && !Inventory.Active && !Manager.isPaused && Manager.GameState == GameState.PLAYING && !Manager.IsInSceneTransition && Manager.HasFinishedEnteringScene && !Death.Active && Application.isFocused);
		if (!RoomReady)
		{
			InteractionPrompts?.Clear();
			Platforms.Clear();
			Switches.Tick();
			Triggers.Tick();
			Rescue.CancelAll(returnToSafety: false);
			Camera.RoomUnavailable();
			return;
		}
		PlayerSlot[] slots = Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (Removal.Active(playerSlot) || !playerSlot.Requested)
			{
				continue;
			}
			PartyRoomArrival arrival2 = Arrival;
			if (arrival2 != null && arrival2.Holds(playerSlot))
			{
				continue;
			}
			if (playerSlot.Ready && (bool)playerSlot.Hero)
			{
				bool flag2 = !playerSlot.Connected || (playerSlot.Index != 0 && Compatibility.BlocksInput);
				if (flag2 != playerSlot.Suspended)
				{
					playerSlot.Suspended = flag2;
					if (flag2)
					{
						Haptics.Retire(playerSlot);
					}
					Rigidbody2D body = playerSlot.Hero.Body;
					if (body.bodyType != RigidbodyType2D.Static)
					{
						body.linearVelocity = Vector2.zero;
					}
					body.simulated = (flag2 ? playerSlot.Simulation.Hold(body.simulated) : playerSlot.Simulation.Release(body.simulated));
					PartyControllers.ClearOwnInput(playerSlot);
				}
				NativeHooks.ClearInterruptedHits(this, playerSlot);
				Checkpoints.Tick(playerSlot, Time.unscaledTime);
			}
			if (playerSlot.CarriedKnockout >= 0 && GameplayAllowed && playerSlot.Connected && !playerSlot.Suspended)
			{
				Recovery.RestoreCarriedKnockout(playerSlot);
			}
			if (playerSlot.Index == 0)
			{
				continue;
			}
			if (playerSlot.Error.Length > 0)
			{
				if (Inventory.Owner == playerSlot)
				{
					playerSlot.Actions.Enabled = false;
					Inventory.RequestClose();
				}
				else if (playerSlot.Ready || playerSlot.Initializing)
				{
					RetireBody(playerSlot);
				}
				continue;
			}
			if (playerSlot.Ready && !playerSlot.Hero)
			{
				RetireBody(playerSlot);
				playerSlot.Error = "El cuerpo desapareció; retira esta plaza y vuelve a unirla.";
				continue;
			}
			if (!playerSlot.Ready && !playerSlot.Initializing && playerSlot.Connected)
			{
				PartyRoomArrival arrival3 = Arrival;
				if ((arrival3 == null || !arrival3.WaitingForArrival(playerSlot)) && Time.unscaledTime >= nextSpawn)
				{
					bool flag3 = SharedWeakness.JoinAnchor(this, playerSlot) != null && !PanelOpen && !Inventory.Active && !flag && !Compatibility.BlocksInput && !Transitions.Starting;
					if ((!PanelOpen && GuestEntryAllowed) | flag3)
					{
						try
						{
							Spawn(playerSlot);
						}
						catch (Exception ex)
						{
							playerSlot.Error = ex.Message;
							log.LogError("P" + (playerSlot.Index + 1) + " spawn: " + ex);
							RetireBody(playerSlot);
						}
						nextSpawn = Mathf.Max(nextSpawn, Time.unscaledTime + 0.15f);
						break;
					}
				}
			}
			if (!playerSlot.Ready || !playerSlot.Hero)
			{
				continue;
			}
			playerSlot.Actions.Enabled = MenuInput.ActionsAllowed(playerSlot, GameplayAllowed);
			if (Time.unscaledTime >= playerSlot.NextUnlockSync)
			{
				PlayerDataPartition.ShareUnlocks(Primary.Data, playerSlot.Data);
				playerSlot.NextUnlockSync = Time.unscaledTime + 0.75f;
				ApplyAppearance(playerSlot);
			}
			if (playerSlot.HealthBase != Primary.Data.maxHealthBase)
			{
				using (Context.Enter(playerSlot))
				{
					playerSlot.Hero.CharmUpdate();
					playerSlot.HealthBase = Primary.Data.maxHealthBase;
				}
			}
		}
		FleaGames?.Tick();
		ParticleHits?.Tick(roomHandle);
		Benches.Tick();
		Transitions.Tick();
		Arenas?.Tick(Time.deltaTime);
		Recovery.Tick();
		Rescue.Tick();
		Rescue.TickOffscreen();
		Switches.Tick();
		Platforms.Tick();
		Triggers.Tick();
		InteractionPrompts?.Tick();
		slots = Slots;
		foreach (PlayerSlot playerSlot2 in slots)
		{
			Protection.Advance(playerSlot2, Time.deltaTime, PresentationAllowed && !PanelOpen && !Transitions.Starting && playerSlot2.Ready && playerSlot2.Connected && !playerSlot2.Suspended && !playerSlot2.Down && !playerSlot2.WaitingForExit && !Rescue.IsGhost(playerSlot2));
		}
	}

	internal bool VerifyCampaign()
	{
		if (Profiles.CampaignSelected)
		{
			return true;
		}
		ResetSession();
		PartyLobby lobby = Lobby;
		Status = ((lobby != null && lobby.Count > 1) ? "La partida cambió. El grupo preparado esperará a la nueva carga." : "La partida cambió. Únete de nuevo desde F8.");
		return false;
	}

	internal bool IsCurrent(PlayerSlot p)
	{
		if (Registry.TryGet(p.Handle, out HeroController actor))
		{
			return (object)actor == p.Hero;
		}
		return false;
	}

	internal PlayerSlot? Resolve(object? obj)
	{
		if (obj is Fsm fsm)
		{
			if (ActorFsmOwnership.TryOwner(this, fsm, out PlayerSlot player))
			{
				return player;
			}
			if (NativeControlOwners.TryOwner(this, fsm, out PlayerSlot player2))
			{
				return player2;
			}
			obj = fsm.Owner;
		}
		if (obj is GameObject gameObject)
		{
			// Destroyed GameObjects still pass the C# type test; .transform on them throws.
			if (!gameObject)
			{
				return null;
			}
			obj = gameObject.transform;
		}
		if (!(obj is Component component) || !component)
		{
			return null;
		}
		if (!owners.TryGetValue(component, out ActorMarker value))
		{
			value = component.GetComponentInParent<ActorMarker>();
			if ((bool)value)
			{
				owners[component] = value;
			}
		}
		PlayerSlot playerSlot = (value ? value.Slot : null);
		if (playerSlot == null || !(playerSlot.Handle == value.Handle) || !IsCurrent(playerSlot))
		{
			return null;
		}
		return playerSlot;
	}

	internal bool RetiredSource(GameObject? body)
	{
		if (!body)
		{
			return false;
		}
		ActorMarker componentInParent = body.GetComponentInParent<ActorMarker>();
		if ((bool)componentInParent)
		{
			if (componentInParent.Slot != null)
			{
				if (!(componentInParent.Handle != componentInParent.Slot.Handle))
				{
					return !IsCurrent(componentInParent.Slot);
				}
				return true;
			}
			return componentInParent.IsBody;
		}
		return false;
	}

	internal void ForgetTemporaryMarker(ActorMarker marker)
	{
		KeyValuePair<Component, ActorMarker>[] array = owners.ToArray();
		for (int i = 0; i < array.Length; i++)
		{
			KeyValuePair<Component, ActorMarker> keyValuePair = array[i];
			if ((object)keyValuePair.Value == marker)
			{
				owners.Remove(keyValuePair.Key);
			}
		}
	}

	internal bool IsHud(Component component)
	{
		GameCameras silentInstance = GameCameras.SilentInstance;
		if ((bool)silentInstance && (bool)silentInstance.hudCamera)
		{
			return component.transform.IsChildOf(silentInstance.hudCamera.transform);
		}
		return false;
	}

	internal PlayerSlot? ResolveDelegateOwner(object? value)
	{
		PlayerSlot playerSlot = Resolve(value);
		if (playerSlot != null || value == null)
		{
			return playerSlot;
		}
		PlayerSlot playerSlot2 = null;
		FieldInfo[] fields = value.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
		foreach (FieldInfo fieldInfo in fields)
		{
			if (!typeof(Component).IsAssignableFrom(fieldInfo.FieldType) && fieldInfo.FieldType != typeof(PlayerSlot))
			{
				continue;
			}
			object value2 = fieldInfo.GetValue(value);
			PlayerSlot playerSlot3 = (value2 as PlayerSlot) ?? Resolve(value2);
			if (playerSlot3 != null)
			{
				if (playerSlot2 != null && playerSlot2 != playerSlot3)
				{
					return null;
				}
				playerSlot2 = playerSlot3;
			}
		}
		return playerSlot2;
	}

	internal void BindBody(PlayerSlot p)
	{
		p.Charge = p.Hero.GetComponentInChildren<HeroChargeEffects>(includeInactive: true);
		if ((bool)p.Charge)
		{
			ChargeEffectsOwnership.Bind(this, p, p.Charge);
		}
		p.Talk = p.Hero.GetComponent<HeroTalkAnimation>();
		p.Reaction = p.Hero.GetComponent<CollectableItemHeroReaction>();
		HeroPerformanceRegion componentInChildren = p.Hero.GetComponentInChildren<HeroPerformanceRegion>(includeInactive: true);
		PartyPerformances performances = Performances;
		PlayerSlot p2 = p;
		object? region;
		if ((bool)componentInChildren)
		{
			region = componentInChildren;
		}
		else
		{
			region = ((p.Index == 0) ? Performances.PrimaryFallback : null);
		}
		performances.Bind(p2, region);
		ActorMarker actorMarker = p.Hero.GetComponent<ActorMarker>() ?? p.Hero.gameObject.AddComponent<ActorMarker>();
		actorMarker.Slot = p;
		actorMarker.Handle = p.Handle;
		actorMarker.IsBody = true;
		Component[] componentsInChildren = p.Hero.GetComponentsInChildren<Component>(includeInactive: true);
		foreach (Component component in componentsInChildren)
		{
			if ((bool)component)
			{
				owners[component] = actorMarker;
				if (component is PlayMakerFSM playMakerFSM)
				{
					ActorFsmOwnership.Bind(this, p, playMakerFSM.Fsm);
				}
				if (component is WitchBindEffects effect)
				{
					WitchBindOwnership.Bind(this, p, effect);
				}
			}
		}
		hooks?.EnsureActorTypes(p.Hero.gameObject);
		Appearance.Register(p);
		ScreenEffects?.Register(p);
	}

	internal void PrepareInventory(GameObject root)
	{
		hooks?.EnsureInventoryTypes(root);
	}

	internal void BindPooled(GameObject body, PlayerSlot p, bool bodyVisual = false, bool sceneStrike = false)
	{
		ActorMarker actorMarker = body.GetComponent<ActorMarker>() ?? body.AddComponent<ActorMarker>();
		actorMarker.Slot = p;
		actorMarker.Handle = p.Handle;
		actorMarker.IsBody = false;
		actorMarker.IsBodyVisual = bodyVisual;
		actorMarker.IsSceneStrike = sceneStrike;
		pooled[body] = actorMarker;
		Component[] componentsInChildren = body.GetComponentsInChildren<Component>(includeInactive: true);
		foreach (Component component in componentsInChildren)
		{
			if ((bool)component)
			{
				owners[component] = actorMarker;
				if (component is WitchBindEffects effect)
				{
					WitchBindOwnership.Bind(this, p, effect);
				}
			}
		}
		hooks?.EnsureActorTypes(body);
		Appearance.RegisterRoot(p, body);
	}

	internal void ForgetPooled(GameObject body)
	{
		if (!pooled.TryGetValue(body, out ActorMarker value))
		{
			return;
		}
		Appearance.DetachRoot(body);
		Component[] componentsInChildren = body.GetComponentsInChildren<Component>(includeInactive: true);
		foreach (Component component in componentsInChildren)
		{
			if ((bool)component)
			{
				owners.Remove(component);
			}
		}
		value.Slot = null;
		value.IsBodyVisual = (value.IsSceneStrike = false);
		pooled.Remove(body);
	}

	internal GameObject? PersonalNailStrike(PlayerSlot owner, GameObject template, PlayerSlot source, bool activate)
	{
		if (owner.NailStrikes.TryGetValue(template, out GameObject value) && (bool)value)
		{
			return value;
		}
		if (!activate || !IsCurrent(owner) || !IsCurrent(source))
		{
			return null;
		}
		GameObject gameObject = new GameObject("Local8 Nail Art staging");
		gameObject.SetActive(value: false);
		GameObject gameObject2 = null;
		ActorPreparation actorPreparation = new ActorPreparation(this, owner);
		try
		{
			Vector3 localPosition = source.Hero.transform.InverseTransformPoint(template.transform.position);
			Quaternion localRotation = Quaternion.Inverse(source.Hero.transform.rotation) * template.transform.rotation;
			gameObject2 = UnityEngine.Object.Instantiate(template, gameObject.transform);
			gameObject2.SetActive(value: false);
			gameObject2.transform.SetParent(owner.Hero.transform, worldPositionStays: false);
			gameObject2.transform.localPosition = localPosition;
			gameObject2.transform.localRotation = localRotation;
			if (!actorPreparation.Current)
			{
				UnityEngine.Object.Destroy(gameObject2);
				return null;
			}
			owner.NailStrikes[template] = gameObject2;
			return gameObject2;
		}
		catch
		{
			if ((bool)gameObject2)
			{
				UnityEngine.Object.Destroy(gameObject2);
			}
			throw;
		}
		finally
		{
			UnityEngine.Object.Destroy(gameObject);
		}
	}

	private void ClearNailStrikes(PlayerSlot p)
	{
		if (p.NailStrikes.Count == 0)
		{
			return;
		}
		GameObject[] array = p.NailStrikes.Values.ToArray();
		p.NailStrikes.Clear();
		GameObject[] array2 = array;
		foreach (GameObject gameObject in array2)
		{
			if (!gameObject)
			{
				continue;
			}
			try
			{
				gameObject.SetActive(value: false);
			}
			finally
			{
				try
				{
					ForgetPooled(gameObject);
				}
				finally
				{
					UnityEngine.Object.Destroy(gameObject);
				}
			}
		}
	}

	private void Spawn(PlayerSlot p)
	{
		try
		{
			SceneHeroBindings.AdoptRunningScripts(this, p);
		}
		catch (Exception ex)
		{
			ReportFlow("scene-hero", "adopting running scene scripts failed: " + ex.GetBaseException().Message, p.Index + 1);
		}
		if (!Landing.JoinPoint(p, out var point))
		{
			Status = "Buscando suelo";
			nextSpawn = Time.unscaledTime + 1f;
			return;
		}
		GameObject gameObject = Arrival?.TakePrepared(p) ?? PrepareBody();
		if (!gameObject)
		{
			Status = "Preparando los cuerpos del grupo…";
		}
		else
		{
			ActivateBody(p, gameObject, point, arriving: false);
		}
	}

	internal GameObject? PrepareBody()
	{
		AsyncOperationHandle<GameObject> asyncOperationHandle = Manager.LoadHeroPrefab();
		if (!asyncOperationHandle.IsDone)
		{
			return null;
		}
		if (!asyncOperationHandle.IsValid() || !asyncOperationHandle.Result)
		{
			throw new InvalidOperationException("El prefab nativo de Hornet no está disponible.");
		}
		GameObject gameObject = new GameObject("Local8.InactiveStaging");
		GameObject gameObject2 = null;
		try
		{
			gameObject.SetActive(value: false);
			gameObject2 = UnityEngine.Object.Instantiate(asyncOperationHandle.Result, gameObject.transform);
			gameObject2.SetActive(value: false);
			gameObject2.transform.SetParent(null);
			UnityEngine.Object.DontDestroyOnLoad(gameObject2);
			return gameObject2;
		}
		catch
		{
			if ((bool)gameObject2)
			{
				UnityEngine.Object.Destroy(gameObject2);
			}
			throw;
		}
		finally
		{
			UnityEngine.Object.Destroy(gameObject);
		}
	}

	internal void ActivateBody(PlayerSlot p, GameObject body, Vector3 point, bool arriving)
	{
		bool flag = false;
		ActorPreparation actorPreparation = default;
		try
		{
			body.name = "Hornet Local8 P" + (p.Index + 1);
			HeroController component = body.GetComponent<HeroController>();
			if (!component)
			{
				throw new InvalidOperationException("Prefab sin HeroController.");
			}
			p.References.Clear();
			p.Simulation.Reset();
			p.Recovery.Reset();
			p.Bounce = BounceGlobals.Empty;
			p.Suspended = false;
			p.Hero = component;
			p.Handle = Registry.Register(p.Index, p.Identity, component);
			flag = true;
			actorPreparation = new ActorPreparation(this, p);
			p.Initializing = true;
			p.Ready = false;
			p.Down = false;
			p.Queue = new float[Primary.Queue.Length];
			p.Cancellables = new UniqueList<ICancellable>();
			PlayerDataPartition.CopyWorld(Primary.Data, p.Data);
			p.Data.atBench = (p.Data.isInventoryOpen = (p.Data.disablePause = false));
			component.playerData = p.Data;
			component.transform.position = point;
			p.SafePoint = point;
			p.HasSafePoint = !arriving;
			if (arriving)
			{
				p.Data.hazardRespawnLocation = default;
				body.GetComponent<Rigidbody2D>().simulated = false;
				p.Actions.Enabled = false;
				Arrival.Activating(p);
			}
			BindBody(p);
			if (!actorPreparation.Current)
			{
				return;
			}
			using (Context.Enter(p))
			{
				body.SetActive(value: true);
				if (actorPreparation.Current)
				{
					BindBody(p);
				}
			}
		}
		catch
		{
			if (flag && actorPreparation.Current)
			{
				RetireBody(p);
			}
			else if (!flag && (bool)body)
			{
				if ((object)p.Hero == body.GetComponent<HeroController>())
				{
					p.Hero = null;
				}
				UnityEngine.Object.Destroy(body);
			}
			throw;
		}
	}

	internal void Started(PlayerSlot p)
	{
		if (p.Index == 0 || !p.Initializing || p.Error.Length > 0)
		{
			return;
		}
		p.Initializing = false;
		p.Ready = true;
		p.Down = false;
		p.Hero.SceneInit();
		p.Hero.ResetState();
		p.Hero.ResetSceneExitedStates();
		p.Hero.isHeroInPosition = true;
		p.Hero.cState.transitioning = false;
		p.Hero.RegainControl();
		p.Hero.StartAnimationControl();
		FieldAccess.Field(typeof(HeroController), "hasSilkSpoolAppeared").SetValue(p.Hero, FieldAccess.Field(typeof(HeroController), "hasSilkSpoolAppeared").GetValue(Primary.Hero));
		if ((bool)p.Hero.vignette)
		{
			p.Hero.vignette.enabled = false;
		}
		PartyRoomArrival arrival = Arrival;
		if (arrival == null || !arrival.Holds(p))
		{
			p.Hero.SetHazardRespawn(p.Hero.transform.position, p.Hero.cState.facingRight);
		}
		Protection.Grant(p, 1.0);
		p.HealthBase = p.Data.maxHealthBase;
		if (p.Data.health <= 0)
		{
			p.Data.health = p.Data.CurrentMaxHealth;
		}
		if (!p.ProfileLoaded)
		{
			try
			{
				Profiles.Load(p);
			}
			catch (InvalidDataException ex)
			{
				log.LogWarning("P" + (p.Index + 1) + " profile ignored: " + ex.Message);
			}
			catch (JsonException ex2)
			{
				log.LogWarning("P" + (p.Index + 1) + " profile ignored: " + ex2.Message);
			}
			p.ProfileLoaded = true;
		}
		StoryEquipment.Started(p);
		Memories.Started(p);
		Maggots?.Restore(p);
		p.SilkMaximum = p.Data.CurrentSilkMax;
		p.HealthMaximum = p.Data.CurrentMaxHealth;
		SharedWeakness.Joined(this, p);
		ApplyAppearance(p);
		Lighting.Register(p);
		ScreenEffects.Register(p);
		PartyRoomArrival arrival2 = Arrival;
		if (arrival2 == null || !arrival2.Holds(p))
		{
			IgnorePartyCollisions(p);
		}
		Status = "P" + (p.Index + 1) + " preparado · " + Count + "/8";
		log.LogInfo(Status);
		hooks?.WriteManifest();
	}

	internal void IgnorePartyCollisions(PlayerSlot p)
	{
		Collider2D component = p.Hero.GetComponent<Collider2D>();
		if (!component)
		{
			return;
		}
		PlayerSlot[] slots = Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot != p && playerSlot.Ready && (bool)playerSlot.Hero)
			{
				Collider2D component2 = playerSlot.Hero.GetComponent<Collider2D>();
				if ((bool)component2)
				{
					Physics2D.IgnoreCollision(component, component2);
				}
			}
		}
	}

	internal void PresentArrival()
	{
		if (!Bound)
		{
			return;
		}
		try
		{
			Arrival?.Present(Time.unscaledDeltaTime);
		}
		catch (Exception error)
		{
			ReportArrivalError(Primary, "presentación", error);
			Arrival?.Cancel();
		}
	}

	internal void ReportArrivalError(PlayerSlot p, string phase, Exception error)
	{
		log?.LogWarning("COOP_ARRIVAL P" + (p.Index + 1) + " " + phase + " " + error);
		Trace?.Record("arrival", phase + " " + error.GetBaseException().Message, p.Index + 1);
	}

	internal void ApplyAppearance(PlayerSlot p)
	{
		Appearance.Register(p);
	}

	internal void UpdateQueue(PlayerSlot p)
	{
		if (p.Index != 0 && p.Ready)
		{
			PartyRoomArrival arrival = Arrival;
			if ((arrival == null || !arrival.Holds(p)) && p.QueueFrame != Time.frameCount)
			{
				p.QueueFrame = Time.frameCount;
				updateQueue(Input);
				playingInput(Input);
				p.SilkMaximum = p.Data.CurrentSilkMax;
				p.HealthMaximum = p.Data.CurrentMaxHealth;
			}
		}
	}

	internal void CancelOwnedActions(PlayerSlot p, bool preserveDamage = false)
	{
		ActionCleanup.Cancel(p, preserveDamage);
	}

	internal IEnumerator Recover(PlayerSlot p, bool hazard)
	{
		Recovery.Begin(p, hazard);
		yield break;
	}

	internal void RestoreActor(PlayerSlot p, bool preserveDamage = false, bool preserveHazardMarker = false)
	{
		using (Context.Enter(p))
		{
			ActorDamageState actorDamageState = new ActorDamageState(this, p);
			p.Hero.ResetState();
			p.Hero.CancelDamageRecoil();
			p.Hero.ResetAirMoves();
			p.Hero.ResetHardLandingTimer();
			p.Hero.ResetVelocity();
			p.Hero.AffectedByGravity(gravityApplies: true);
			SetSimulation(p, value: true);
			p.Hero.cState.dead = (p.Hero.cState.hazardDeath = (p.Hero.cState.hazardRespawning = (p.Hero.cState.transitioning = false)));
			p.Hero.isHeroInPosition = true;
			p.Hero.RegainControl();
			p.Hero.StartAnimationControl();
			if (preserveDamage)
			{
				actorDamageState.Restore();
			}
			else
			{
				p.Hero.SetDamageMode(DamageMode.FULL_DAMAGE);
			}
			p.Data.disablePause = false;
			if (!preserveHazardMarker)
			{
				p.Hero.SetHazardRespawn(p.Hero.transform.position, p.Hero.cState.facingRight);
			}
			p.Actions.ClearInputState();
			Array.Clear(p.Queue, 0, p.Queue.Length);
		}
	}

	internal void SetSimulation(PlayerSlot p, bool value)
	{
		HeroController hero = p.Hero;
		if ((bool)hero)
		{
			Rigidbody2D body = hero.Body;
			if ((bool)body)
			{
				body.simulated = p.Simulation.Set(value);
			}
		}
	}

	internal void ReportFlow(string category, string detail, int player = 0)
	{
		Trace?.Record(category, detail, player);
		log?.LogInfo("COOP_" + category.ToUpperInvariant() + " P" + player + " " + detail);
	}

	internal void CancelWorldRoutines()
	{
		List<Exception> list = new List<Exception>();
		WorldRoutine[] array = WorldRoutines.ToArray();
		foreach (WorldRoutine worldRoutine in array)
		{
			try
			{
				worldRoutine.Dispose();
			}
			catch (Exception item)
			{
				list.Add(item);
			}
		}
		if (list.Count > 0)
		{
			throw new AggregateException("Local8 world routine cleanup", list);
		}
	}

	internal bool FlushConfig()
	{
		if (configuration == null)
		{
			return true;
		}
		try
		{
			configuration.Save();
			return true;
		}
		catch (IOException ex)
		{
			Status = "No se pudieron guardar los ajustes: " + ex.Message;
			log.LogWarning(Status);
		}
		catch (UnauthorizedAccessException ex2)
		{
			Status = "No se pudieron guardar los ajustes: " + ex2.Message;
			log.LogWarning(Status);
		}
		return false;
	}

	internal void UpdatePanel()
	{
		try
		{
			bool open = PanelOpen || Inventory.EquipmentVisible;
			PanelInput.TickPrimary(open);
			for (int i = 1; i < 8; i++)
			{
				PlayerSlot playerSlot = Slots[i];
				PanelInput.Sync(i, playerSlot.Requested ? playerSlot.Actions : null, playerSlot.Device, open, Application.isFocused);
			}
		}
		finally
		{
			PanelPause.Tick(PanelOpen);
		}
	}

	internal void SetPanel(bool open)
	{
		bool panelOpen = PanelOpen;
		PanelOpen = open;
		try
		{
			if (panelOpen != open && Bound)
			{
				PlayerSlot[] slots = Slots;
				foreach (PlayerSlot playerSlot in slots)
				{
					if (playerSlot.Requested && playerSlot.Actions != null)
					{
						playerSlot.ClearNailArtInput();
						playerSlot.Actions.ClearInputState();
						Array.Clear(playerSlot.Queue, 0, playerSlot.Queue.Length);
						playerSlot.ForceDreamRepress = true;
					}
				}
			}
			UpdatePanel();
		}
		finally
		{
			if (panelOpen && !open)
			{
				FlushConfig();
			}
		}
	}

	private static void RemoveMarker(HeroController hero)
	{
		if ((bool)hero)
		{
			ActorMarker component = hero.GetComponent<ActorMarker>();
			if ((bool)component)
			{
				component.Slot = null;
			}
		}
	}

	internal void ForgetSafePoints()
	{
		Checkpoints?.Clear();
		PlayerSlot[] slots = Slots;
		foreach (PlayerSlot obj in slots)
		{
			obj.HasSafePoint = false;
			obj.LastSafeCheck = 0f;
		}
	}

	private void OnUnloadingLevel()
	{
		// Exit-held bodies are NOT released here: GameManager raises UnloadingLevel as the fade-out starts,
		// which re-showed P1 at the bottom of the rope. PartyTransitions releases them on Unity's
		// sceneUnloaded/activeSceneChanged, behind the black screen.
		DepartureMotion[] motions = ((!Bound) ? null : Arrival?.CaptureDepartures());
		BeforeUnload();
		if (Bound)
		{
			try
			{
				Arrival?.BeginLoad(motions);
			}
			catch (Exception error)
			{
				ReportArrivalError(Primary, "descarga nativa", error);
			}
		}
	}

	private void BeforeUnload()
	{
		if (!Bound)
		{
			return;
		}
		PlayerSlot[] slots = Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot.Index != 0 && playerSlot.Requested && playerSlot.Ready && IsCurrent(playerSlot) && (bool)playerSlot.Hero)
			{
				playerSlot.InfestationFromPreviousRoom = !playerSlot.Down && playerSlot.Hero.cState.isMaggoted;
			}
		}
		Recovery.CaptureKnockouts();
		Arenas?.Clear();
		SharedWeakness.Clear(this);
		WeakEventRecovery.Clear(this);
		DialogueHandoff.Clear(this);
		CanvasMessages.WorldChanged(this);
		MenuWindows.WorldChanged(this);
		UiMessages.WorldChanged(this);
		ReceptacleUnlocks.Clear(this);
		AnimationCallbacks.WorldChanged(this);
		CinematicRestoration.WorldChanged(this);
		Damage?.ResetTags();
		Death.Reset();
		ForgetSafePoints();
		Cleanup(() =>
		{
			Arrival?.Clear();
		});
		Cleanup(() =>
		{
			ClearNailStrikes(Primary);
		});
		Cleanup(() =>
		{
			Recovery.LeavingScene(Primary);
		});
		Cleanup(InteractionPrompts.Clear);
		Cleanup(ScreenEffects.Reset);
		if ((bool)Primary.Hero)
		{
			Cleanup(() =>
			{
				ScreenEffects.Register(Primary);
			});
		}
		Cleanup(AbyssWater.Clear);
		Cleanup(() =>
		{
			Maggots?.Clear();
			Frost?.Clear();
			FleaGames?.ResetRoom();
		});
		Cleanup(Performances.StopAll);
		Cleanup(Transports.Clear);
		Cleanup(PanelPause.Dispose);
		Cleanup(UnloadCallbacks.Flush);
		Cleanup(Inventory.Clear);
		Benches.Clear();
		Cleanup(Transitions.CancelAll);
		Cleanup(Transitions.Lifetimes.Clear);
		Cleanup(Recovery.CancelAll);
		Cleanup(Bounces.Clear);
		Cleanup(() =>
		{
			ParticleHits?.Clear();
		});
		Cleanup(Switches.Clear);
		Cleanup(Platforms.Clear);
		Cleanup(Triggers.Clear);
		Cleanup(CancelWorldRoutines);
		Cleanup(Haptics.Release);
		Cleanup(() =>
		{
			Rescue.CancelAll(returnToSafety: false);
		});
		Cleanup(Protection.Dispose);
		Cleanup(Camera.Reset);
		Enemies.Clear();
		Interactions.Clear();
		InteractionRouting.Clear();
		Cleanup(Contacts.Clear);
		Cleanup(Surfaces.Clear);
		Cleanup(Lighting.Reset);
		if ((bool)Primary.Hero)
		{
			Lighting.Register(Primary);
		}
		slots = Slots;
		foreach (PlayerSlot p in slots)
		{
			if (p.Index == 0 || !p.Requested)
			{
				continue;
			}
			Save(p);
			try
			{
				RetireBody(p);
			}
			catch (Exception ex)
			{
				p.Error = "Error al descargar el cuerpo: " + ex.Message;
				log.LogError(ex);
				if ((bool)p.Hero)
				{
					GameObject body = p.Hero.gameObject;
					Cleanup(() =>
					{
						using (Context.Enter(p))
						{
							p.Hero.StopAllCoroutines();
							body.SetActive(value: false);
						}
					});
					Cleanup(() =>
					{
						UnityEngine.Object.Destroy(body);
					});
				}
				Registry.Retire(p.Handle);
				p.Hero = null;
				p.Charge = null;
				p.Ready = (p.Initializing = false);
			}
		}
		Slides.Clear();
		void Cleanup(Action action)
		{
			try
			{
				action();
			}
			catch (Exception ex2)
			{
				log.LogError("Local8 level cleanup: " + ex2);
			}
		}
	}

	internal void RetireBody(PlayerSlot p)
	{
		using SlotRemoval.Ticket ticket = Removal.BeginBody(p);
		if (ticket == null)
		{
			return;
		}
		p.ClearNailArtInput();
		Arrival?.Forget(p);
		ReceptacleUnlocks.Retire(this, p);
		SharedWeakness.Retire(this, p);
		CanvasMessages.Retire(this, p);
		MenuWindows.Retire(this, p);
		UiMessages.Retire(this, p);
		Transitions.Lifetimes.Retire(p);
		AbyssWater?.Retire(p);
		Maggots?.Retire(p);
		Frost?.Retire(p);
		FleaGames?.Retire(p);
		InteractionPrompts?.Retire(p);
		ScreenEffects?.Retire(p);
		Slides?.Retire(p);
		Deliveries.RetireBody(p);
		Performances.Retire(p);
		Transports.Retire(p);
		ClearNailStrikes(p);
		if (Inventory.Owner == p)
		{
			Inventory.Clear();
		}
		Switches.Retire(p);
		Platforms.Retire(p);
		Triggers.Retire(p);
		Bounces.Retire(p);
		Recovery.Cancel(p);
		Rescue.Cancel(p, returnToSafety: false);
		Protection.Clear(p);
		Benches.Retire(p);
		Transitions.Cancel(p);
		UnloadCallbacks.Retire(p);
		InteractionRouting.Retire(p);
		Interactions.Retire(p);
		p.References.Clear();
		Lighting.Retire(p);
		Appearance.Retire(p);
		Haptics.Retire(p);
		p.Simulation.Reset();
		p.Suspended = false;
		if (!p.Hero)
		{
			Contacts.Retire(p);
			Surfaces.Retire(p);
			Registry.Retire(p.Handle);
			OwnedRoutine[] array = p.Routines.ToArray();
			for (int i = 0; i < array.Length; i++)
			{
				array[i].Dispose();
			}
			p.Ready = (p.Initializing = false);
			p.Hero = null;
			p.Charge = null;
			return;
		}
		using (Context.Enter(p))
		{
			KeyValuePair<GameObject, ActorMarker>[] array2 = pooled.ToArray();
			for (int i = 0; i < array2.Length; i++)
			{
				KeyValuePair<GameObject, ActorMarker> keyValuePair = array2[i];
				if (keyValuePair.Value.Slot == p && (bool)keyValuePair.Key)
				{
					if (keyValuePair.Value.IsSceneStrike)
					{
						keyValuePair.Key.SetActive(value: false);
					}
					else
					{
						ObjectPool.Recycle(keyValuePair.Key);
					}
					ForgetPooled(keyValuePair.Key);
				}
			}
			p.Hero.StopAllCoroutines();
			p.Hero.gameObject.SetActive(value: false);
			OwnedRoutine[] array = p.Routines.ToArray();
			for (int i = 0; i < array.Length; i++)
			{
				array[i].Dispose();
			}
		}
		Contacts.Retire(p);
		Surfaces.Retire(p);
		Registry.Retire(p.Handle);
		Component[] componentsInChildren = p.Hero.GetComponentsInChildren<Component>(includeInactive: true);
		foreach (Component component in componentsInChildren)
		{
			if ((bool)component)
			{
				owners.Remove(component);
			}
		}
		GameObject gameObject = p.Hero.gameObject;
		p.Hero = null;
		p.Charge = null;
		p.Ready = (p.Initializing = (p.HasSafePoint = false));
		p.Rescue.Reset();
		UnityEngine.Object.Destroy(gameObject);
		if (Count < 2)
		{
			Camera.Reset();
		}
	}

	internal void Save(PlayerSlot p)
	{
		TrySave(p);
	}

	internal bool TrySave(PlayerSlot p)
	{
		if (p.Index > 0 && !p.ProfileLoaded)
		{
			return true;
		}
		try
		{
			Profiles.Save(p);
			return true;
		}
		catch (Exception ex)
		{
			Status = "No se pudo guardar el perfil de P" + (p.Index + 1) + ". El equipo sigue aplicado en esta sesión.";
			log?.LogWarning("P" + (p.Index + 1) + " profile: " + ex);
			return false;
		}
	}

	internal void Leave(int index)
	{
		if (index < 1 || index > 7)
		{
			return;
		}
		PlayerSlot p = Slots[index];
		using SlotRemoval.Ticket ticket = Removal.BeginLeave(p);
		if (ticket != null)
		{
			if (Inventory.Active)
			{
				throw new InvalidOperationException("Cierra el inventario antes de retirar jugadores.");
			}
			SlotExit slotExit = new SlotExit(this, p);
			if (!TrySave(p))
			{
				throw new InvalidOperationException("No se pudo guardar el perfil de P" + (index + 1) + ". La retirada se ha cancelado; corrige el problema y vuelve a intentarlo.");
			}
			slotExit.Require();
			Deliveries.Leaving(p);
			slotExit.Require();
			p.Requested = false;
			p.CarriedKnockout = -1;
			p.InfestationFromPreviousRoom = false;
			slotExit.RetireAndRelease(() =>
			{
				RetireBody(p);
			});
			if (!resetting)
			{
				Lobby?.Remove(index);
			}
		}
	}

	private void ResetSession()
	{
		if (!Bound)
		{
			return;
		}
		SharedWeakness.Clear(this);
		WeakEventRecovery.Clear(this);
		DialogueHandoff.Clear(this);
		CanvasMessages.WorldChanged(this);
		MenuWindows.WorldChanged(this);
		UiMessages.WorldChanged(this);
		ReceptacleUnlocks.Clear(this);
		AnimationCallbacks.WorldChanged(this);
		CinematicRestoration.WorldChanged(this);
		Damage?.ResetTags();
		LocalProfiles.Campaign currentCampaign = Profiles.CurrentCampaign;
		List<Exception> failures = new List<Exception>();
		try
		{
			resetting = true;
			Cleanup(() =>
			{
				Arenas?.Clear();
			});
			Cleanup(() =>
			{
				if ((bool)Manager)
				{
					Manager.UnloadingLevel -= OnUnloadingLevel;
				}
			});
			Cleanup(() =>
			{
				Arrival?.Clear();
			});
			Cleanup(InteractionPrompts.Clear);
			Cleanup(ScreenEffects.Dispose);
			Slides.Clear();
			Cleanup(AbyssWater.Clear);
			Cleanup(() =>
			{
				Maggots?.Clear();
				Frost?.Clear();
				FleaGames?.ResetRoom();
			});
			Death.Reset();
			Cleanup(Transports.Clear);
			Cleanup(PanelPause.Dispose);
			Cleanup(PanelInput.Dispose);
			Cleanup(Inventory.Clear);
			Benches.Clear();
			Cleanup(Transitions.CancelAll);
			Cleanup(Transitions.Lifetimes.Clear);
			Cleanup(Recovery.CancelAll);
			Cleanup(() =>
			{
				Rescue.CancelAll(returnToSafety: false);
			});
			Cleanup(Protection.Dispose);
			Cleanup(UnloadCallbacks.Clear);
			Interactions.Clear();
			InteractionRouting.Clear();
			Cleanup(CancelWorldRoutines);
			Cleanup(Haptics.Release);
			PlayerSlot[] slots = Slots;
			foreach (PlayerSlot p in slots)
			{
				if (p.Index != 0 && p.Requested)
				{
					Cleanup(() =>
					{
						Leave(p.Index);
					});
				}
			}
			slots = Slots;
			foreach (PlayerSlot p2 in slots)
			{
				if (p2.Index == 0)
				{
					continue;
				}
				if ((bool)p2.Hero)
				{
					GameObject body = p2.Hero.gameObject;
					Cleanup(() =>
					{
						using (Context.Enter(p2))
						{
							p2.Hero.StopAllCoroutines();
							body.SetActive(value: false);
						}
					});
					Cleanup(() =>
					{
						UnityEngine.Object.Destroy(body);
					});
				}
				if (p2.OwnsActions)
				{
					Cleanup(() =>
					{
						p2.Actions.Enabled = false;
						p2.Actions.Destroy();
					});
					p2.OwnsActions = false;
				}
				if (p2.ExcludedDeviceAdded)
				{
					Cleanup(() =>
					{
						Primary.Actions.ExcludeDevices.Remove(p2.Device);
					});
					p2.ExcludedDeviceAdded = false;
				}
			}
			slots = Slots;
			foreach (PlayerSlot p3 in slots)
			{
				Cleanup(() =>
				{
					ClearNailStrikes(p3);
				});
			}
			KeyValuePair<GameObject, ActorMarker>[] array = pooled.ToArray();
			for (int num = 0; num < array.Length; num++)
			{
				KeyValuePair<GameObject, ActorMarker> pair = array[num];
				ActorMarker value = pair.Value;
				if (!value)
				{
					continue;
				}
				PlayerSlot slot = value.Slot;
				if (slot == null || !pair.Key)
				{
					continue;
				}
				bool sceneStrike = value.IsSceneStrike;
				if (slot.Index == 0 && !sceneStrike)
				{
					continue;
				}
				try
				{
					using (Context.Enter(slot))
					{
						if (sceneStrike)
						{
							pair.Key.SetActive(value: false);
							ForgetPooled(pair.Key);
						}
						else
						{
							ObjectPool.Recycle(pair.Key);
						}
					}
				}
				catch (Exception item)
				{
					failures.Add(item);
					Cleanup(() =>
					{
						pair.Key.SetActive(value: false);
						if (!sceneStrike)
						{
							UnityEngine.Object.Destroy(pair.Key);
						}
					});
				}
			}
			Cleanup(Switches.Clear);
			Cleanup(Platforms.Clear);
			Cleanup(Triggers.Clear);
			Cleanup(Bounces.Clear);
			Cleanup(() =>
			{
				ParticleHits?.Clear();
			});
			Cleanup(Camera.Reset);
			Cleanup(Camera.ForgetEntry);
			Cleanup(Contacts.Clear);
			Cleanup(Surfaces.Clear);
			Cleanup(Lighting.Dispose);
			Cleanup(Appearance.Reset);
			Cleanup(HudArt.Reset);
			Cleanup(() =>
			{
				RemoveMarker(Primary.Hero);
			});
			Cleanup(Performances.Clear);
			Cleanup(Memories.Clear);
			Cleanup(StoryEquipment.Clear);
			Cleanup(Deliveries.Clear);
			Cleanup(SceneScriptHolds.Clear);
			Cleanup(SequenceMirror.Clear);
			Cleanup(WeakWalkPuppet.Clear);
			Cleanup(ShadowScripts.Clear);
		}
		finally
		{
			if (Active == this)
			{
				Active = null;
			}
			try
			{
				// Hooks stay installed for the whole process: unpatching ~3400 methods froze exit-to-menu.
			}
			finally
			{
				try
				{
					hooks = null;
					foreach (KeyValuePair<GameObject, ActorMarker> item3 in pooled)
					{
						if ((bool)item3.Value)
						{
							item3.Value.Slot = null;
						}
					}
					pooled.Clear();
					owners.Clear();
					Registry.Clear();
					PlayerSlot[] slots = Slots;
					foreach (PlayerSlot obj in slots)
					{
						obj.Ready = (obj.Requested = (obj.Initializing = false));
						obj.CarriedKnockout = -1;
						obj.Hero = null;
						obj.Charge = null;
						OwnedRoutine[] array2 = obj.Routines.ToArray();
						foreach (OwnedRoutine ownedRoutine in array2)
						{
							Cleanup(ownedRoutine.Dispose);
						}
					}
				}
				finally
				{
					Bound = false;
					resetting = false;
					Profiles.EndCampaign(currentCampaign);
				}
			}
		}
		if (failures.Count <= 0)
		{
			return;
		}
		throw new AggregateException("Local8 session cleanup encountered errors", failures);
		void Cleanup(Action action)
		{
			try
			{
				action();
			}
			catch (Exception item2)
			{
				failures.Add(item2);
			}
		}
	}

	internal object Snapshot()
	{
		return new
		{
			capacity = 8,
			ready = Count,
			lobby = Lobby?.Snapshot(),
			nativeValidated = false,
			leader = 1,
			scene = room,
			panel = new
			{
				open = PanelOpen,
				paused = PanelPause.Held,
				waitingForRelease = PanelInput.WaitingCount
			},
			worldRoutines = WorldRoutines.Count,
			actorUnloadingCallbacks = UnloadCallbacks.Count,
			inventory = new
			{
				state = Inventory.State,
				error = Inventory.LastError
			},
			transition = Transitions.Snapshot(),
			camera = Camera.Snapshot(),
			cameraPositioning = CameraPositions.Snapshot(),
			liftCamera = LiftCameras.Snapshot(),
			death = Death.Snapshot(),
			transports = Transports.Snapshot(),
			compatibility = Compatibility.Status,
			build = new { GameBuild.Version, GameBuild.Adapter, GameBuild.SaveSchema },
			damage = Damage?.Snapshot(),
			bounces = Bounces.Snapshot(),
			performance = Performances.Snapshot(),
			sequences = Sequences.Snapshot(),
			memory = Memories.Snapshot(),
			storyEquipment = StoryEquipment.Snapshot(),
			deliveries = Deliveries.Snapshot(),
			switches = Switches.Snapshot(),
			platforms = Platforms.Snapshot(),
			triggers = Triggers.Snapshot(),
			haptics = new
			{
				enabled = Settings.PerPlayerRumble.Value,
				strength = Settings.RumbleStrength.Value,
				error = Haptics.LastError
			},
			visuals = Lighting.SnapshotStatus(),
			screenEffects = ScreenEffects?.Snapshot(),
			particleScale = new
			{
				ParticleScaleLifecycle.Repaired,
				ParticleScaleLifecycle.Removed
			},
			slope = new
			{
				error = Slides?.LastError
			},
			arenas = Arenas?.Snapshot(),
			appearance = Appearance.Snapshot(),
			interactions = InteractionRouting.Snapshot(),
			interactionPrompts = InteractionPrompts?.Snapshot(),
			abyssWater = AbyssWater?.Snapshot(),
			hud = HudArt.Snapshot(),
			recovery = Recovery.Snapshot(),
			rescue = Rescue.Snapshot(),
			protection = Protection.Snapshot(),
			sharedKeyboard = Controls.SharedKeyboard.Value,
			players = Slots.Select((PlayerSlot p) => new
			{
				player = p.Index + 1,
				Requested = p.Requested,
				Ready = p.Ready,
				connected = p.Connected,
				identity = p.Identity,
				generation = p.Handle.Generation,
				DeviceLabel = p.DeviceLabel,
				health = p.Data?.health,
				silk = p.Data?.silk,
				queuedBlue = p.QueuedBlueHealth,
				crest = p.Data?.CurrentCrestID,
				Down = p.Down,
				Suspended = p.Suspended,
				WaitingForExit = p.WaitingForExit,
				maggoted = ((bool)p.Hero && p.Hero.cState.isMaggoted),
				exitPending = p.ExitPending,
				Error = p.Error,
				actionsEnabled = p.Actions?.Enabled,
				controls = ((p.Requested && p.Actions != null) ? (from a in LocalControls.Actions(p.Actions)
					select new
					{
						action = a.Name,
						bindings = a.UnfilteredBindings.Select(LocalControls.Display).ToArray()
					}).ToArray() : null)
			}).ToArray()
		};
	}

	public void Dispose()
	{
		if (disposed)
		{
			return;
		}
		disposed = true;
		try
		{
			FlushConfig();
			ResetSession();
		}
		finally
		{
			try
			{
				Lobby?.Dispose();
			}
			finally
			{
				try
				{
					PanelPause.Dispose();
				}
				finally
				{
					try
					{
						PanelInput.Dispose();
					}
					finally
					{
						try
						{
							Rescue.Dispose();
						}
						finally
						{
							try
							{
								Lighting.Dispose();
							}
							finally
							{
								try
								{
									Haptics.Dispose();
								}
								finally
								{
									try
									{
										Protection.Dispose();
									}
									finally
									{
										try
										{
											HudArt.Dispose();
										}
										finally
										{
											Appearance.Dispose();
										}
									}
								}
							}
						}
					}
				}
			}
		}
	}
}
