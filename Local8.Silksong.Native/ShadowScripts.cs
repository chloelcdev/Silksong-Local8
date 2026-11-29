using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using InControl;
using UnityEngine;

namespace Local8.Silksong.Native;

// Per-Hornet copies of scene scripts ("shadows").
//
// Scene scripts (PlayMaker FSMs on scene objects: Tut_01's lying-down intro and bind, the stumbles and
// weak walks, the Chapel Maid intro, boss intros...) are written for exactly one Hornet. When such a
// script takes a Hornet's control, every other Hornet gets its own copy of the same script, started in
// the script's current state and run in that player's context: its own input, its own body, its own
// animations. That makes loops that steer the hero (weak walk: read input, turn, play clips, set speed)
// work for every player, instead of replaying one player's clips on the others.
//
// The world stays single. In a shadow, every action aimed at something other than a Hornet (dialogue,
// audio, camera, NPCs, spawns, save data, scene changes...) is swapped for a stand-in that does nothing
// and finishes when the original script's copy of that action has finished. The original script leads:
// when it changes state because of something a shadow cannot see (an event from the world, a trigger,
// a world action finishing), each shadow receives the same event or jumps to the same state. Inside
// loops driven by the hero (input checks, timers) each shadow decides for itself.
//
// Everything a shadow did to its Hornet is undone in one place (Release/Settle) when the script ends,
// the leading player regains control, the follower dies, respawns or leaves, or the scene changes.
//
// Diagnostics: "shadow" flow lines. Each shadow state logs once which actions were kept and which were
// switched off as world actions, so a wrong classification can be found from the log.
internal static class ShadowScripts
{
	private enum Kind
	{
		Scene,
		WeakWalk
	}

	// How a released Hornet is handed back: Full undoes control/animation/gravity now; Soft only stops the
	// copy (someone else, SharedWeakness, holds the Hornet now); Later waits until the Hornet is alive and
	// free again (death, respawn, transition).
	private enum Settling
	{
		Full,
		Soft,
		Later
	}

	private struct Change
	{
		internal string? From;

		internal string To;

		internal FsmEvent? Event;

		internal bool Global;
	}

	private sealed class Run
	{
		internal readonly LocalSession Session;

		internal readonly Fsm Source;

		internal readonly PlayerSlot Owner;

		internal readonly Kind Kind;

		internal readonly string Name;

		internal readonly float Since = Time.unscaledTime;

		internal readonly Dictionary<PlayerSlot, Shadow> Shadows = new Dictionary<PlayerSlot, Shadow>();

		internal readonly List<Change> Changes = new List<Change>();

		// Exits per original (root or sub-script) state, counted from the start of the run.
		internal readonly Dictionary<Fsm, Dictionary<string, int>> Exits = new Dictionary<Fsm, Dictionary<string, int>>();

		internal readonly Dictionary<Fsm, Action<FsmState>> Listeners = new Dictionary<Fsm, Action<FsmState>>();

		internal readonly HashSet<string> Logged = new HashSet<string>(StringComparer.Ordinal);

		internal HashSet<PlayerSlot>? Allowed;

		internal bool HeldSeen;

		internal float FreeSince = -1f;

		internal bool LeftStart;

		internal bool ReturnedToStart;

		internal float EndingSince = -1f;

		internal string? EndReason;

		internal Run(LocalSession session, Fsm source, PlayerSlot owner, Kind kind)
		{
			Session = session;
			Source = source;
			Owner = owner;
			Kind = kind;
			Name = (source.GameObject ? source.GameObject.name : "?") + "/" + source.Name;
		}

		internal int ExitsOf(Fsm original, string state)
		{
			if (Exits.TryGetValue(original, out Dictionary<string, int> value) && value.TryGetValue(state, out int value2))
			{
				return value2;
			}
			return 0;
		}

		internal bool Ending => EndingSince >= 0f;
	}

	private sealed class Shadow
	{
		internal readonly Run Run;

		internal readonly PlayerSlot Player;

		internal readonly Fsm Fsm;

		internal readonly float Since = Time.unscaledTime;

		// Shadow script (root or sub-script) -> the original script it copies.
		internal readonly Dictionary<Fsm, Fsm> Counterparts = new Dictionary<Fsm, Fsm>();

		internal readonly List<FsmState> States = new List<FsmState>();

		internal bool Relinquished;

		internal bool StoppedAnimation;

		internal bool GravityOff;

		internal int Failures;

		internal int Forwarded;

		internal int Followed;

		internal int WorldActions;

		// Drift guard: when the shadow last changed state, and how many of the original's own
		// decisions it has not taken since.
		internal string? LastState;

		internal float LastStateAt = Time.unscaledTime;

		internal int SkippedSince;

		internal Shadow(Run run, PlayerSlot player, Fsm fsm)
		{
			Run = run;
			Player = player;
			Fsm = fsm;
		}
	}

	private sealed class StateInfo
	{
		internal readonly Shadow Shadow;

		// The original script this state copies; null for a sub-script with no running original.
		internal readonly Fsm? Original;

		internal readonly FsmState State;

		internal readonly FsmStateAction[] Real;

		internal readonly WorldStub?[] Stubs;

		internal StateInfo(Shadow shadow, Fsm? original, FsmState state)
		{
			Shadow = shadow;
			Original = original;
			State = state;
			Real = (FsmStateAction[])(state.Actions ?? Array.Empty<FsmStateAction>()).Clone();
			Stubs = new WorldStub[Real.Length];
		}
	}

	// Stand-in for a world action inside a shadow: does nothing, finishes when the original script's copy
	// of the action has finished (or the original has already passed through this state).
	private sealed class WorldStub : FsmStateAction
	{
		private readonly StateInfo info;

		private readonly int index;

		private int exitsAtEntry;

		internal readonly string Label;

		internal WorldStub(StateInfo info, int index, string label)
		{
			this.info = info;
			this.index = index;
			Label = label;
		}

		public override void OnEnter()
		{
			exitsAtEntry = (info.Original == null) ? 0 : info.Shadow.Run.ExitsOf(info.Original, info.State.Name);
			Check();
		}

		public override void OnUpdate()
		{
			Check();
		}

		private void Check()
		{
			if (Done())
			{
				Finish();
			}
		}

