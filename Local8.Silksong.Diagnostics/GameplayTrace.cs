using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using BepInEx.Logging;
using GlobalEnums;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using InControl;
using Local8.Silksong.Core;
using Local8.Silksong.Native;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Local8.Silksong.Diagnostics;

internal sealed class GameplayTrace : IDisposable
{
	private sealed class ActorSample
	{
		internal ActorHandle Handle;

		internal HeroActions? Source;

		internal PlayerAction[] Actions = Array.Empty<PlayerAction>();

		internal uint Pressed;

		internal int Flags;

		internal int Health;

		internal int Silk;

		internal int ActorState = -1;

		internal int Blockers = -1;

		internal int NoInputReports;

		internal int ControlReports;

		internal string Crest = "";

		internal string LastControl = "";

		internal string LastFsm = "";

		internal string LastAcquire = "";

		internal string LastRelease = "";

		internal string NoInputContext = "";

		internal double NextNoInputCheck;

		internal bool HasState;

		internal bool NoInputReported;

		internal Vector3 Position;

		internal bool HasPosition;

		internal double NextPosition;

		internal double NoInputSince = -1.0;
	}

	private static readonly FieldAccess.InstanceField<FsmState, FsmStateAction[]?> LoadedActions = FieldAccess.Instance<FsmState, FsmStateAction[]>("actions");

	private static readonly FieldAccess.InstanceField<FsmStateAction, Fsm?> ActionMachine = FieldAccess.Instance<FsmStateAction, Fsm>("fsm");

	private static readonly FieldAccess.InstanceField<FsmState, Fsm?> StateMachine = FieldAccess.Instance<FsmState, Fsm>("fsm");

	private readonly Queue<string> recentControls = new Queue<string>();

	private readonly Dictionary<Fsm, (string Key, int Count)> decisions = new Dictionary<Fsm, (string, int)>(ReferenceComparer<Fsm>.Instance);

	private readonly List<Fsm> controlMachines = new List<Fsm>();

	private int incidentCount;

	private double nextIncident;

	private readonly TraceBuffer buffer = new TraceBuffer();

	private readonly ActorSample[] actors = new ActorSample[8];

	private readonly Dictionary<Fsm, string> machines = new Dictionary<Fsm, string>(ReferenceComparer<Fsm>.Instance);

	private readonly Dictionary<string, double> errors = new Dictionary<string, double>(StringComparer.Ordinal);

	private readonly Dictionary<string, double> limitedEvents = new Dictionary<string, double>(StringComparer.Ordinal);

	private readonly Stopwatch clock = Stopwatch.StartNew();

	private readonly ConfigFile config;

	private readonly string directory;

	private readonly ManualLogSource? diagnosticLog;

	private static readonly FieldAccess.InstanceField<HeroController, HashSet<object>> InputBlockers = FieldAccess.Instance<HeroController, HashSet<object>>("inputBlockers");

	private ConfigEntry<bool>? option;

	private TraceJournal? journal;

	private bool enabled;

	private bool disposed;

	private bool diskFailed;

	private int scene = int.MinValue;

	private double nextDisk;

	private double nextFlush;

	private long written;

	private string status = "";

	private string world = "";

	private double nextHeartbeat;

	private double nextWorldSample;

	private static readonly FieldAccess.InstanceField<HeroController, HeroAnimationController?> AnimationController = FieldAccess.Instance<HeroController, HeroAnimationController>("animCtrl");

	private static readonly FieldAccess.InstanceField<HeroAnimationController, tk2dSpriteAnimator?> SpriteAnimator = FieldAccess.Instance<HeroAnimationController, tk2dSpriteAnimator>("animator");

	internal string LastError { get; private set; } = "";

	internal bool Enabled
	{
		get
		{
			if (enabled)
			{
				return !disposed;
			}
			return false;
		}
	}

	internal string Status
	{
		get
		{
			if (!enabled)
			{
				return "Historial desactivado";
			}
			return "Historial activo · " + buffer.Count + " registros recientes" + ((LastError.Length > 0) ? (" · " + LastError) : "");
		}
	}

	private static Fsm? OriginMachine()
	{
		FsmStateAction action = FsmOrigins.Action;
		if (action == null)
		{
			FsmState state = FsmOrigins.State;
			if (state == null)
			{
				return null;
			}
			return StateMachine.Get(state);
		}
		return ActionMachine.Get(action);
	}