		private bool Done()
		{
			Fsm? original = info.Original;
			if (original == null)
			{
				return true;
			}
			FsmState? state = original.GetState(info.State.Name);
			FsmStateAction[]? array = state?.Actions;
			if (state == null || array == null || index >= array.Length)
			{
				return true;
			}
			FsmStateAction fsmStateAction = array[index];
			if (original.ActiveState == state)
			{
				if (fsmStateAction.Entered)
				{
					return fsmStateAction.Finished;
				}
				return false;
			}
			int num = info.Shadow.Run.ExitsOf(original, info.State.Name);
			if (num <= exitsAtEntry)
			{
				// The original has not been through this state since the shadow got here. A finished or
				// stopped original will not come back: stop waiting for it.
				if (!original.Active)
				{
					return true;
				}
				return num > 0 && original.ActiveState != state;
			}
			return true;
		}
	}

	private static readonly Dictionary<Fsm, Run> runs = new Dictionary<Fsm, Run>();

	private static readonly Dictionary<Fsm, Shadow> shadows = new Dictionary<Fsm, Shadow>();

	private static readonly Dictionary<FsmState, StateInfo> states = new Dictionary<FsmState, StateInfo>();

	private static readonly Dictionary<PlayerSlot, float> pendingSettle = new Dictionary<PlayerSlot, float>();

	private static readonly Dictionary<PlayerSlot, float> cooldown = new Dictionary<PlayerSlot, float>();

	private static readonly List<PlayerSlot> buffer = new List<PlayerSlot>();

	private static readonly Dictionary<Type, FieldInfo[]> fieldCache = new Dictionary<Type, FieldInfo[]>();

	private static Shadow? driving;

	private static int drivingDepth;

	private static readonly Action<Fsm, bool> SetStarted = CreateStartedSetter();

	private static readonly MethodInfo? StopAndReset = AccessTools.Method(typeof(Fsm), "StopAndReset");

	private static readonly string[] Unsafe = new string[8] { "Geo", "Currency", "Rosar", "Shard", "Collect", "Money", "Respawn", "Save" };

	private static readonly string[] WorldNames = new string[46]
	{
		"Audio", "Sound", "Music", "Mixer", "Snapshot", "Camera", "Dialogue", "Dialog", "Conversation", "Convo",
		"Speech", "Talk", "Text", "Title", "Prompt", "Msg", "Message", "Scene", "Transition", "Save",
		"Achievement", "Geo", "Currency", "Rosar", "Collect", "Quest", "Journal", "Inventory", "Item", "Map",
		"PlayerData", "Credits", "Hud", "HUD", "UI", "Spawn", "Instantiate", "Create", "Destroy", "Recycle",
		"Shake", "Rumble", "Vibrat", "Fade", "Screen", "TimeScale"
	};

	private static readonly string[] MoreWorldNames = new string[10] { "Freeze", "Broadcast", "GameManager", "Cutscene", "Cinematic", "Timeline", "Bench", "Shop", "Npc", "NPC" };

	internal static bool Driving => driving != null;

	internal static bool Enabled(LocalSession? s)
	{
		return s?.Settings.ShadowScripts.Value ?? false;
	}

	internal static bool IsShadow(Fsm? fsm)
	{
		int num = 0;
		while (fsm != null && num++ < 64)
		{
			if (shadows.ContainsKey(fsm))
			{
				return true;
			}
			fsm = fsm.Host;
		}
		return false;
	}

	internal static bool Participating(PlayerSlot p)
	{
		foreach (Run value in runs.Values)
		{
			if (value.Shadows.ContainsKey(p))
			{
				return true;
			}
		}
		return false;
	}

	private static Action<Fsm, bool> CreateStartedSetter()
	{
		MethodInfo? setter = AccessTools.PropertySetter(typeof(Fsm), "Started");
		if (setter == null)
		{
			return delegate
			{
			};
		}
		return delegate(Fsm fsm, bool value)
		{
			setter.Invoke(fsm, new object[1] { value });
		};
	}

	// ---- starting ----------------------------------------------------------------------------------

	internal static void Begin(LocalSession s, Fsm? fsm, PlayerSlot owner, string why, bool relinquishing)
	{
		if (!s.Bound || fsm == null || !fsm.GameObject || IsShadow(fsm) || Driving)
		{
			return;
		}
		if (runs.TryGetValue(fsm, out Run value))
		{
			if (value.Owner == owner && !value.Ending)
			{
				return;
			}
			End(value, "restarted for P" + (owner.Index + 1));
			Finish(value);
		}
		if (!s.IsCurrent(owner) || !owner.Hero || (!relinquishing && !owner.Hero.controlReqlinquished) || owner.Data == null || owner.Data.atBench)
		{
			return;
		}
		string text = fsm.GameObject.name + "/" + fsm.Name;
		if (fsm.Name.IndexOf("Bench", StringComparison.OrdinalIgnoreCase) >= 0 || fsm.GameObject.name.IndexOf("Bench", StringComparison.OrdinalIgnoreCase) >= 0)
		{
			return;
		}
		if (SceneHeroBindings.WeakRoot(fsm) != null && SharedWeakness.Active(s))
		{
			s.ReportFlow("shadow", "not shadowing weakness script " + text + " (SharedWeakness is running it)", owner.Index + 1);
			return;
		}
		if (!ActorFsmOwnership.TryOwner(s, fsm, out PlayerSlot _))
		{
			ActorFsmOwnership.BindScene(s, owner, fsm);
		}
		Run run = new Run(s, fsm, owner, Kind.Scene);
		Listen(run, fsm);
		runs[fsm] = run;
		s.ReportFlow("shadow", "scene script " + text + " holds P" + (owner.Index + 1) + " in state " + fsm.ActiveStateName + " (" + why + "); other Hornets get their own copy", owner.Index + 1);
	}

	private static void Listen(Run run, Fsm original)
	{
		if (run.Listeners.ContainsKey(original))
		{
			return;
		}
		Action<FsmState> action = delegate(FsmState state)
		{
			OriginalEntered(run, original, state);
		};
		original.StateChanged = (Action<FsmState>)Delegate.Combine(original.StateChanged, action);
		run.Listeners[original] = action;
	}

	// Fsm.StateChanged on an original script (root or sub-script): called as it enters `state`.
	private static void OriginalEntered(Run run, Fsm original, FsmState state)
	{
		try
		{
			string? text = original.PreviousActiveState?.Name;
			if (text != null)
			{
				if (!run.Exits.TryGetValue(original, out Dictionary<string, int> value))
				{
					value = (run.Exits[original] = new Dictionary<string, int>(StringComparer.Ordinal));
				}
				value.TryGetValue(text, out int value2);
				value[text] = value2 + 1;
			}
			if (original != run.Source)
			{
				return;
			}
			if (state.Name != original.StartState)
			{
				run.LeftStart = true;
			}
			else if (run.LeftStart)
			{
				run.ReturnedToStart = true;
			}
			FsmTransition? lastTransition = original.LastTransition;
			bool flag = lastTransition != null && lastTransition.ToState == state.Name;
			run.Changes.Add(new Change
			{
				From = text,
				To = state.Name,
				Event = (flag ? lastTransition.FsmEvent : null),
				Global = (flag && Array.IndexOf(original.GlobalTransitions ?? Array.Empty<FsmTransition>(), lastTransition) >= 0)
			});
		}
		catch (Exception ex)
		{
			run.Session.ReportFlow("shadow", "WARNING could not record a state change of " + run.Name + ": " + ex.GetBaseException().Message, run.Owner.Index + 1);
		}
	}

	// ---- frame driver ------------------------------------------------------------------------------

	internal static void Tick(LocalSession s)
	{
		if (!Enabled(s) || !s.Bound)
		{
			if (runs.Count > 0)
			{
				EndAll(s, Enabled(s) ? "co-op unbound" : "shadow scripts turned off", settle: true);
			}
			return;
		}
		SyncWeakWalk(s);
		foreach (Run item in new List<Run>(runs.Values))
		{
			try
			{
				TickRun(item);
			}
			catch (Exception ex)
			{
				s.ReportFlow("shadow", "WARNING shadow run " + item.Name + " failed: " + ex.GetBaseException().Message, item.Owner.Index + 1);
				End(item, "error");
				Finish(item);
			}
		}
		PrimaryInputMirror.MergeParty(s, Members());
		SettlePending(s);
	}

	internal static void FixedTick(LocalSession? s)
	{
		Pulse(s, 1);
	}

	internal static void LateTick(LocalSession? s)
	{
		Pulse(s, 2);
	}

	private static void Pulse(LocalSession? s, int kind)
	{
		if (s == null || !s.Bound || shadows.Count == 0 || LocalSession.Active != s)
		{
			return;
		}
		foreach (Run value in new List<Run>(runs.Values))
		{
			foreach (Shadow item in new List<Shadow>(value.Shadows.Values))
			{
				if (Eligible(s, item.Player, value, enrolling: false))
				{
					Drive(item, (kind == 1) ? "FixedUpdate" : "LateUpdate", (kind == 1) ? new Action(item.Fsm.FixedUpdate) : new Action(item.Fsm.LateUpdate));
				}
			}
		}
	}

	private static void TickRun(Run run)
	{
		LocalSession session = run.Session;
		if (!run.Ending)
		{
			string? text = EndCondition(run);
			if (text != null)
			{
				End(run, text);
			}
		}
		float unscaledTime = Time.unscaledTime;
		foreach (Shadow item in new List<Shadow>(run.Shadows.Values))
		{
			PlayerSlot player = item.Player;
			if (!Eligible(session, player, run, enrolling: false))
			{
				Release(item, Settling.Later, Why(session, player));
				continue;
			}
			if (run.Ending && (!player.Hero.controlReqlinquished || item.Fsm.Finished || item.Fsm.ActiveState == null || unscaledTime - run.EndingSince > 2f))
			{
				Settling mode = Settling.Full;
				Release(item, mode, run.EndReason ?? "script ended");
				continue;
			}
			Follow(item);
			if (run.Shadows.ContainsKey(player))
			{
				Drive(item, "Update", item.Fsm.Update);
			}
			if (run.Shadows.ContainsKey(player) && !run.Ending)
			{
				CatchUp(item);
			}
		}
		run.Changes.Clear();
		if (run.Ending)
		{
			if (run.Shadows.Count == 0)
			{
				Finish(run);
			}
			return;
		}
		foreach (PlayerSlot slot in session.Slots)
		{
			if (!run.Shadows.ContainsKey(slot) && Eligible(session, slot, run, enrolling: true))
			{
				Enroll(run, slot);
			}
		}
	}

	private static string? EndCondition(Run run)
	{
		LocalSession session = run.Session;
		if (LocalSession.Active != session || !session.Bound)
		{
			return "session changed";
		}
		Fsm source = run.Source;
		if (!source.GameObject || !source.GameObject.activeInHierarchy || source.Finished || source.ActiveState == null)
		{
			return "script ended";
		}
		if (!session.IsCurrent(run.Owner) || !run.Owner.Hero)
		{
			return "leading player left";
		}
		if (run.ReturnedToStart)
		{
			return "script returned to its start state";
		}
		if (run.Kind == Kind.WeakWalk)
		{
			return null;
		}
		if (run.Owner.Data != null && run.Owner.Data.atBench)
		{
			return "leading player is resting at a bench";
		}
		if (SharedWeakness.Active(session))
		{
			return "a shared weakness run started";
		}
		if (run.Owner.Hero.controlReqlinquished)
		{
			run.HeldSeen = true;
			run.FreeSince = -1f;
		}
		else if (run.HeldSeen)
		{
			if (run.FreeSince < 0f)
			{
				run.FreeSince = Time.unscaledTime;
			}
			else if (Time.unscaledTime - run.FreeSince > 0.35f)
			{
				return "leading player regained control";
			}
		}
		else if (Time.unscaledTime - run.Since > 1.5f)
		{
			return "leading player was never held";
		}
		return null;
	}

	private static bool Eligible(LocalSession s, PlayerSlot p, Run run, bool enrolling)
	{
		if (p == run.Owner || !p.Requested || !p.Ready || p.Initializing || p.Down || p.Suspended || p.Error.Length != 0 || !s.IsCurrent(p) || !p.Hero || p.Data == null)
		{
			return false;
		}
		HeroControllerStates cState = p.Hero.cState;
		if (cState == null || cState.dead || cState.hazardDeath || cState.hazardRespawning || cState.transitioning || p.Data.atBench)
		{
			return false;
		}
		if (run.Allowed != null && !run.Allowed.Contains(p))
		{
			return false;
		}
		foreach (Run value in runs.Values)
		{
			if (value != run && !value.Ending && value.Owner == p)
			{
				return false;
			}
		}
		if (!enrolling)
		{
			return true;
		}
		if (p.Hero.controlReqlinquished || (cooldown.TryGetValue(p, out float value2) && Time.unscaledTime - value2 < 0.75f))
		{
			return false;
		}
		foreach (Run value3 in runs.Values)
		{
			if (value3 != run && value3.Shadows.ContainsKey(p))
			{
				return false;
			}
		}
		return true;
	}