	private void RememberMachine(Fsm? fsm)
	{
		if (fsm != null)
		{
			controlMachines.Remove(fsm);
			if (controlMachines.Count == 8)
			{
				controlMachines.RemoveAt(0);
			}
			controlMachines.Add(fsm);
		}
	}

	private void ResetControlDetails()
	{
		decisions.Clear();
		recentControls.Clear();
		controlMachines.Clear();
		incidentCount = 0;
		nextIncident = 0.0;
	}

	private void RememberControl(string line)
	{
		if (recentControls.Count == 32)
		{
			recentControls.Dequeue();
		}
		recentControls.Enqueue(line);
	}

	private static string Owner(LocalSession s, object? value)
	{
		if (value == null)
		{
			return "none";
		}
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (value == playerSlot.Hero || value == playerSlot.Data || value == playerSlot.Actions)
			{
				return "P" + (playerSlot.Index + 1) + "#" + RuntimeHelpers.GetHashCode(value);
			}
		}
		return value.GetType().Name + "#" + RuntimeHelpers.GetHashCode(value);
	}

	internal static string ActionDetails(LocalSession session, FsmStateAction action)
	{
		object value = SceneHeroBindings.AnimationTarget(action);
		object value2 = null;
		string text = "";
		if (action is CallMethodProper { behaviour: var behaviour } callMethodProper)
		{
			text = behaviour?.Value + "." + callMethodProper.methodName?.Value;
			value2 = FieldAccess.Field(typeof(CallMethodProper), "component").GetValue(callMethodProper);
		}
		else if (action is SendMessage { functionCall: var functionCall })
		{
			text = functionCall?.FunctionName ?? "";
		}
		else if (action is HeroControllerMethods heroControllerMethods)
		{
			text = heroControllerMethods.method.ToString();
			value2 = FieldAccess.Field(typeof(HeroControllerMethods), "heroController").GetValue(heroControllerMethods);
		}
		return action.GetType().Name + " method=" + text + " target=" + Owner(session, value) + " cached=" + Owner(session, value2);
	}

	internal void ControlDecision(LocalSession session, Fsm fsm, PlayerSlot receiver, string method, FsmStateAction action, string result, string before)
	{
		if (!Enabled)
		{
			return;
		}
		try
		{
			string text = "CONTROL_ROUTE t=" + clock.Elapsed.TotalSeconds.ToString("0.000", CultureInfo.InvariantCulture) + " result=" + result + " actual=P" + (receiver.Index + 1) + " generation=" + receiver.Handle.Generation + " method=" + method + " origin=" + FsmOrigins.ActionOrigin + " fsm=" + ActorFsmOwnership.Id(fsm) + " state=" + action.State?.Name + " host=" + ActorFsmOwnership.Id(fsm.Host) + " hostBinding={" + ActorFsmOwnership.Describe(session, fsm.Host) + "} before={" + before + "} after={" + ActorFsmOwnership.Describe(session, fsm) + "} " + ActionDetails(session, action) + " " + session.Context.InputSnapshot();
			Record("control-route", text, receiver.Index + 1);
			RememberControl(text);
			RememberMachine(fsm);
			if (decisions.Count >= 256)
			{
				decisions.Clear();
			}
			decisions.TryGetValue(fsm, out (string, int) value);
			string text2 = text.Substring(text.IndexOf(" result=", StringComparison.Ordinal));
			if (value.Item1 != text2 && value.Item2 < 32)
			{
				decisions[fsm] = (text2, value.Item2 + 1);
				diagnosticLog?.LogInfo(text);
			}
		}
		catch (Exception ex)
		{
			LastError = "Control route: " + ex.GetBaseException().Message;
			diagnosticLog?.LogWarning("CONTROL_ROUTE diagnostic failure: " + LastError);
		}
	}

	internal void ControlIncident(LocalSession session, string reason, Fsm? origin)
	{
		if (!Enabled || incidentCount >= 4 || clock.Elapsed.TotalSeconds < nextIncident)
		{
			return;
		}
		nextIncident = clock.Elapsed.TotalSeconds + 5.0;
		int incident = ++incidentCount;
		try
		{
			Emit("begin reason=" + reason + " build=0.145.0-preview147 " + session.Context.InputSnapshot() + " " + SharedWeakness.Describe(session) + " " + WeakEventRecovery.Describe(session));
			PlayerSlot[] slots = session.Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				HeroController hero = playerSlot.Hero;
				ActorSample actorSample = actors[playerSlot.Index];
				bool flag = session.IsCurrent(playerSlot);
				string text = "P" + (playerSlot.Index + 1) + " generation=" + playerSlot.Handle.Generation + " current=" + flag + " requested=" + playerSlot.Requested + " ready=" + playerSlot.Ready + " connected=" + playerSlot.Connected + " suspended=" + playerSlot.Suspended + " down=" + playerSlot.Down + " waitingExit=" + playerSlot.WaitingForExit + " actionsEnabled=" + playerSlot.Actions?.Enabled;
				if (flag && (object)hero != null)
				{
					HashSet<object> hashSet = InputBlockers.Get(hero);
					List<string> list = new List<string>();
					if (hashSet != null)
					{
						foreach (object item in hashSet)
						{
							if (list.Count != 12)
							{
								list.Add(Owner(session, item));
								continue;
							}
							break;
						}
					}
					text = text + " body=" + Owner(session, hero) + " data=" + Owner(session, playerSlot.Data) + " actions=" + Owner(session, playerSlot.Actions) + " state=" + hero.hero_state.ToString() + " relinquished=" + hero.controlReqlinquished + " accepts=" + hero.acceptingInput + " handlerStored=" + playerSlot.AcceptingInput + " versionStored=" + playerSlot.ControlVersion + " blockers=" + (hashSet?.Count ?? 0) + ":" + string.Join(",", list) + " " + AnimationState(hero);
				}
				Emit(text);
				Emit("P" + (playerSlot.Index + 1) + " lastAcquire=" + actorSample.LastAcquire + " lastRelease=" + actorSample.LastRelease + " lastFsm=" + actorSample.LastFsm);
			}
			HashSet<Fsm> hashSet2 = new HashSet<Fsm>(ReferenceComparer<Fsm>.Instance);
			RememberMachine(origin);
			foreach (Fsm controlMachine in controlMachines)
			{
				int num = 0;
				Fsm fsm = controlMachine;
				while (fsm != null && num++ < 4 && hashSet2.Add(fsm))
				{
					Emit("fsm=" + ActorFsmOwnership.Id(fsm) + " state=" + fsm.ActiveStateName + " " + ActorFsmOwnership.Describe(session, fsm));
					int num2 = 0;
					FsmState activeState = fsm.ActiveState;
					FsmStateAction[] array = ((activeState != null) ? LoadedActions.Get(activeState) : null) ?? Array.Empty<FsmStateAction>();
					foreach (FsmStateAction action in array)
					{
						if (num2++ == 20)
						{
							break;
						}
						Emit("action " + ActionDetails(session, action));
					}
					fsm = fsm.Host;
				}
			}
			foreach (string recentControl in recentControls)
			{
				Emit("recent " + recentControl);
			}
			Emit("end");
		}
		catch (Exception ex)
		{
			LastError = "Control incident: " + ex.GetBaseException().Message;
			Emit("diagnostic failure=" + LastError);
		}
		void Emit(string value)
		{
			string text2 = "CONTROL_INCIDENT #" + incident + " " + value;
			Record("control-incident", text2);
			diagnosticLog?.LogWarning(text2.Replace('\r', ' ').Replace('\n', ' '));
		}
	}

	internal GameplayTrace(ConfigFile config, string directory, ManualLogSource? diagnosticLog = null)
	{
		this.config = config;
		this.directory = directory;
		this.diagnosticLog = diagnosticLog;
		for (int i = 0; i < actors.Length; i++)
		{
			actors[i] = new ActorSample();
		}
		option = config.Bind("Diagnostics", "RecordGameplayHistory", defaultValue: true, "Historial local limitado de acciones del juego, estados y errores.");
		config.SettingChanged += SettingChanged;
		Application.logMessageReceived += Message;
		Enable(option.Value);
	}

	private void Enable(bool value)
	{
		if (value == enabled)
		{
			return;
		}
		if (!value)
		{
			Record("recording", "disabled");
			Pump(force: true);
			enabled = false;
			CloseJournal();
			buffer.Clear();
			machines.Clear();
			errors.Clear();
			return;
		}
		enabled = true;
		ActorSample[] array = actors;
		foreach (ActorSample obj in array)
		{
			obj.HasState = false;
			obj.Pressed = 0u;
			obj.HasPosition = false;
		}
		machines.Clear();
		Record("recording", "start 0.145.0-preview147 UTC " + DateTime.UtcNow.ToString("O") + "; edges every LateUpdate; state changes every LateUpdate; movement 4 Hz; owned FSM transitions; Unity warnings/errors");
	}

	private void SettingChanged(object sender, SettingChangedEventArgs args)
	{
		if (!disposed)
		{
			ConfigDefinition definition = args.ChangedSetting.Definition;
			if (definition.Section == "Diagnostics" && definition.Key == "RecordGameplayHistory")
			{
				Enable(option.Value);
			}
			else if (definition.Section == "Combat" || definition.Section == "Colors" || definition.Section == "Interface" || definition.Section == "Camera" || definition.Section == "Rescue" || definition.Section == "Recovery" || definition.Section == "Transitions" || definition.Section == "Controllers" || definition.Section == "Visuals")
			{
				Record("setting", definition.Section + "." + definition.Key + "=" + Convert.ToString(args.ChangedSetting.BoxedValue, CultureInfo.InvariantCulture));
			}
			else if (definition.Section == "Names")
			{
				Record("menu", "player name saved");
			}
			else if (definition.Section == "KeyboardNative" || definition.Section == "ControllerNative")
			{
				Record("controls", definition.Section + " " + definition.Key + " profile saved");
			}
		}
	}

	internal void Record(string kind, string detail, int player = 0)
	{
		if (!enabled || disposed)
		{
			return;
		}
		bool flag;
		if (player >= 1 && player <= actors.Length)
		{
			switch (kind)
			{
			case "control":
			case "input-blocker":
			case "no-input-request":
				flag = true;
				break;
			default:
				flag = false;
				break;
			}
			if (flag)
			{
				actors[player - 1].LastControl = TraceBuffer.Bounded(detail, 900);
			}
			else if (kind == "fsm")
			{
				actors[player - 1].LastFsm = TraceBuffer.Bounded(detail, 240);
			}
		}
		buffer.Add(clock.Elapsed.TotalSeconds, player, kind, detail);
		if (kind == "interaction-fsm")
		{
			diagnosticLog?.LogInfo("COOP_INTERACT P" + player + " " + detail);
		}
		if (kind == "menu-window")
		{
			diagnosticLog?.LogInfo("COOP_MENU P" + player + " " + detail);
		}
		switch (kind)
		{
		case "shared-weakness":
		case "scene-hero":
		case "weak-recovery":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (flag)
		{
			diagnosticLog?.LogInfo("COOP_EVENT P" + player + " " + detail);
		}
		if (kind == "combat")
		{
			diagnosticLog?.LogInfo("COOP_DAMAGE " + detail);
		}
		if (kind == "incoming")
		{
			diagnosticLog?.LogInfo("COOP_HIT P" + player + " " + detail);
		}
		if (kind == "appearance-gap")
		{
			diagnosticLog?.LogInfo("COOP_CLOTH P" + player + " " + detail);
		}
		if (kind == "nail-art")
		{
			diagnosticLog?.LogInfo("COOP_CHARGE P" + player + " " + detail);
		}
		if (kind == "display")
		{
			diagnosticLog?.LogInfo("COOP_DISPLAY " + detail);
		}
	}

	internal void RecordLimited(string kind, int player, string key, string detail)
	{
		if (Enabled)
		{
			string key2 = kind + "/" + player + "/" + key;
			double totalSeconds = clock.Elapsed.TotalSeconds;
			if ((!limitedEvents.TryGetValue(key2, out var value) || !(totalSeconds < value)) && (limitedEvents.Count < 256 || limitedEvents.ContainsKey(key2)))
			{
				limitedEvents[key2] = totalSeconds + 2.0;
				Record(kind, detail, player);
			}
		}
	}

	internal static string AnimationState(HeroController hero)
	{
		HeroAnimationController heroAnimationController = AnimationController.Get(hero);
		tk2dSpriteAnimationClip tk2dSpriteAnimationClip2 = (((object)heroAnimationController == null) ? null : SpriteAnimator.Get(heroAnimationController))?.CurrentClip;
		return "animation=" + (tk2dSpriteAnimationClip2?.name ?? "none") + " fakeHurt=" + hero.cState.fakeHurt + " walkZone=" + hero.cState.inWalkZone;
	}

	internal void ControlBoundary(LocalSession session, HeroController hero, string method, string phase)
	{
		if (!Enabled)
		{
			return;
		}
		try
		{
			PlayerSlot playerSlot = session.Resolve(hero);
			int num = playerSlot?.Index ?? (-1);
			string text = "CONTROL " + phase + " " + method + " target=" + ((num < 0) ? "unregistered" : ("P" + (num + 1))) + " generation=" + (playerSlot?.Handle.Generation ?? 0) + " state=" + hero.hero_state.ToString() + " relinquished=" + hero.controlReqlinquished + " accepts=" + hero.acceptingInput + " stunned=" + hero.IsStunned + " " + AnimationState(hero) + " controlVersion=" + HeroController.ControlVersion + " " + session.Context.InputSnapshot() + " " + FsmOrigins.Describe();
			if (num >= 0)
			{
				ActorSample actorSample = actors[num];
				if (phase == "before" && method.StartsWith("Relinquish", StringComparison.Ordinal))
				{
					actorSample.LastAcquire = TraceBuffer.Bounded(text, 2200);
				}
				if (phase == "after" && method == "RegainControl")
				{
					actorSample.LastRelease = TraceBuffer.Bounded(text, 2200);
				}
				Record("control-boundary", text, num + 1);
				RememberControl(text);
				RememberMachine(OriginMachine());
				if (actorSample.ControlReports < 64)
				{
					actorSample.ControlReports++;
					diagnosticLog?.LogInfo(text);
				}
				else if (actorSample.ControlReports == 64)
				{
					actorSample.ControlReports++;
					diagnosticLog?.LogInfo("CONTROL P" + (num + 1) + " normal-log budget reached; subsequent boundaries remain in Local8-activity-current.jsonl/previous.jsonl");
				}
			}
			else
			{
				Record("control-boundary", text);
			}
		}
		catch (Exception ex)
		{
			LastError = "Control: " + ex.GetBaseException().Message;
		}
	}

	internal void ControlOwner(Fsm fsm, PlayerSlot player, string method, string action)
	{
		if (Enabled)
		{
			string text = "CONTROL_OWNER native receiver=P" + (player.Index + 1) + " generation=" + player.Handle.Generation + " fsm=" + fsm.Name + " state=" + fsm.ActiveStateName + " method=" + method + " action=" + action;
			Record("control-owner", text, player.Index + 1);
			diagnosticLog?.LogInfo(text);
		}
	}

	private void ObserveWorld(LocalSession session, string sceneName)
	{
		double totalSeconds = clock.Elapsed.TotalSeconds;
		if (!(totalSeconds < nextWorldSample))
		{
			nextWorldSample = totalSeconds + 0.25;
			string text = "scene=" + sceneName + " game=" + session.Manager.GameState.ToString() + " bound=" + session.Bound + " roomReady=" + session.RoomReady + " paused=" + session.Manager.isPaused + " panel=" + session.PanelOpen + " inventory=" + session.Inventory.Opened + " transition=" + session.Manager.IsInSceneTransition + " camera=" + session.Camera.TraceState() + " " + session.Context.InputSnapshot();
			if (!(text == world) || !(totalSeconds < nextHeartbeat))
			{
				world = text;
				nextHeartbeat = totalSeconds + 30.0;
				Record("world", text);
				diagnosticLog?.LogInfo("WORLD " + text);
			}
		}
	}

	private void Message(string condition, string stack, LogType type)
	{
		if (!enabled || disposed || type == LogType.Log)
		{
			return;
		}
		double totalSeconds = clock.Elapsed.TotalSeconds;
		string key = type.ToString() + ":" + TraceBuffer.Bounded(condition, 240);
		if (!errors.TryGetValue(key, out var value) || !(totalSeconds - value < 2.0))
		{
			if (errors.Count >= 128)
			{
				errors.Clear();
			}
			errors[key] = totalSeconds;
			Record("unity-" + type, condition + " | " + TraceBuffer.Bounded(stack, 420));
		}
	}

	internal void FsmState(LocalSession session, Fsm fsm)
	{
		if (!enabled || disposed)
		{
			return;
		}
		PlayerSlot playerSlot = session.Resolve(fsm);
		if (playerSlot == null || !session.IsCurrent(playerSlot))
		{
			return;
		}
		string text = fsm.ActiveStateName ?? "";
		if (!machines.TryGetValue(fsm, out string value) || !(value == text))
		{
			if (machines.Count >= 512)
			{
				machines.Clear();
			}
			machines[fsm] = text;
			Record("fsm", fsm.Name + "/" + fsm.GameObjectName + " -> " + text, playerSlot.Index + 1);
			if (SceneHeroBindings.WeakRoot(fsm) != null)
			{
				RememberMachine(fsm);
				diagnosticLog?.LogInfo("COOP_FSM fsm=" + ActorFsmOwnership.Id(fsm) + " host=" + ActorFsmOwnership.Id(fsm.Host) + " state=" + text + " " + ActorFsmOwnership.Describe(session, fsm));
			}
		}
	}

	internal void Tick(LocalSession? session)
	{
		if (!enabled || disposed)
		{
			return;
		}
		try
		{
			Scene activeScene = SceneManager.GetActiveScene();
			if (scene != activeScene.handle)
			{
				scene = activeScene.handle;
				machines.Clear();
				limitedEvents.Clear();
				ResetControlDetails();
				Record("scene", activeScene.name);
				ActorSample[] array = actors;
				foreach (ActorSample obj in array)
				{
					obj.HasPosition = false;
					obj.NoInputSince = -1.0;
					obj.NoInputReported = false;
					obj.NoInputReports = 0;
					obj.NextNoInputCheck = 0.0;
					obj.NoInputContext = "";
					obj.LastControl = (obj.LastFsm = (obj.LastAcquire = (obj.LastRelease = "")));
					obj.ControlReports = 0;
				}
			}
			if (session != null)
			{
				if (session.Bound)
				{
					ObserveWorld(session, activeScene.name);
				}
				if (session.Status != status)
				{
					status = session.Status;
					Record("session", status);
					diagnosticLog?.LogInfo("SESSION " + status);
				}
				PlayerSlot[] slots = session.Slots;
				foreach (PlayerSlot player in slots)
				{
					Sample(session, player);
				}
			}
		}
		catch (Exception ex)
		{
			LastError = "Muestreo: " + ex.GetBaseException().Message;
			Record("trace-error", LastError);
		}
		Pump(force: false);
	}

	private void Sample(LocalSession session, PlayerSlot player)
	{
		ActorSample actorSample = actors[player.Index];
		bool flag = session.IsCurrent(player);
		if (actorSample.Handle != player.Handle || actorSample.Source != player.Actions)
		{
			actorSample.Handle = player.Handle;
			actorSample.Source = player.Actions;
			actorSample.Actions = ((player.Actions != null) ? LocalControls.Actions(player.Actions) : Array.Empty<PlayerAction>());
			actorSample.Pressed = 0u;
			actorSample.HasState = false;
			actorSample.HasPosition = false;
			actorSample.NoInputSince = -1.0;
			actorSample.NoInputReported = false;
			actorSample.NoInputReports = 0;
			actorSample.NextNoInputCheck = 0.0;
			actorSample.NoInputContext = "";
			actorSample.LastControl = (actorSample.LastFsm = (actorSample.LastAcquire = (actorSample.LastRelease = "")));
			actorSample.ControlReports = 0;
		}
		uint num = 0u;
		for (int i = 0; i < actorSample.Actions.Length; i++)
		{
			if (actorSample.Actions[i].IsPressed)
			{
				num |= (uint)(1 << i);
			}
		}
		uint num2 = num ^ actorSample.Pressed;
		for (int j = 0; j < actorSample.Actions.Length; j++)
		{
			if ((num2 & (uint)(1 << j)) != 0)
			{
				Record("action", LocalControls.Labels[j] + (((num & (uint)(1 << j)) != 0) ? " pressed" : " released"), player.Index + 1);
			}
		}
		actorSample.Pressed = num;
		int num3 = (int)((player.Requested ? 1u : 0u) | (uint)(player.Ready ? 2 : 0) | (uint)(flag ? 4 : 0) | (uint)(player.Connected ? 8 : 0) | (uint)(player.Down ? 16 : 0) | (uint)(player.Suspended ? 32 : 0)) | (player.WaitingForExit ? 64 : 0);
		HeroActions actions = player.Actions;
		int num4 = num3 | ((actions != null && actions.Enabled) ? 128 : 0);
		if (flag && (bool)player.Hero)
		{
			HeroControllerStates cState = player.Hero.cState;
			num4 |= (cState.onGround ? 256 : 0) | (cState.dead ? 512 : 0) | (cState.hazardDeath ? 1024 : 0) | (cState.transitioning ? 2048 : 0) | (player.Data.atBench ? 4096 : 0) | (session.Rescue.IsGhost(player) ? 8192 : 0) | (player.Hero.controlReqlinquished ? 16384 : 0) | (cState.swimming ? 32768 : 0) | (player.Hero.acceptingInput ? 65536 : 0) | (player.AcceptingInput ? 131072 : 0) | (cState.isInCutsceneMovement ? 262144 : 0) | (player.Hero.IsBlocked(HeroLockStates.ControlLocked) ? 524288 : 0);
		}
		int num5 = player.Data?.health ?? (-1);
		int num6 = player.Data?.silk ?? (-1);
		string text = player.Data?.CurrentCrestID ?? "";
		int num7 = (int)((flag && (bool)player.Hero) ? player.Hero.hero_state : ((ActorStates)(-1)));
		int num8 = ((!flag || !player.Hero) ? (-1) : (InputBlockers.Get(player.Hero)?.Count ?? 0));
		if (!actorSample.HasState || actorSample.Flags != num4 || actorSample.Health != num5 || actorSample.Silk != num6 || actorSample.Crest != text || actorSample.ActorState != num7 || actorSample.Blockers != num8)
		{
			actorSample.HasState = true;
			actorSample.Flags = num4;
			actorSample.Health = num5;
			actorSample.Silk = num6;
			actorSample.Crest = text;
			actorSample.ActorState = num7;
			actorSample.Blockers = num8;
			Record("actor", "generation=" + player.Handle.Generation + " flags=" + num4 + " state=" + num7 + " inputBlockers=" + num8 + " health=" + num5 + " silk=" + num6 + " crest=" + text, player.Index + 1);
		}
		ObserveNoInput(session, player, actorSample, flag, num7);
		double totalSeconds = clock.Elapsed.TotalSeconds;
		if (flag && (bool)player.Hero && totalSeconds >= actorSample.NextPosition)
		{
			actorSample.NextPosition = totalSeconds + 0.25;
			Vector3 position = player.Hero.transform.position;
			if (!actorSample.HasPosition || (position - actorSample.Position).sqrMagnitude > 0.0625f)
			{
				actorSample.HasPosition = true;
				actorSample.Position = position;
				Record("movement", position.x.ToString("0.00", CultureInfo.InvariantCulture) + "," + position.y.ToString("0.00", CultureInfo.InvariantCulture), player.Index + 1);
			}
		}
	}

	private void ObserveNoInput(LocalSession session, PlayerSlot player, ActorSample sample, bool current, int state)
	{
		if (!current || !player.Ready || session.Registry.Count <= 1 || state != 7 || session.Manager.GameState != GameState.PLAYING || session.Manager.isPaused || session.PanelOpen || session.Inventory.Opened)
		{
			sample.NoInputSince = -1.0;
			sample.NoInputReported = false;
			return;
		}
		double totalSeconds = clock.Elapsed.TotalSeconds;
		if (sample.NoInputSince < 0.0)
		{
			sample.NoInputSince = totalSeconds;
		}
		else
		{
			if (sample.NoInputReports >= 4 || totalSeconds - sample.NoInputSince < 3.0 || totalSeconds < sample.NextNoInputCheck)
			{
				return;
			}
			sample.NextNoInputCheck = totalSeconds + 2.0;
			string text = SharedWeakness.DiagnosticPhase(session) + "/" + sample.LastAcquire + "/" + sample.LastRelease;
			if (sample.NoInputReported && sample.NoInputContext == text)
			{
				return;
			}
			sample.NoInputContext = text;
			sample.NoInputReported = true;
			sample.NoInputReports++;
			HeroController hero = player.Hero;
			List<string> list = new List<string>(4);
			HashSet<object> hashSet = InputBlockers.Get(hero);
			if (hashSet != null)
			{
				foreach (object item in hashSet)
				{
					if (list.Count == 4)
					{
						break;
					}
					list.Add(item?.GetType().FullName ?? "null");
				}
			}
			string text2 = "NO_INPUT snapshot P" + (player.Index + 1) + " scene=" + SceneManager.GetActiveScene().name + " state=" + hero.hero_state.ToString() + " relinquished=" + hero.controlReqlinquished + " heroAccept=" + hero.acceptingInput + " handlerAccept=" + ((player.Index == 0) ? session.Input.acceptingInput : player.AcceptingInput) + " controlVersion=" + ((player.Index == 0) ? HeroController.ControlVersion : player.ControlVersion) + " blockers=" + string.Join(",", list) + " transitioning=" + hero.cState.transitioning + " dead=" + hero.cState.dead + " cutscene=" + hero.cState.isInCutsceneMovement + " controlLock=" + hero.IsBlocked(HeroLockStates.ControlLocked) + " " + AnimationState(hero) + " lastAcquire=" + sample.LastAcquire + " lastRelease=" + sample.LastRelease + " lastFsm=" + sample.LastFsm + " lastControl=" + sample.LastControl;
			Record("no-input-snapshot", text2, player.Index + 1);
			diagnosticLog?.LogWarning(text2.Replace('\n', ' ').Replace('\r', ' '));
			ControlIncident(session, "no-input P" + (player.Index + 1), OriginMachine());
		}
	}

	private void Pump(bool force)
	{
		if (diskFailed || (!force && clock.Elapsed.TotalSeconds < nextDisk))
		{
			return;
		}
		nextDisk = clock.Elapsed.TotalSeconds + 0.25;
		try
		{
			if (journal == null)
			{
				journal = new TraceJournal(directory, 8388608L, written);
			}
			journal.Append(buffer.After(journal.LastSequence, force ? 8192 : 128));
			written = journal.LastSequence;
			if (force || clock.Elapsed.TotalSeconds >= nextFlush)
			{
				journal.Flush();
				nextFlush = clock.Elapsed.TotalSeconds + 2.0;
			}
		}
		catch (Exception ex)
		{
			diskFailed = true;
			LastError = "Archivo: " + ex.GetBaseException().Message;
			CloseJournal();
		}
	}

	private void CloseJournal()
	{
		try
		{
			journal?.Dispose();
		}
		catch (Exception ex)
		{
			LastError = "Cierre: " + ex.GetBaseException().Message;
		}
		finally
		{
			journal = null;
		}
	}

	internal object Snapshot()
	{
		return new
		{
			enabled = enabled,
			utc = DateTime.UtcNow.ToString("O"),
			coverage = "Control boundaries include executing FSM/state/action, pointer ownership and before/after; normal log mirrors 64 boundaries per body per scene plus world changes/30 s heartbeat. CONTROL_ROUTE records receiver decisions and body/scene provenance (32 changed decisions per FSM, bounded 256 machines); COOP_FSM covers weak states; up to four CONTROL_INCIDENT blocks per room include all actors, pending shared reactions and 32 recent control records regardless of that ordinary boundary budget. Mapped game action edges every LateUpdate; actor/resource state changes; position changes at up to 4 Hz; owned FSM state transitions; owned interaction/contact edges; selected menu/settings events; Unity warning/error/exception messages (duplicates coalesced for 2 s). Bounded history, not a complete replay or raw OS keyboard capture.",
			capacity = 8192,
			characterBudget = 2097152,
			droppedFromRecentHistory = buffer.Dropped,
			diskRotationBytes = 8388608,
			diskFiles = 2,
			actorFlagBits = "1 requested; 2 ready; 4 current; 8 connected; 16 down; 32 suspended; 64 waiting exit; 128 actions enabled; 256 on ground; 512 dead; 1024 hazard death; 2048 transitioning; 4096 at bench; 8192 rescue; 16384 relinquished control; 32768 swimming; 65536 hero accepting input; 131072 input handler accepting input; 262144 cutscene movement; 524288 control lock",
			diskLastSequence = written,
			diskMissing = journal?.Missing,
			error = LastError,
			events = buffer.Snapshot()
		};
	}

	public void Dispose()
	{
		if (!disposed)
		{
			Record("recording", "end");
			Pump(force: true);
			disposed = true;
			config.SettingChanged -= SettingChanged;
			Application.logMessageReceived -= Message;
			CloseJournal();
		}
	}
}