	private static string Why(LocalSession s, PlayerSlot p)
	{
		if (!s.IsCurrent(p) || !p.Hero)
		{
			return "player left";
		}
		HeroControllerStates cState = p.Hero.cState;
		if (cState != null && (cState.dead || cState.hazardDeath))
		{
			return "player died";
		}
		if (cState != null && cState.hazardRespawning)
		{
			return "player is respawning";
		}
		if (cState != null && cState.transitioning)
		{
			return "scene transition";
		}
		if (p.Down)
		{
			return "player is down";
		}
		if (p.Data != null && p.Data.atBench)
		{
			return "player is at a bench";
		}
		return "player no longer eligible";
	}

	private static HashSet<PlayerSlot>? Members()
	{
		HashSet<PlayerSlot>? hashSet = null;
		foreach (Run value in runs.Values)
		{
			if (value.Ending || value.Shadows.Count == 0)
			{
				continue;
			}
			hashSet = hashSet ?? new HashSet<PlayerSlot>();
			hashSet.Add(value.Owner);
			foreach (PlayerSlot key in value.Shadows.Keys)
			{
				hashSet.Add(key);
			}
		}
		return hashSet;
	}

	// SharedWeakness hands guests back during a native weak walk it cannot replicate. Those guests get a
	// shadow of the weakness script for the walk; SharedWeakness takes them back when the walk ends.
	private static void SyncWeakWalk(LocalSession s)
	{
		buffer.Clear();
		Fsm? source;
		PlayerSlot? playerSlot = SharedWeakness.PuppetWalkers(s, buffer, out source);
		Run? run = null;
		foreach (Run value in new List<Run>(runs.Values))
		{
			if (value.Kind == Kind.WeakWalk && !value.Ending)
			{
				if (playerSlot == null || source == null || buffer.Count == 0 || value.Source != source || value.Owner != playerSlot)
				{
					End(value, "SharedWeakness took the walk back");
					Finish(value, SharedWeakness.Active(s) ? Settling.Soft : Settling.Full);
				}
				else
				{
					run = value;
				}
			}
		}
		if (playerSlot == null || source == null || buffer.Count == 0 || !source.GameObject)
		{
			return;
		}
		if (run == null)
		{
			if (runs.TryGetValue(source, out Run value2))
			{
				End(value2, "replaced by the weak walk hand-off");
				Finish(value2);
			}
			run = new Run(s, source, playerSlot, Kind.WeakWalk);
			Listen(run, source);
			runs[source] = run;
			s.ReportFlow("shadow", "weak walk " + run.Name + " state=" + source.ActiveStateName + " has no shared replica; " + buffer.Count + " guest(s) walk their own copy", playerSlot.Index + 1);
		}
		run.Allowed = new HashSet<PlayerSlot>(buffer);
		foreach (Shadow item in new List<Shadow>(run.Shadows.Values))
		{
			if (!run.Allowed.Contains(item.Player))
			{
				Release(item, SharedWeakness.Active(s) ? Settling.Soft : Settling.Full, "SharedWeakness took this player back");
			}
		}
	}

	// ---- shadows -----------------------------------------------------------------------------------

	private static void Enroll(Run run, PlayerSlot p)
	{
		LocalSession session = run.Session;
		Fsm source = run.Source;
		FsmState? state = source.ActiveState;
		if (state == null)
		{
			return;
		}
		Fsm fsm;
		try
		{
			fsm = new Fsm(source);
		}
		catch (Exception ex)
		{
			cooldown[p] = Time.unscaledTime + 5f;
			session.ReportFlow("shadow", "WARNING could not copy " + run.Name + ": " + ex.GetBaseException().Message, p.Index + 1);
			return;
		}
		Shadow shadow = new Shadow(run, p, fsm);
		shadow.Counterparts[fsm] = source;
		shadows[fsm] = shadow;
		run.Shadows[p] = shadow;
		RemapVariables(session, fsm, p);
		ActorFsmOwnership.BindScene(session, p, fsm);
		bool flag = false;
		Enter(shadow);
		try
		{
			using (session.Context.Enter(p))
			{
				fsm.Init(source.Owner);
				Register(shadow, fsm, source);
				Pose(shadow);
				SetStarted(fsm, true);
				fsm.SwitchState(fsm.GetState(state.Name));
			}
			flag = true;
		}
		catch (Exception ex2)
		{
			session.ReportFlow("shadow", "WARNING could not start P" + (p.Index + 1) + "'s copy of " + run.Name + " in " + state.Name + ": " + ex2.GetBaseException().Message, p.Index + 1);
		}
		finally
		{
			Leave();
		}
		if (!flag)
		{
			cooldown[p] = Time.unscaledTime + 5f;
			Release(shadow, Settling.Full, "copy failed to start");
			return;
		}
		session.ReportFlow("shadow", "running own copy of " + run.Name + " from state " + state.Name + " (leading P" + (run.Owner.Index + 1) + (shadow.Relinquished ? ", took control" : "") + (shadow.StoppedAnimation ? ", script animates" : "") + ")", p.Index + 1);
	}

	// Copy what the script has already done to the leading Hornet onto the newcomer, so it starts in the
	// same situation: held, animated by the script, gravity off, facing and pose.
	private static void Pose(Shadow shadow)
	{
		HeroController hero = shadow.Run.Owner.Hero;
		HeroController hero2 = shadow.Player.Hero;
		if (hero.controlReqlinquished && !hero2.controlReqlinquished)
		{
			hero2.RelinquishControl();
			shadow.Relinquished = true;
		}
		HeroAnimationController? component = hero.GetComponent<HeroAnimationController>();
		HeroAnimationController? component2 = hero2.GetComponent<HeroAnimationController>();
		if ((object)component != null && (object)component2 != null && !component.controlEnabled && component2.controlEnabled)
		{
			hero2.StopAnimationControl();
			shadow.StoppedAnimation = true;
		}
		if (hero.Body.gravityScale == 0f && hero2.Body.gravityScale != 0f)
		{
			hero2.AffectedByGravity(gravityApplies: false);
			shadow.GravityOff = true;
		}
		Vector2 linearVelocity = hero2.Body.linearVelocity;
		linearVelocity.x = 0f;
		hero2.Body.linearVelocity = linearVelocity;
		if (hero.cState.facingRight != hero2.cState.facingRight)
		{
			if (hero.cState.facingRight)
			{
				hero2.FaceRight();
			}
			else
			{
				hero2.FaceLeft();
			}
		}
		if ((object)component2 != null && !component2.controlEnabled)
		{
			tk2dSpriteAnimator? component3 = hero.GetComponent<tk2dSpriteAnimator>();
			tk2dSpriteAnimator? component4 = hero2.GetComponent<tk2dSpriteAnimator>();
			tk2dSpriteAnimationClip? clip = (((object)component3 == null) ? null : component3.CurrentClip);
			tk2dSpriteAnimationClip? clip2 = ((clip == null || (object)component4 == null) ? null : component4.GetClipByName(clip.name));
			if (clip2 != null)
			{
				component4.PlayFromFrame(clip2, Mathf.Max(0, component3.CurrentFrame));
			}
		}
	}

	private static void RemapVariables(LocalSession s, Fsm fsm, PlayerSlot to)
	{
		FsmVariables variables = fsm.Variables;
		foreach (FsmGameObject fsmGameObject in variables.GameObjectVariables ?? Array.Empty<FsmGameObject>())
		{
			GameObject value = fsmGameObject.Value;
			if ((bool)value)
			{
				PlayerSlot? playerSlot = s.Resolve(value);
				if (playerSlot != null && playerSlot != to && ActorReferences.Between(value, playerSlot, to) is GameObject value2)
				{
					fsmGameObject.Value = value2;
				}
			}
		}
		foreach (FsmObject fsmObject in variables.ObjectVariables ?? Array.Empty<FsmObject>())
		{
			UnityEngine.Object value3 = fsmObject.Value;
			if ((bool)value3)
			{
				PlayerSlot? playerSlot2 = s.Resolve(value3);
				UnityEngine.Object? obj = ((playerSlot2 == null || playerSlot2 == to) ? null : ActorReferences.Between(value3, playerSlot2, to));
				if ((bool)obj)
				{
					fsmObject.Value = obj;
				}
			}
		}
	}

	private static void Register(Shadow shadow, Fsm copy, Fsm? original)
	{
		if (original != null)
		{
			shadow.Counterparts[copy] = original;
		}
		shadows[copy] = shadow;
		foreach (FsmState item in copy.States ?? Array.Empty<FsmState>())
		{
			if (!states.ContainsKey(item))
			{
				states[item] = new StateInfo(shadow, original, item);
				shadow.States.Add(item);
			}
		}
		if (original != null && original != shadow.Run.Source)
		{
			Listen(shadow.Run, original);
		}
	}

	// Fsm.CreateSubFsm postfix (RunFSM): a sub-script started inside a shadow is a shadow too, copying the
	// original's sub-script of the same name.
	internal static void SubFsmCreated(Fsm __instance, Fsm __result)
	{
		if (__result == null || !shadows.TryGetValue(__instance, out Shadow value) || !value.Counterparts.TryGetValue(__instance, out Fsm value2))
		{
			return;
		}
		Fsm? fsm = null;
		foreach (Fsm subFsm in value2.SubFsmList)
		{
			if (subFsm != null && subFsm.Name == __result.Name)
			{
				fsm = subFsm;
			}
		}
		if (fsm == null)
		{
			value.Run.Session.ReportFlow("shadow", "sub-script " + __result.Name + " of " + value.Run.Name + " has no running original yet; its world actions finish at once", value.Player.Index + 1);
		}
		Register(value, __result, fsm);
		ActorFsmOwnership.Inherit(value.Run.Session, __result, __instance);
		value.Run.Session.ReportFlow("shadow", "sub-script " + __result.Name + " started inside P" + (value.Player.Index + 1) + "'s copy of " + value.Run.Name, value.Player.Index + 1);
	}

	// FsmState.OnEnter prefix: decide, with the shadow's current variables, which actions of this state
	// run for real and which are world actions.
	internal static void StateEnterPrefix(FsmState __instance)
	{
		if (states.Count == 0 || !states.TryGetValue(__instance, out StateInfo value))
		{
			return;
		}
		Shadow shadow = value.Shadow;
		FsmStateAction[]? actions = __instance.Actions;
		if (actions == null)
		{
			return;
		}
		List<string>? list = null;
		List<string>? list2 = null;
		bool flag = shadow.Run.Logged.Add(shadow.Player.Index + ":" + (value.Original?.Name ?? "?") + ":" + __instance.Name);
		for (int i = 0; i < value.Real.Length && i < actions.Length; i++)
		{
			FsmStateAction fsmStateAction = value.Real[i];
			string? text;
			try
			{
				text = (fsmStateAction.Enabled ? WorldReason(shadow, fsmStateAction) : null);
			}
			catch (Exception ex)
			{
				text = "unreadable (" + ex.GetBaseException().Message + ")";
			}
			if (text == null)
			{
				actions[i] = fsmStateAction;
				if (flag && fsmStateAction.Enabled)
				{
					(list ?? (list = new List<string>())).Add(fsmStateAction.GetType().Name);
				}
				continue;
			}
			WorldStub worldStub = value.Stubs[i] ?? (value.Stubs[i] = new WorldStub(value, i, fsmStateAction.GetType().Name + " " + text));
			worldStub.Enabled = true;
			actions[i] = worldStub;
			shadow.WorldActions++;
			if (flag)
			{
				(list2 ?? (list2 = new List<string>())).Add(worldStub.Label);
			}
		}
		if (flag)
		{
			shadow.Run.Session.ReportFlow("shadow", "copy of " + shadow.Run.Name + ((value.Original == shadow.Run.Source) ? "" : (" > " + (value.Original?.Name ?? __instance.Fsm?.Name))) + " state " + __instance.Name + ": runs [" + ((list == null) ? "" : string.Join(", ", list)) + "] world-only [" + ((list2 == null) ? "" : string.Join("; ", list2)) + "]", shadow.Player.Index + 1);
		}
	}

	// Lockstep: apply the original's state changes that this shadow cannot produce by itself.
	private static void Follow(Shadow shadow)
	{
		Run run = shadow.Run;
		foreach (Change change in run.Changes)
		{
			Fsm fsm = shadow.Fsm;
			string? activeStateName = fsm.ActiveStateName;
			if (fsm.ActiveState == null || activeStateName == change.To || !run.Shadows.ContainsKey(shadow.Player))
			{
				continue;
			}
			// The original's own decision (a state finishing, an input check, a timer, a hero test): a
			// shadow in the same state makes it itself, and a shadow on its own path (its own walk loop)
			// stays there. Only a shadow waiting on the world is pulled along.
			if (change.Event != null && change.From != null && (change.Event.Name == FsmEvent.Finished.Name || Producible(shadow, change.From, change.Event.Name)) && (activeStateName == change.From || !WaitingOnWorld(shadow)))
			{
				shadow.SkippedSince++;
				continue;
			}
			string text = ((change.Event == null) ? "direct state change" : ("event " + change.Event.Name));
			if (change.Event != null && Handles(fsm, change.Event.Name))
			{
				FsmEvent ev = FsmEvent.GetFsmEvent(change.Event.Name);
				Drive(shadow, "event " + ev.Name, delegate
				{
					fsm.Event(ev);
				});
				if (fsm.ActiveStateName == change.To)
				{
					shadow.Forwarded++;
					run.Session.ReportFlow("shadow", "followed " + run.Name + " " + activeStateName + " -> " + change.To + " (" + text + " from the world)", shadow.Player.Index + 1);
					continue;
				}
			}
			FsmState? state = fsm.GetState(change.To);
			if (state == null || !run.Shadows.ContainsKey(shadow.Player))
			{
				continue;
			}
			Drive(shadow, "switch to " + change.To, delegate
			{
				fsm.SwitchState(state);
			});
			shadow.Followed++;
			run.Session.ReportFlow("shadow", "jumped " + run.Name + " " + activeStateName + " -> " + change.To + " with the leading Hornet (" + text + (change.Global ? ", global" : "") + ")", shadow.Player.Index + 1);
		}
	}

	// A scene-script copy that sat in one state for a while on its own decision while the original kept
	// moving (e.g. waiting for its Hornet to reach a spot it never reaches) is pulled to the original's
	// state. Not applied to weak walks, where each copy following its own input is the point.
	private static void CatchUp(Shadow shadow)
	{
		Run run = shadow.Run;
		Fsm fsm = shadow.Fsm;
		string? activeStateName = fsm.ActiveStateName;
		if (activeStateName != shadow.LastState)
		{
			shadow.LastState = activeStateName;
			shadow.LastStateAt = Time.unscaledTime;
			shadow.SkippedSince = 0;
			return;
		}
		FsmState? activeState = run.Source.ActiveState;
		if (run.Kind != Kind.Scene || activeState == null || activeStateName == null || activeState.Name == activeStateName || shadow.SkippedSince == 0 || Time.unscaledTime - shadow.LastStateAt < 3f || WaitingOnWorld(shadow))
		{
			return;
		}
		FsmState? state = fsm.GetState(activeState.Name);
		if (state == null)
		{
			return;
		}
		Drive(shadow, "catch up to " + state.Name, delegate
		{
			fsm.SwitchState(state);
		});
		shadow.Followed++;
		run.Session.ReportFlow("shadow", "copy of " + run.Name + " stalled in " + activeStateName + " for " + (Time.unscaledTime - shadow.LastStateAt).ToString("0.0") + " s while the leading Hornet moved on " + shadow.SkippedSince + " time(s); caught up to " + state.Name, shadow.Player.Index + 1);
	}

	private static bool Handles(Fsm fsm, string eventName)
	{
		foreach (FsmTransition item in fsm.GlobalTransitions ?? Array.Empty<FsmTransition>())
		{
			if (item.EventName == eventName)
			{
				return true;
			}
		}
		foreach (FsmTransition item2 in fsm.ActiveState?.Transitions ?? Array.Empty<FsmTransition>())
		{
			if (item2.EventName == eventName)
			{
				return true;
			}
		}
		return false;
	}

	private static bool WaitingOnWorld(Shadow shadow)
	{
		FsmState? activeState = shadow.Fsm.ActiveState;
		if (activeState == null)
		{
			return false;
		}
		foreach (FsmStateAction item in activeState.Actions ?? Array.Empty<FsmStateAction>())
		{
			if (item is WorldStub && item.Entered && !item.Finished)
			{
				return true;
			}
		}
		return false;
	}

	// True when one of the shadow's own (non-world) actions in `stateName` can raise `eventName`, i.e.
	// the shadow makes this decision itself (input checks, timers, hero tests).
	private static bool Producible(Shadow shadow, string stateName, string eventName)
	{
		FsmState? state = shadow.Fsm.GetState(stateName);
		if (state == null || !states.TryGetValue(state, out StateInfo value))
		{
			return false;
		}
		for (int i = 0; i < value.Real.Length; i++)
		{
			FsmStateAction fsmStateAction = value.Real[i];
			if (!fsmStateAction.Enabled || (state.Actions != null && i < state.Actions.Length && state.Actions[i] is WorldStub))
			{
				continue;
			}
			foreach (FieldInfo item in Fields(fsmStateAction.GetType()))
			{
				object? value2 = item.GetValue(fsmStateAction);
				if ((value2 is FsmEvent fsmEvent && fsmEvent.Name == eventName) || (value2 is FsmString fsmString && item.Name.IndexOf("event", StringComparison.OrdinalIgnoreCase) >= 0 && fsmString.Value == eventName))
				{
					return true;
				}
				if (!(value2 is FsmEvent[] array))
				{
					continue;
				}
				FsmEvent[] array2 = array;
				foreach (FsmEvent fsmEvent2 in array2)
				{
					if (fsmEvent2 != null && fsmEvent2.Name == eventName)
					{
						return true;
					}
				}
			}
		}
		return false;
	}

	private static void Enter(Shadow shadow)
	{
		if (drivingDepth++ == 0)
		{
			driving = shadow;
		}
	}

	private static void Leave()
	{
		if (--drivingDepth <= 0)
		{
			drivingDepth = 0;
			driving = null;
		}
	}

	private static void Drive(Shadow shadow, string what, Action step)
	{
		LocalSession session = shadow.Run.Session;
		Enter(shadow);
		try
		{
			using (session.Context.Enter(shadow.Player))
			{
				step();
			}
		}
		catch (Exception ex)
		{
			shadow.Failures++;
			if (shadow.Failures <= 3)
			{
				session.ReportFlow("shadow", "WARNING P" + (shadow.Player.Index + 1) + "'s copy of " + shadow.Run.Name + " failed in " + what + " (state " + shadow.Fsm.ActiveStateName + "): " + ex.GetBaseException().Message, shadow.Player.Index + 1);
			}
		}
		finally
		{
			Leave();
		}
		if (shadow.Failures > 20 && shadow.Run.Shadows.ContainsKey(shadow.Player))
		{
			Release(shadow, Settling.Full, "copy kept failing");
		}
	}

	// While a shadow runs, any reference into another Hornet's hierarchy means "the hero": read it as the
	// shadow player's equivalent object.
	internal static UnityEngine.Object? MapReference(UnityEngine.Object? value)
	{
		Shadow? shadow = driving;
		if (shadow == null || !value || (value is not GameObject && value is not Component))
		{
			return value;
		}
		PlayerSlot? playerSlot = shadow.Run.Session.Resolve(value);
		if (playerSlot == null || playerSlot == shadow.Player)
		{
			return value;
		}
		UnityEngine.Object? obj = ActorReferences.Between(value, playerSlot, shadow.Player);
		if (!obj)
		{
			return value;
		}
		return obj;
	}

	// ---- classification ----------------------------------------------------------------------------

	private static FieldInfo[] Fields(Type type)
	{
		if (fieldCache.TryGetValue(type, out FieldInfo[] value))
		{
			return value;
		}
		List<FieldInfo> list = new List<FieldInfo>();
		Type? type2 = type;
		while (type2 != null && type2 != typeof(FsmStateAction) && type2 != typeof(object))
		{
			list.AddRange(type2.GetFields(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));
			type2 = type2.BaseType;
		}
		value = list.ToArray();
		fieldCache[type] = value;
		return value;
	}

	private static bool Contains(string name, string[] parts)
	{
		foreach (string value in parts)
		{
			if (name.IndexOf(value, StringComparison.Ordinal) >= 0)
			{
				return true;
			}
		}
		return false;
	}

	private static bool SafeName(string? name)
	{
		if (string.IsNullOrEmpty(name))
		{
			return true;
		}
		foreach (string value in Unsafe)
		{
			if (name.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0)
			{
				return false;
			}
		}
		return true;
	}

	// Reads world state into the script's own variables: safe to run in a copy.
	private static bool Reader(string name)
	{
		if (!name.StartsWith("Get", StringComparison.Ordinal) && !name.StartsWith("Check", StringComparison.Ordinal) && !name.StartsWith("Compare", StringComparison.Ordinal) && !name.StartsWith("Test", StringComparison.Ordinal) && !name.StartsWith("Is", StringComparison.Ordinal) && name.IndexOf("Compare", StringComparison.Ordinal) < 0 && name.IndexOf("Test", StringComparison.Ordinal) < 0)
		{
			return name.IndexOf("Check", StringComparison.Ordinal) >= 0;
		}
		return true;
	}

	// Null when the action may run in the shadow (it acts on a Hornet, or only on the script itself);
	// otherwise why it is a world action.
	private static string? WorldReason(Shadow shadow, FsmStateAction action)
	{
		LocalSession session = shadow.Run.Session;
		Type type = action.GetType();
		string name = type.Name;
		if (action is HeroControllerMethods heroControllerMethods)
		{
			if (!SafeName(heroControllerMethods.method.ToString()))
			{
				return "(changes the shared purse/save)";
			}
			return null;
		}
		if (action is CallMethodProper callMethodProper && !SafeName(callMethodProper.methodName?.Value))
		{
			return "(" + callMethodProper.methodName?.Value + " changes the shared purse/save)";
		}
		if (action is SendMessage sendMessage && !SafeName(sendMessage.functionCall?.FunctionName))
		{
			return "(" + sendMessage.functionCall?.FunctionName + " changes the shared purse/save)";
		}
		if (name.IndexOf("CallStatic", StringComparison.Ordinal) >= 0)
		{
			return "(static call)";
		}
		// Judge the action by its subject (what it acts on): the owner/target object or where its event
		// goes. Other objects it mentions (a spot to walk to, an NPC to face) are only references.
		bool hasSubject = false;
		object? subject = null;
		bool broadcast = false;
		FieldInfo[] fields = Fields(type);
		for (int pass = 0; pass < 3 && !hasSubject; pass++)
		{
			foreach (FieldInfo item in fields)
			{
				object? value = item.GetValue(action);
				if (value == null)
				{
					continue;
				}
				if (pass == 0 && value is FsmOwnerDefault ownerDefault)
				{
					subject = shadow.Fsm.GetOwnerDefaultTarget(ownerDefault);
					hasSubject = true;
				}
				else if (pass == 1 && value is FsmEventTarget fsmEventTarget)
				{
					switch (fsmEventTarget.target)
					{
					case FsmEventTarget.EventTarget.BroadcastAll:
						broadcast = true;
						break;
					case FsmEventTarget.EventTarget.GameObject:
					case FsmEventTarget.EventTarget.GameObjectFSM:
						subject = shadow.Fsm.GetOwnerDefaultTarget(fsmEventTarget.gameObject);
						break;
					case FsmEventTarget.EventTarget.FSMComponent:
						subject = fsmEventTarget.fsmComponent;
						break;
					}
					hasSubject = true;
				}
				else if (pass == 2 && SubjectField(item.Name))
				{
					switch (value)
					{
					case FsmGameObject fsmGameObject:
						subject = fsmGameObject.Value;
						hasSubject = true;
						break;
					case FsmObject fsmObject:
						subject = fsmObject.Value;
						hasSubject = true;
						break;
					case GameObject gameObject:
						subject = gameObject;
						hasSubject = true;
						break;
					case Component component:
						subject = component;
						hasSubject = true;
						break;
					}
				}
				if (hasSubject)
				{
					break;
				}
			}
		}
		if (broadcast)
		{
			return "(broadcast to every script)";
		}
		if (subject is UnityEngine.Object @object && (bool)@object && (@object is GameObject || @object is Component))
		{
			if (session.Resolve(@object) != null)
			{
				return null;
			}
			if (Reader(name))
			{
				return null;
			}
			return "(on " + @object.name + ")";
		}
		if (Reader(name))
		{
			return null;
		}
		if (Contains(name, WorldNames) || Contains(name, MoreWorldNames))
		{
			return "(world by type)";
		}
		return null;
	}

	private static bool SubjectField(string name)
	{
		switch (name)
		{
		case "gameObject":
		case "target":
		case "targetObject":
		case "targetGameObject":
		case "go":
		case "obj":
		case "owner":
		case "fsmGameObject":
		case "objectA":
			return true;
		default:
			return false;
		}
	}

	// ---- ending ------------------------------------------------------------------------------------

	private static void End(Run run, string reason)
	{
		if (run.Ending)
		{
			return;
		}
		run.EndingSince = Time.unscaledTime;
		run.EndReason = reason;
		run.Session.ReportFlow("shadow", "scene script " + run.Name + " is over for the copies (" + reason + ") after " + (Time.unscaledTime - run.Since).ToString("0.0") + " s; releasing " + run.Shadows.Count + " copy(ies)", run.Owner.Index + 1);
	}

	private static void Finish(Run run, Settling mode = Settling.Full)
	{
		foreach (Shadow item in new List<Shadow>(run.Shadows.Values))
		{
			Release(item, mode, run.EndReason ?? "script ended");
		}
		foreach (KeyValuePair<Fsm, Action<FsmState>> listener in run.Listeners)
		{
			try
			{
				listener.Key.StateChanged = (Action<FsmState>)Delegate.Remove(listener.Key.StateChanged, listener.Value);
			}
			catch (Exception)
			{
			}
		}
		run.Listeners.Clear();
		if (runs.TryGetValue(run.Source, out Run value) && value == run)
		{
			runs.Remove(run.Source);
		}
	}

	private static void Release(Shadow shadow, Settling mode, string reason)
	{
		Run run = shadow.Run;
		LocalSession session = run.Session;
		PlayerSlot player = shadow.Player;
		if (!run.Shadows.TryGetValue(player, out Shadow value) || value != shadow)
		{
			return;
		}
		run.Shadows.Remove(player);
		if (StopAndReset != null && session.IsCurrent(player) && (bool)player.Hero)
		{
			Enter(shadow);
			try
			{
				using (session.Context.Enter(player))
				{
					StopAndReset.Invoke(shadow.Fsm, null);
				}
			}
			catch (Exception ex)
			{
				session.ReportFlow("shadow", "WARNING stopping P" + (player.Index + 1) + "'s copy of " + run.Name + " failed: " + ex.GetBaseException().Message, player.Index + 1);
			}
			finally
			{
				Leave();
			}
		}
		foreach (Fsm key in shadow.Counterparts.Keys)
		{
			shadows.Remove(key);
		}
		foreach (FsmState state in shadow.States)
		{
			states.Remove(state);
		}
		// Keep a longer back-off set by a failed start.
		cooldown[player] = (cooldown.TryGetValue(player, out float value2) && value2 > Time.unscaledTime) ? value2 : Time.unscaledTime;
		string text = "";
		bool flag = session.Bound && session.IsCurrent(player) && (bool)player.Hero;
		if (mode == Settling.Full && flag && Eligible(session, player, run, enrolling: false))
		{
			text = Settle(session, player, shadow);
		}
		else if (mode == Settling.Soft && flag)
		{
			if (shadow.GravityOff && player.Hero.Body.gravityScale == 0f)
			{
				using (session.Context.Enter(player))
				{
					player.Hero.AffectedByGravity(gravityApplies: true);
				}
				text = "restored gravity; control stays with SharedWeakness";
			}
			else
			{
				text = "control stays with SharedWeakness";
			}
			pendingSettle[player] = Time.unscaledTime;
		}
		else
		{
			pendingSettle[player] = Time.unscaledTime;
			text = "settles once free";
		}
		session.ReportFlow("shadow", "released from own copy of " + run.Name + " in state " + (shadow.Fsm.ActiveStateName ?? "-") + " (" + reason + ") after " + (Time.unscaledTime - shadow.Since).ToString("0.0") + " s; followed=" + shadow.Followed + " forwarded=" + shadow.Forwarded + " world actions=" + shadow.WorldActions + " failures=" + shadow.Failures + (text.Length == 0 ? "" : ("; " + text)), player.Index + 1);
	}

	// The one teardown for whatever a script copy did to its Hornet: control, animation, gravity.
	private static string Settle(LocalSession s, PlayerSlot p, Shadow? shadow)
	{
		List<string> list = new List<string>();
		try
		{
			using (s.Context.Enter(p))
			{
				HeroController hero = p.Hero;
				if (hero.controlReqlinquished)
				{
					hero.RegainControl();
					list.Add("returned control");
				}
				HeroAnimationController? component = hero.GetComponent<HeroAnimationController>();
				if ((object)component != null && !component.controlEnabled)
				{
					hero.StartAnimationControlToIdle();
					list.Add("restored animation");
				}
				HeroController? hero2 = shadow?.Run.Owner.Hero;
				if (shadow != null && (shadow.GravityOff || (hero.Body.gravityScale == 0f && (bool)hero2 && !hero2.controlReqlinquished && hero2.Body.gravityScale > 0f)))
				{
					hero.AffectedByGravity(gravityApplies: true);
					list.Add("restored gravity");
				}
			}
		}
		catch (Exception ex)
		{
			list.Add("WARNING settle failed: " + ex.GetBaseException().Message);
		}
		pendingSettle.Remove(p);
		if (list.Count != 0)
		{
			return string.Join(", ", list);
		}
		return "nothing to undo";
	}

	// Followers released while dead, respawning or mid-transition: once they have control again and no
	// copy holds them, make sure the copy left nothing behind (animation off is the usual leak).
	private static void SettlePending(LocalSession s)
	{
		if (pendingSettle.Count == 0)
		{
			return;
		}
		foreach (KeyValuePair<PlayerSlot, float> item in new List<KeyValuePair<PlayerSlot, float>>(pendingSettle))
		{
			PlayerSlot key = item.Key;
			if (Time.unscaledTime - item.Value > 10f || !s.IsCurrent(key) || !key.Hero)
			{
				pendingSettle.Remove(key);
				continue;
			}
			HeroControllerStates cState = key.Hero.cState;
			if (Participating(key) || cState == null || cState.dead || cState.hazardDeath || cState.hazardRespawning || cState.transitioning || key.Hero.controlReqlinquished)
			{
				continue;
			}
			HeroAnimationController? component = key.Hero.GetComponent<HeroAnimationController>();
			if ((object)component != null && !component.controlEnabled)
			{
				string text = Settle(s, key, null);
				s.ReportFlow("shadow", "player regained control with script animation still on; " + text, key.Index + 1);
			}
			pendingSettle.Remove(key);
		}
	}

	private static void EndAll(LocalSession s, string reason, bool settle)
	{
		foreach (Run item in new List<Run>(runs.Values))
		{
			End(item, reason);
			if (!settle)
			{
				foreach (Shadow item2 in new List<Shadow>(item.Shadows.Values))
				{
					Release(item2, Settling.Later, reason);
				}
			}
			Finish(item);
		}
		PrimaryInputMirror.MergeParty(s, null);
	}

	internal static void Clear()
	{
		LocalSession? active = LocalSession.Active;
		foreach (Run item in new List<Run>(runs.Values))
		{
			foreach (KeyValuePair<Fsm, Action<FsmState>> listener in item.Listeners)
			{
				try
				{
					listener.Key.StateChanged = (Action<FsmState>)Delegate.Remove(listener.Key.StateChanged, listener.Value);
				}
				catch (Exception)
				{
				}
			}
		}
		runs.Clear();
		shadows.Clear();
		states.Clear();
		pendingSettle.Clear();
		cooldown.Clear();
		driving = null;
		drivingDepth = 0;
		if (active != null)
		{
			try
			{
				PrimaryInputMirror.MergeParty(active, null);
			}
			catch (Exception)
			{
			}
		}
	}
}
