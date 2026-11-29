using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx;
using GlobalEnums;
using GlobalSettings;
using HarmonyLib;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using InControl;
using Local8.Silksong.Core;
using Local8.Silksong.Diagnostics;
using StateMachineBehaviours;
using TeamCherry.NestedFadeGroup;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.EventSystems;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Local8.Silksong.Native;

internal sealed class NativeHooks : IDisposable
{
	private readonly struct AnimationScope
	{
		internal readonly EffectScope Effect;

		internal readonly AnimationCallbacks.Run? Run;

		internal AnimationScope(EffectScope effect, AnimationCallbacks.Run? run)
		{
			Effect = effect;
			Run = run;
		}
	}

	private readonly struct BattleContactScope
	{
		internal readonly NativeContext.Lease Context;

		internal readonly ContactOrigin.Lease Origin;

		internal readonly PartyArenas.ContactLease Source;

		internal readonly bool Active;

		internal BattleContactScope(NativeContext.Lease context, ContactOrigin.Lease origin, PartyArenas.ContactLease source)
		{
			Context = context;
			Origin = origin;
			Source = source;
			Active = true;
		}
	}

	private readonly struct CombatHitScope
	{
		internal readonly NativeContext.Lease Lease;

		internal readonly PartyDamage.Observation Observation;

		internal readonly bool Allowed;

		internal CombatHitScope(NativeContext.Lease lease, PartyDamage.Observation observation, bool allowed)
		{
			Lease = lease;
			Observation = observation;
			Allowed = allowed;
		}
	}

	private readonly struct HeroActionScope : IDisposable
	{
		private readonly HeroControllerMethods? action;

		private readonly HeroController hero;

		private readonly bool hasHero;

		internal readonly NativeContext.Lease Lease;

		private readonly FsmOrigins.Lease origin;

		internal HeroActionScope(HeroControllerMethods action, NativeContext.Lease lease)
		{
			this.action = action;
			Lease = lease;
			hero = ActionHero.Get(action);
			hasHero = ActionHasHero.Get(action);
			origin = FsmOrigins.Enter(null, action, "hero-action");
		}

		public void Dispose()
		{
			try
			{
				if (action != null)
				{
					ActionHero.Set(action, hero);
					ActionHasHero.Set(action, hasHero);
				}
			}
			finally
			{
				try
				{
					Lease.Dispose();
				}
				finally
				{
					if (action != null)
					{
						origin.Dispose();
					}
				}
			}
		}
	}

	private readonly struct EffectScope : IDisposable
	{
		private readonly NativeContext.Lease context;

		private readonly FsmOrigins.Lease origin;

		private readonly bool active;

		internal EffectScope(NativeContext.Lease context, FsmState? state, FsmStateAction? action, string phase)
		{
			this.context = context;
			origin = FsmOrigins.Enter(state, action, phase);
			active = true;
		}

		public void Dispose()
		{
			if (!active)
			{
				return;
			}
			try
			{
				context.Dispose();
			}
			finally
			{
				origin.Dispose();
			}
		}
	}

	private readonly struct WeakHeroLoopScope
	{
		internal readonly NativeContext.Lease Context;

		internal readonly SharedWeakness.NativeView View;

		internal WeakHeroLoopScope(NativeContext.Lease context, SharedWeakness.NativeView view)
		{
			Context = context;
			View = view;
		}
	}

	private readonly struct WeakAnimationStop
	{
		internal readonly NativeContext.Lease Scope;

		internal readonly Action? Confirm;

		internal WeakAnimationStop(NativeContext.Lease scope, Action? confirm)
		{
			Scope = scope;
			Confirm = confirm;
		}
	}

	private sealed class HitWindows
	{
		internal HitWindow? Recoil;

		internal HitWindow? Invulnerability;
	}

	private sealed class HitWindow : IEnumerator, IDisposable
	{
		private readonly IEnumerator native;

		internal readonly ActorPreparation Actor;

		private bool started;

		private bool ended;

		internal bool Interrupted { get; private set; }

		public object Current => native.Current;

		internal HitWindow(LocalSession session, PlayerSlot p, IEnumerator native)
		{
			Actor = new ActorPreparation(session, p);
			this.native = native;
		}

		public bool MoveNext()
		{
			started = true;
			if (native.MoveNext())
			{
				return true;
			}
			ended = true;
			return false;
		}

		public void Reset()
		{
			throw new NotSupportedException();
		}

		public void Dispose()
		{
			Interrupted = started && !ended;
			(native as IDisposable)?.Dispose();
		}
	}

	private struct IncomingHit
	{
		internal NativeContext.Lease Lease;

		internal PlayerSlot? Player;

		internal int Health;

		internal int Blue;

		internal string Mode;

		internal string Guards;

		internal bool NativeInvulnerable;

		internal bool Protection;

		internal bool BoxInactive;

		internal double Grace;
	}

	private sealed class TrackerSubscription
	{
		internal readonly HeroController Hero;

		internal TrackerSubscription(HeroController hero)
		{
			Hero = hero;
		}
	}

	private readonly struct FsmPulse
	{
		internal readonly NativeContext.Lease Lease;

		internal readonly int StackDepth;

		internal FsmPulse(NativeContext.Lease lease, int depth)
		{
			Lease = lease;
			StackDepth = depth;
		}
	}

	private readonly struct StockScope
	{
		internal readonly NativeContext.Lease Lease;

		internal readonly PartyInteractionRouting? Routing;

		internal readonly PartyInteractionRouting.StockView? View;

		internal readonly bool Closing;

		internal StockScope(NativeContext.Lease lease, PartyInteractionRouting? routing = null, PartyInteractionRouting.StockView? view = null, bool closing = false)
		{
			Lease = lease;
			Routing = routing;
			View = view;
			Closing = closing;
		}
	}

	private static class WaterExitEffect
	{
		internal static readonly MethodInfo Method = typeof(SurfaceWaterRegion).GetMethod("DoSplashOut", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

		internal static readonly Action<SurfaceWaterRegion, Transform, Vector2> Play = FieldAccess.OpenMethod<Action<SurfaceWaterRegion, Transform, Vector2>>(typeof(SurfaceWaterRegion), "DoSplashOut", new Type[2]
		{
			typeof(Transform),
			typeof(Vector2)
		});
	}

	private sealed class ToolUnlockOrigin
	{
		internal readonly LocalSession Session;

		internal readonly PlayerSlot Buyer;

		private readonly ActorPreparation identity;

		private readonly Func<bool>? interaction;

		internal bool Current
		{
			get
			{
				if (LocalSession.Active == Session && Session.Bound && Session.NativeStateCurrent && identity.Current && Buyer.Requested && Buyer.Ready && Buyer.Connected && !Buyer.Down && !Buyer.Suspended && Buyer.Error.Length == 0)
				{
					return interaction?.Invoke() ?? true;
				}
				return false;
			}
		}

		internal ToolUnlockOrigin(LocalSession session, PlayerSlot buyer)
		{
			Session = session;
			Buyer = buyer;
			identity = new ActorPreparation(session, buyer);
			interaction = session.InteractionRouting?.MenuWitness(buyer);
		}

		internal Action Bind(Action callback)
		{
			bool delivered = false;
			return () =>
			{
				if (delivered || !Current)
				{
					return;
				}
				delivered = true;
				using (Session.Context.Enter(Buyer))
				{
					callback();
				}
			};
		}
	}

	private readonly struct ToolUnlockScope
	{
		internal readonly ToolUnlockOrigin? Previous;

		internal readonly NativeContext.Lease World;

		internal ToolUnlockScope(ToolUnlockOrigin? previous, NativeContext.Lease world)
		{
			Previous = previous;
			World = world;
		}
	}

	private readonly struct TravelPaneScope
	{
		internal readonly NativeContext.Lease Lease;

		internal readonly TravelMenus.PaneFooter Footer;

		internal TravelPaneScope(NativeContext.Lease lease, TravelMenus.PaneFooter footer)
		{
			Lease = lease;
			Footer = footer;
		}
	}

	private readonly struct DeathScope
	{
		internal readonly NativeContext.Lease Lease;

		internal readonly bool Native;

		internal DeathScope(NativeContext.Lease lease, bool native)
		{
			Lease = lease;
			Native = native;
		}
	}

	private readonly struct MemoryScope
	{
		internal readonly NativeContext.Lease Lease;

		internal readonly LocalSession? Session;

		internal readonly bool Before;

		internal MemoryScope(LocalSession session, NativeContext.Lease lease)
		{
			Session = session;
			Lease = lease;
			Before = session.Primary.Data.HasStoredMemoryState;
		}
	}

	private readonly struct StoryScope
	{
		internal readonly NativeContext.Lease Lease;

		internal readonly PartyStoryEquipment.Change? Change;

		internal StoryScope(NativeContext.Lease lease, PartyStoryEquipment.Change? change)
		{
			Lease = lease;
			Change = change;
		}
	}

	private readonly struct InteractionRequestScope
	{
		internal readonly NativeContext.Lease Lease;

		internal readonly bool Accepted;

		internal readonly LocalSession? Session;

		internal readonly object? Request;

		internal InteractionRequestScope(NativeContext.Lease lease, LocalSession? session = null, object? request = null)
		{
			Lease = lease;
			Accepted = true;
			Session = session;
			Request = request;
		}
	}

	private readonly struct CameraInstantScope
	{
		internal readonly NativeContext.Lease Context;

		internal readonly CameraPositioning.InstantRequest? Request;

		internal CameraInstantScope(NativeContext.Lease context, CameraPositioning.InstantRequest request)
		{
			Context = context;
			Request = request;
		}
	}

	private sealed class CameraQuery
	{
		internal readonly Collider2D[] Buffer = new Collider2D[256];
	}

	private sealed class BindPayout
	{
		internal LocalSession Session;

		internal PlayerSlot Player;

		internal PlayerData Data;

		internal ActorHandle Handle;

		internal int Before;

		internal int Amount;
	}

	private struct ContactTransitionScope
	{
		internal NativeContext.Lease Lease;

		internal TransitionLifetimes.Activation? Activation;
	}

	private readonly struct TravelMenuScope
	{
		internal readonly NativeContext.Lease Lease;

		internal readonly TravelMenus.Activation? Entry;

		internal readonly TravelMenus.Activation? Previous;

		internal TravelMenuScope(NativeContext.Lease lease, TravelMenus.Activation? entry, TravelMenus.Activation? previous)
		{
			Lease = lease;
			Entry = entry;
			Previous = previous;
		}
	}

	private readonly struct RoutineStop
	{
		internal readonly IDisposable? Routine;

		internal readonly TravelCutsceneInputs.Run? Cutscene;

		internal readonly Coroutine? Handle;

		internal RoutineStop(IDisposable? routine, TravelCutsceneInputs.Run? cutscene, Coroutine? handle = null)
		{
			Routine = routine;
			Cutscene = cutscene;
			Handle = handle;
		}
	}

	private readonly struct PlateCollisionLease : IDisposable
	{
		internal readonly NativeContext.Lease Context;

		private readonly ContactOrigin.Lease origin;

		internal PlateCollisionLease(NativeContext.Lease context, ContactOrigin.Lease origin)
		{
			Context = context;
			this.origin = origin;
		}

		public void Dispose()
		{
			try
			{
				Context.Dispose();
			}
			finally
			{
				origin.Dispose();
			}
		}
	}

	private static readonly Type BattleStartIterator = typeof(BattleScene).GetNestedTypes(BindingFlags.NonPublic).Single((Type t) => t.Name.StartsWith("<DoStartBattle>", StringComparison.Ordinal));

	private static readonly FieldInfo BattleStartHost = FieldAccess.Field(BattleStartIterator, "<>4__this");

	private static readonly FieldAccess.InstanceField<GameManager, List<GameManager.ISkippable>?> RegisteredSkips = FieldAccess.Instance<GameManager, List<GameManager.ISkippable>>("skippables");

	private static readonly ConditionalWeakTable<DamageHero, ActorDamageCooldown> BounceCooldowns = new ConditionalWeakTable<DamageHero, ActorDamageCooldown>();

	private static readonly Action<InteractableBase> NativeInspectDisable = FieldAccess.OpenMethod<Action<InteractableBase>>(typeof(InteractableBase), "DisableInteraction", Array.Empty<Type>());

	private static readonly FieldAccess.InstanceField<Fsm, Fsm?> NativeFsmHost = FieldAccess.Instance<Fsm, Fsm>("host");

	private static readonly FieldAccess.InstanceField<Fsm, FsmState?> QueuedFleaState = FieldAccess.Instance<Fsm, FsmState>("switchToState");

	private static readonly ConditionalWeakTable<PlayerSlot, HitWindows> HitWindowOwners = new ConditionalWeakTable<PlayerSlot, HitWindows>();

	private static readonly FieldAccess.InstanceField<HeroController, Coroutine?> HazardInvulnerability = FieldAccess.Instance<HeroController, Coroutine>("hazardInvulnRoutine");

	private static readonly FieldAccess.InstanceField<HeroController, Coroutine?> DamageRecoil = FieldAccess.Instance<HeroController, Coroutine>("recoilRoutine");

	private static readonly FieldAccess.InstanceField<HeroController, float> DamageRecoilTimer = FieldAccess.Instance<HeroController, float>("recoilTimer");

	private static readonly FieldAccess.InstanceField<HeroController, InvulnerablePulse?> DamagePulse = FieldAccess.Instance<HeroController, InvulnerablePulse>("invPulse");

	[ThreadStatic]
	private static HeroController? environmentalHit;

	private static readonly FieldAccess.InstanceField<MapMarkerMenu, PlayerData> MarkerData = FieldAccess.Instance<MapMarkerMenu, PlayerData>("pd");

	private static readonly FieldInfo AttackField = typeof(HeroActions).GetField("Attack");

	private static readonly MethodInfo IsAttackHeld = typeof(OneAxisInputControl).GetProperty("IsPressed").GetMethod;

	private static readonly MethodInfo CanCharge = typeof(HeroController).GetMethod("CanNailCharge", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

	private static readonly MethodInfo GetActionTarget = typeof(Fsm).GetMethod("GetOwnerDefaultTarget", new Type[1] { typeof(FsmOwnerDefault) });

	private static readonly ConditionalWeakTable<TrackTriggerObjects, TrackerSubscription> TrackerSubscriptions = new ConditionalWeakTable<TrackTriggerObjects, TrackerSubscription>();

	private static readonly FieldAccess.InstanceField<PlayMakerFSM, Fsm?> ComponentFsm = FieldAccess.Instance<PlayMakerFSM, Fsm>("fsm");

	private static readonly FieldAccess.InstanceField<UIManager, CanvasGroup?> PauseDimmer = FieldAccess.Instance<UIManager, CanvasGroup>("modalDimmer");

	private static readonly FieldAccess.StaticField<ShopMenuStock?> ExistingShop = FieldAccess.Static<ShopMenuStock>(typeof(ShopOwnerBase), "_spawnedShop");

	private static readonly FieldAccess.InstanceField<ShopMenuStock, List<ShopItemStats>> AvailableStock = FieldAccess.Instance<ShopMenuStock, List<ShopItemStats>>("availableStock");

	private static readonly FieldAccess.InstanceField<ShopSubItemSelection, PlayMakerFSM?> StockList = FieldAccess.Instance<ShopSubItemSelection, PlayMakerFSM>("itemListFsm");

	private static readonly FieldAccess.InstanceField<ShopSubItemSelection, float> StockCloseTimer = FieldAccess.Instance<ShopSubItemSelection, float>("endTimer");

	private const BindingFlags WaterInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

	[ThreadStatic]
	private static ToolUnlockOrigin? toolUnlockOrigin;

	private const string Owner = "io.github.raulsb-code.silksonglocal8.actors";

	private readonly Harmony? harmony;

	private readonly LocalSession? s;

	private readonly bool planning;

	private int planned;

	private Dictionary<MethodBase, string[]>? plannedBindings;

	private readonly HashSet<MethodBase> installed = new HashSet<MethodBase>();

	private readonly HashSet<Type> scanned = new HashSet<Type>();

	private readonly HashSet<Type> inventoryTypes = new HashSet<Type>();

	private static readonly ConditionalWeakTable<IEnumerator, OwnedRoutine> RoutineMap = new ConditionalWeakTable<IEnumerator, OwnedRoutine>();

	private static int spawning;

	private static readonly ConditionalWeakTable<IEnumerator, WorldRoutine> SharedRoutineMap = new ConditionalWeakTable<IEnumerator, WorldRoutine>();

	private static readonly ConditionalWeakTable<Coroutine, WorldRoutine> WorldRoutineHandles = new ConditionalWeakTable<Coroutine, WorldRoutine>();

	private static readonly ConditionalWeakTable<Coroutine, OwnedRoutine> OwnedRoutineHandles = new ConditionalWeakTable<Coroutine, OwnedRoutine>();

	private static readonly ConditionalWeakTable<Coroutine, IDisposable> TransportRoutineHandles = new ConditionalWeakTable<Coroutine, IDisposable>();

	private static readonly Type TravelStartIterator = typeof(FastTravelCutscene).GetNestedTypes(BindingFlags.NonPublic).Single((Type t) => t.Name.StartsWith("<Start>", StringComparison.Ordinal));

	private static readonly FieldInfo TravelStartHost = FieldAccess.Field(TravelStartIterator, "<>4__this");

	private static readonly Type AbyssIterator = typeof(AbyssWater).GetNestedTypes(BindingFlags.NonPublic).Single((Type t) => t.Name.StartsWith("<EffectFollowHero>", StringComparison.Ordinal));

	private static readonly FieldInfo AbyssInside = FieldAccess.Field(typeof(AbyssWater), "insideHero");

	private static readonly FieldInfo AbyssTarget = FieldAccess.Field(AbyssIterator, "<heroTrans>5__5");

	private static readonly ConditionalWeakTable<IEnumerator, TravelCutsceneInputs.Run> TravelCutsceneRuns = new ConditionalWeakTable<IEnumerator, TravelCutsceneInputs.Run>();

	private static readonly ConditionalWeakTable<Coroutine, TravelCutsceneInputs.Run> TravelCutsceneHandles = new ConditionalWeakTable<Coroutine, TravelCutsceneInputs.Run>();

	private static readonly Type CameraPositionIterator = typeof(CameraController).GetNestedTypes(BindingFlags.NonPublic).Single((Type t) => t.Name.StartsWith("<DoPositionToHero>", StringComparison.Ordinal));

	private static readonly FieldInfo CameraPositionHost = FieldAccess.Field(CameraPositionIterator, "<>4__this");

	private static readonly FieldAccess.StaticField<bool> CameraPositionFlag = FieldAccess.Static<bool>(typeof(CameraController), "<IsPositioningCamera>k__BackingField");

	private static readonly FieldAccess.InstanceField<CameraController, Coroutine?> CameraPositionHandle = FieldAccess.Instance<CameraController, Coroutine>("positionToHeroCoroutine");

	private static readonly FieldAccess.InstanceField<CameraTarget, HeroController> CameraTargetHero = FieldAccess.Instance<CameraTarget, HeroController>("hero_ctrl");

	private static readonly ConditionalWeakTable<TrackTriggerObjects, CameraQuery> CameraQueries = new ConditionalWeakTable<TrackTriggerObjects, CameraQuery>();

	private static readonly FieldAccess.StaticField<Collider2D[]> NativeTriggerBuffer = FieldAccess.Static<Collider2D[]>(typeof(TrackTriggerObjects), "_tempResults");

	private static readonly HashSet<string> Messages = new HashSet<string>(StringComparer.Ordinal)
	{
		"Awake", "OnEnable", "Start", "Update", "FixedUpdate", "LateUpdate", "LateFixedUpdate", "OnDisable", "OnDestroy", "OnTriggerEnter2D",
		"OnTriggerStay2D", "OnTriggerExit2D", "OnCollisionEnter2D", "OnCollisionStay2D", "OnCollisionExit2D", "OnParticleCollision", "OnLevelUnload", "ReceiveEvent"
	};

	private static readonly HashSet<string> PersonalEvents = new HashSet<string>(StringComparer.Ordinal)
	{
		"FSM CANCEL", "HERO DEATH", "HERO HAZARD DEATH", "HERO HEALED", "HERO HEALED TO MAX", "HEALTH UPDATE", "HERO DAMAGED", "HERO DAMAGED EXTRA", "TOOL EQUIPS CHANGED", "POST TOOL EQUIPS CHANGED",
		"MAGIC USE", "CHARM INDICATOR CHECK", "FROST HEALTH UPDATE", "LAVA BELL UPDATE", "WARRIOR UPDATE", "SILK REFRESHED", "SILK SPOOL BROKEN", "SILK SPOOL REPAIRED", "CLEAR EFFECTS", "HAZARD RESET",
		"HERO SURFACE", "BIND FAILED", "EXTRACT CANCEL", "MAGGOT CHECK", "HERO SURFACE ENTER", "HERO SURFACE EXIT", "START EXTRACT M", "START EXTRACT SWAMP", "START EXTRACT BLUEBLOOD", "START EXTRACT B",
		"LAVA BELL RECHARGING", "LAVA BELL USED", "LAVA BELL RESET", "FROST UPDATE HEALTH", "REMINDER BIND", "WARRIOR RAGE ENDED", "WARRIOR RAGE STARTED", "REGENERATED SILK CHUNK", "SILK CURSED UPDATE", "HAZARD RESPAWN RESET",
		"SPOOL UNBROKEN", "CLEAR EFFECTS INSTANT", "UPDATE BLUE HEALTH", "ADD BLUE HEALTH", "ADD QUEUED BLUE HEALTH", "COG DAMAGE", "BIND FAILED NOT ENOUGH", "FLINT SLATE EXPIRE", "TOOL PIN THUNKED"
	};

	private static readonly FieldAccess.InstanceField<HeroControllerMethods, HeroController> ActionHero = FieldAccess.Instance<HeroControllerMethods, HeroController>("heroController");

	private static readonly FieldAccess.InstanceField<HeroControllerMethods, bool> ActionHasHero = FieldAccess.Instance<HeroControllerMethods, bool>("hasHero");

	private static readonly FieldAccess.InstanceField<AlertRange, HeroController> AlertHero = FieldAccess.Instance<AlertRange, HeroController>("hero");

	private static readonly FieldAccess.InstanceField<AlertRange, bool> AlertHasHero = FieldAccess.Instance<AlertRange, bool>("hasHero");

	private static readonly FieldAccess.InstanceField<Walker, LineOfSightDetector?> WalkerSight = FieldAccess.Instance<Walker, LineOfSightDetector>("lineOfSightDetector");

	private static readonly Action<LineOfSightDetector> NativeSight = FieldAccess.OpenMethod<Action<LineOfSightDetector>>(typeof(LineOfSightDetector), "Update", Array.Empty<Type>());

	private static readonly Action<AlertRange> NativeAlertSight = FieldAccess.OpenMethod<Action<AlertRange>>(typeof(AlertRange), "UpdateLineOfSight", Array.Empty<Type>());

	private static readonly Type WalkerIterator = typeof(WalkerV2).GetNestedTypes(BindingFlags.NonPublic).Single((Type t) => t.Name.StartsWith("<Walking>", StringComparison.Ordinal));

	private static readonly FieldInfo WalkerIteratorHost = FieldAccess.Field(WalkerIterator, "<>4__this");

	private static readonly FieldAccess.InstanceField<ToolItemManager, bool> QueueEquips = FieldAccess.Instance<ToolItemManager, bool>("queueEquipsChanged");

	private static readonly FieldAccess.StaticField<Action> EquippedCallbacks = FieldAccess.Static<Action>(typeof(ToolItemManager), "OnEquippedStateChanged");

	private static readonly FieldAccess.StaticField<HashSet<UnityEngine.Object>> UnityInvul = FieldAccess.Static<HashSet<UnityEngine.Object>>(typeof(HeroInvincibilitySource), "UNITY_SOURCES");

	private static readonly FieldAccess.StaticField<HashSet<object>> ManagedInvul = FieldAccess.Static<HashSet<object>>(typeof(HeroInvincibilitySource), "MANAGED_SOURCES");

	private static readonly FieldAccess.InstanceField<UISelectionList, bool> UiListActive = FieldAccess.Instance<UISelectionList, bool>("isActive");

	[ThreadStatic]
	private static TravelMenus.Activation? registeringMenu;

	private void InstallAnimationCallbacks()
	{
		Patch(typeof(tk2dSpriteAnimator).GetMethod("Play", new Type[1] { typeof(tk2dSpriteAnimationClip) }), null, "SharedWeakPlayPostfix");
		Type[] types = AnimationCallbacks.Types;
		foreach (Type type in types)
		{
			BindingFlags bindingAttr = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
			MethodInfo methodInfo = type.GetMethod("DoPlayAnimationWithEvents", bindingAttr) ?? type.GetMethod("DoWatchAnimationWithEvents", bindingAttr);
			Patch(type.GetMethod("OnEnter", bindingAttr), "AnimationEnterPrefix", null, "AnimationFinalizer", (methodInfo == null) ? "AnimationCallbackTranspiler" : null);
			if (methodInfo != null)
			{
				Patch(methodInfo, "AnimationRegisterPrefix", null, "AnimationFinalizer", "AnimationCallbackTranspiler");
			}
			Patch(type.GetMethod("OnUpdate", bindingAttr), "EffectActionPrefix", null, "EffectFinalizer", (type == typeof(Tk2dPlayAnimationWithEventsV3)) ? "AnimationReplayTranspiler" : null);
			MethodInfo method = type.GetMethod("OnExit", bindingAttr);
			if (method != null)
			{
				Patch(method, "AnimationExitPrefix", null, "EffectFinalizer");
			}
		}
	}

	private static void SharedWeakPlayPostfix(tk2dSpriteAnimator __instance, tk2dSpriteAnimationClip clip)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && active.Bound)
		{
			SharedWeakness.Played(active, __instance, clip, FsmOrigins.Action);
		}
	}

	// null = not checked yet. Whether InstallAnimationCallbacks' Play(clip) postfix actually got attached.
	private static bool? sharedWeakPlayAttached;

	private static void CorePlayPostfix(tk2dSpriteAnimator __instance, tk2dSpriteAnimationClip clip)
	{
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound)
		{
			return;
		}
		if (!sharedWeakPlayAttached.HasValue)
		{
			MethodInfo method = typeof(tk2dSpriteAnimator).GetMethod("Play", new Type[1] { typeof(tk2dSpriteAnimationClip) });
			Patches patchInfo = Harmony.GetPatchInfo(method);
			sharedWeakPlayAttached = patchInfo != null && patchInfo.Postfixes.Any((HarmonyLib.Patch p) => p.PatchMethod.Name == "SharedWeakPlayPostfix");
			active.ReportFlow("hooks", "tk2dSpriteAnimator.Play(clip) SharedWeakPlayPostfix attached=" + sharedWeakPlayAttached.Value + (sharedWeakPlayAttached.Value ? "" : "; core Play postfix now feeds SharedWeakness"));
		}
		if (!sharedWeakPlayAttached.Value)
		{
			SharedWeakness.Played(active, __instance, clip, FsmOrigins.Action);
		}
		SequenceMirror.Played(active, __instance, clip);
	}

	private static bool AnimationEnterPrefix(FsmStateAction __instance, MethodBase __originalMethod, out AnimationScope __state)
	{
		return AnimationBegin(__instance, __originalMethod, entry: true, out __state);
	}

	private static bool AnimationRegisterPrefix(FsmStateAction __instance, MethodBase __originalMethod, out AnimationScope __state)
	{
		return AnimationBegin(__instance, __originalMethod, entry: false, out __state);
	}

	private static bool AnimationBegin(FsmStateAction action, MethodBase method, bool entry, out AnimationScope state)
	{
		state = default;
		if (!EffectActionPrefix(action, method, out var __state))
		{
			return false;
		}
		try
		{
			LocalSession active = LocalSession.Active;
			state = new AnimationScope(__state, (active != null && active.Bound) ? AnimationCallbacks.Begin(active, action, entry) : null);
			if (active != null && active.Bound)
			{
				SharedWeakness.StartingAction(active, action);
			}
			return true;
		}
		catch
		{
			__state.Dispose();
			throw;
		}
	}

	private static bool AnimationExitPrefix(FsmStateAction __instance, MethodBase __originalMethod, out EffectScope __state)
	{
		AnimationCallbacks.Retire(__instance);
		return EffectActionPrefix(__instance, __originalMethod, out __state);
	}

	private static Exception? AnimationFinalizer(Exception? __exception, AnimationScope __state)
	{
		try
		{
			if (__exception != null)
			{
				AnimationCallbacks.Failed(__state.Run);
				try
				{
					SharedWeakness.Failed(LocalSession.Active, FsmOrigins.Action?.Fsm ?? FsmOrigins.State?.Fsm);
				}
				catch (Exception cleanup)
				{
					__exception = RoutineErrors.Join("Native animation and shared event cleanup failed.", __exception, cleanup);
				}
			}
			return ScopeFinalizer(__exception, default);
		}
		finally
		{
			__state.Effect.Dispose();
		}
	}

	private static IEnumerable<CodeInstruction> AnimationCallbackTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		List<CodeInstruction> list = new List<CodeInstruction>();
		int num = 0;
		int num2 = 0;
		MethodInfo methodInfo = null;
		foreach (CodeInstruction instruction in instructions)
		{
			if (instruction.opcode == OpCodes.Ldftn)
			{
				methodInfo = instruction.operand as MethodInfo;
			}
			list.Add(instruction);
			if (instruction.opcode != OpCodes.Newobj || !(instruction.operand is ConstructorInfo constructorInfo))
			{
				continue;
			}
			string text = null;
			if (methodInfo?.Name == "AnimationEventDelegate" && constructorInfo.DeclaringType == typeof(Action<tk2dSpriteAnimator, tk2dSpriteAnimationClip, int>))
			{
				text = "OwnEvent";
				num++;
			}
			if (methodInfo?.Name == "AnimationCompleteDelegate" && constructorInfo.DeclaringType == typeof(Action<tk2dSpriteAnimator, tk2dSpriteAnimationClip>))
			{
				text = "OwnComplete";
				num2++;
			}
			methodInfo = null;
			if (text == null)
			{
				continue;
			}
			CodeInstruction codeInstruction = new CodeInstruction(instruction);
			codeInstruction.blocks.RemoveAll((ExceptionBlock b) => b.blockType == ExceptionBlockType.EndExceptionBlock);
			list[list.Count - 1] = codeInstruction;
			list.Add(new CodeInstruction(OpCodes.Ldarg_0));
			CodeInstruction codeInstruction2 = new CodeInstruction(OpCodes.Call, typeof(AnimationCallbacks).GetMethod(text, BindingFlags.Static | BindingFlags.NonPublic));
			foreach (ExceptionBlock block in instruction.blocks)
			{
				if (block.blockType == ExceptionBlockType.EndExceptionBlock)
				{
					codeInstruction2.blocks.Add(block);
				}
			}
			list.Add(codeInstruction2);
		}
		if (num != 1 || num2 != 1)
		{
			throw new InvalidOperationException("Native animation registration changed: events=" + num + " completions=" + num2);
		}
		return list;
	}

	private static void AnimationReplay(tk2dSpriteAnimator sprite, tk2dSpriteAnimationClip clip, FsmStateAction action)
	{
		if (AnimationCallbacks.Replay(action, sprite))
		{
			sprite.Play(clip);
		}
	}

	private static IEnumerable<CodeInstruction> AnimationReplayTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		List<CodeInstruction> list = new List<CodeInstruction>();
		int num = 0;
		MethodInfo method = typeof(tk2dSpriteAnimator).GetMethod("Play", new Type[1] { typeof(tk2dSpriteAnimationClip) });
		foreach (CodeInstruction instruction in instructions)
		{
			if (!instruction.Calls(method))
			{
				list.Add(instruction);
				continue;
			}
			CodeInstruction codeInstruction = new CodeInstruction(instruction)
			{
				opcode = OpCodes.Ldarg_0,
				operand = null
			};
			codeInstruction.blocks.Clear();
			CodeInstruction codeInstruction2 = new CodeInstruction(OpCodes.Call, Callback("AnimationReplay"));
			foreach (ExceptionBlock block in instruction.blocks)
			{
				if (block.blockType == ExceptionBlockType.EndExceptionBlock)
				{
					codeInstruction2.blocks.Add(block);
				}
				else
				{
					codeInstruction.blocks.Add(block);
				}
			}
			list.Add(codeInstruction);
			list.Add(codeInstruction2);
			num++;
		}
		if (num != 1)
		{
			throw new InvalidOperationException("Native animation replay changed: " + num);
		}
		return list;
	}

	private static bool BattleContactPrefix(BattleScene __instance, Collider2D collision, out BattleContactScope __state)
	{
		__state = default;
		LocalSession localSession = NativeSession();
		if (localSession == null || !localSession.Bound || localSession.Arenas == null)
		{
			return true;
		}
		PlayerSlot playerSlot = localSession.Resolve(collision);
		if (playerSlot == null)
		{
			return !localSession.RetiredSource(collision ? collision.gameObject : null);
		}
		if (!collision || (object)collision.gameObject != playerSlot.Hero.gameObject || !localSession.Arenas.CanInitiate(playerSlot))
		{
			return false;
		}
		NativeContext.Lease context = localSession.Context.Enter(playerSlot);
		ContactOrigin.Lease origin = ContactOrigin.Enter(collision);
		try
		{
			__state = new BattleContactScope(context, origin, PartyArenas.EnterContact(localSession, __instance, playerSlot, collision));
			return true;
		}
		catch
		{
			origin.Dispose();
			context.Dispose();
			throw;
		}
	}

	private static Exception? BattleContactFinalizer(Exception? __exception, BattleContactScope __state)
	{
		if (!__state.Active)
		{
			return __exception;
		}
		RoutineErrors routineErrors = default;
		if (__exception != null)
		{
			routineErrors.Add(__exception);
		}
		try
		{
			__state.Source.Dispose();
		}
		catch (Exception error)
		{
			routineErrors.Add(error);
		}
		try
		{
			__state.Origin.Dispose();
		}
		catch (Exception error2)
		{
			routineErrors.Add(error2);
		}
		try
		{
			__state.Context.Dispose();
		}
		catch (Exception error3)
		{
			routineErrors.Add(error3);
		}
		return routineErrors.Result("Battle contact and source cleanup failed.");
	}

	private static void BattleLockedPostfix(BattleScene __instance)
	{
		LocalSession localSession = NativeSession();
		if (localSession != null && localSession.Bound)
		{
			localSession.Arenas?.ObserveLock(__instance);
		}
	}

	private static void BattleRoutinePostfix(BattleScene __instance, ref IEnumerator __result)
	{
		LocalSession localSession = NativeSession();
		if (localSession != null && localSession.Bound && localSession.Arenas != null && !(__result is WorldRoutine) && !(__result?.GetType() != BattleStartIterator) && BattleStartHost.GetValue(__result) == __instance)
		{
			__result = localSession.Arenas.Wrap(__instance, __result, PartyArenas.Source(localSession, __instance));
		}
	}

	private static void TravelDeregisterIfRegistered(GameManager manager, GameManager.ISkippable source)
	{
		if (RegisteredSkips.Get(manager) != null)
		{
			manager.DeregisterSkippable(source);
		}
	}

	internal static IEnumerable<CodeInstruction> TravelDestroyTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		int matches = 0;
		MethodInfo original = typeof(GameManager).GetMethod("DeregisterSkippable", new Type[1] { typeof(GameManager.ISkippable) });
		foreach (CodeInstruction instruction in instructions)
		{
			if (!instruction.Calls(original))
			{
				yield return instruction;
				continue;
			}
			yield return new CodeInstruction(instruction)
			{
				opcode = OpCodes.Call,
				operand = Callback("TravelDeregisterIfRegistered")
			};
			matches++;
		}
		if (matches != 1)
		{
			throw new InvalidOperationException("Native travel destruction contract changed: " + matches);
		}
	}

	private static int BoundedSilkRegenTarget(PlayerData data)
	{
		int currentSilkRegenMax = data.CurrentSilkRegenMax;
		LocalSession? active = LocalSession.Active;
		if (active == null || !active.Bound || data.UnlockSilkFinalCutscene)
		{
			return currentSilkRegenMax;
		}
		return Math.Min(currentSilkRegenMax, data.CurrentSilkMax);
	}

	private static IEnumerable<CodeInstruction> BoundedSilkRegenTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		MethodInfo original = AccessTools.PropertyGetter(typeof(PlayerData), "CurrentSilkRegenMax");
		int changed = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (!instruction.Calls(original))
			{
				yield return instruction;
				continue;
			}
			changed++;
			yield return new CodeInstruction(instruction)
			{
				opcode = OpCodes.Call,
				operand = Callback("BoundedSilkRegenTarget")
			};
		}
		if (changed != 1 && changed != 2)
		{
			throw new InvalidOperationException("The native silk regeneration limits changed.");
		}
	}

	private void InstallBenchTargets()
	{
		MethodInfo method = typeof(Fsm).GetMethod("GetOwnerDefaultTarget", new Type[1] { typeof(FsmOwnerDefault) });
		Patch(method, null, "BenchTargetPostfix");
		Patch(typeof(CallMethodProper).GetMethod("DoMethodCall", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), null, null, null, "BenchLookupTranspiler");
		Patch(typeof(SendMessage).GetMethod("DoSendMessage", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), null, null, null, "BenchLookupTranspiler");
		Patch(typeof(SetPosition).GetMethod("DoSetPosition", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), null, null, null, "BenchPositionTranspiler");
	}

	private static void BenchTargetPostfix(Fsm __instance, ref GameObject __result)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && active.Bound)
		{
			__result = active.Benches.BenchTarget(__instance, __result);
			if (active.FleaGames != null)
			{
				__result = active.FleaGames.Target(__instance, __result);
			}
		}
	}

	private static GameObject BenchLookup(Fsm machine, FsmOwnerDefault target)
	{
		GameObject __result = machine.GetOwnerDefaultTarget(target);
		BenchTargetPostfix(machine, ref __result);
		return __result;
	}

	private static void BenchWorldPlacement(Transform target, Vector3 position, SetPosition action)
	{
		target.position = position;
		RecordBenchPlacement(action, target);
	}

	private static void BenchLocalPlacement(Transform target, Vector3 position, SetPosition action)
	{
		target.localPosition = position;
		RecordBenchPlacement(action, target);
	}

	private static void RecordBenchPlacement(SetPosition action, Transform target)
	{
		if (!action.x.IsNone || !action.vector.IsNone)
		{
			LocalSession.Active?.Benches?.ObserveBenchPlacement(action.Fsm, target);
			LocalSession.Active?.FleaGames?.ObservePlacement(action.Fsm, target);
		}
	}

	private static IEnumerable<CodeInstruction> BenchPositionTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		MethodInfo world = typeof(Transform).GetProperty("position").SetMethod;
		MethodInfo local = typeof(Transform).GetProperty("localPosition").SetMethod;
		int count = 0;
		foreach (CodeInstruction item in BenchLookupTranspiler(instructions))
		{
			string text;
			if (item.Calls(world))
			{
				text = "BenchWorldPlacement";
			}
			else
			{
				text = (item.Calls(local) ? "BenchLocalPlacement" : null);
			}
			if (text == null)
			{
				yield return item;
				continue;
			}
			CodeInstruction codeInstruction = new CodeInstruction(item)
			{
				opcode = OpCodes.Ldarg_0,
				operand = null
			};
			codeInstruction.blocks.Clear();
			CodeInstruction call = new CodeInstruction(OpCodes.Call, Callback(text));
			foreach (ExceptionBlock block in item.blocks)
			{
				if (block.blockType == ExceptionBlockType.EndExceptionBlock)
				{
					call.blocks.Add(block);
				}
				else
				{
					codeInstruction.blocks.Add(block);
				}
			}
			yield return codeInstruction;
			yield return call;
			count++;
		}
		if (count != 2)
		{
			throw new InvalidOperationException("The native bench placement writes changed: " + count);
		}
	}

	private static IEnumerable<CodeInstruction> BenchLookupTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		MethodInfo lookup = typeof(Fsm).GetMethod("GetOwnerDefaultTarget", new Type[1] { typeof(FsmOwnerDefault) });
		int count = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (!instruction.Calls(lookup))
			{
				yield return instruction;
				continue;
			}
			count++;
			yield return new CodeInstruction(instruction)
			{
				opcode = OpCodes.Call,
				operand = Callback("BenchLookup")
			};
		}
		if (count != 1)
		{
			throw new InvalidOperationException("The native bench target lookup changed: " + count);
		}
	}

	private void InstallCanvasMessages()
	{
		Patch(typeof(GenericMessageCanvas).GetMethod("ShowInternal", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), "CanvasShowPrefix", null, "CanvasShowFinalizer", "CanvasShowTranspiler");
		Named(typeof(GenericMessageCanvas), "OkButtonClicked", "CanvasClickPrefix");
		Named(typeof(GenericMessageCanvas), "Hide", "CanvasHidePrefix");
		Named(typeof(GenericMessageCanvas), "OnDestroy", "CanvasDestroyedPrefix");
		string[] array = new string[2] { "StartUIInput", "StopUIInput" };
		foreach (string name in array)
		{
			Patch(typeof(InputHandler).GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), "CanvasInputChanging", null, null, "SafeUiInputTranspiler");
		}
		MethodInfo[] methods = typeof(EventSystem).GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
		foreach (MethodInfo methodInfo in methods)
		{
			string name2 = methodInfo.Name;
			bool flag = ((name2 == "SetSelectedGameObject" || name2 == "set_sendNavigationEvents") ? true : false);
			if (flag && methodInfo.GetMethodBody() != null)
			{
				Patch(methodInfo, "CanvasUiChanging");
			}
		}
		methods = typeof(HollowKnightInputModule).GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
		foreach (MethodInfo methodInfo2 in methods)
		{
			if (!methodInfo2.IsSpecialName && methodInfo2.GetMethodBody() != null)
			{
				Patch(methodInfo2, "CanvasModulePrefix", null, "CanvasModuleFinalizer", "CanvasModuleReadTranspiler");
			}
		}
		array = new string[5] { "SubmitAction", "CancelAction", "JumpAction", "CastAction", "AttackAction" };
		foreach (string name3 in array)
		{
			Patch(typeof(HollowKnightInputModule).GetProperty(name3).GetMethod, null, "CanvasActionPostfix");
		}
		Patch(typeof(HollowKnightInputModule).GetProperty("MoveAction").GetMethod, null, "CanvasMovePostfix");
	}

	private static bool CanvasShowPrefix(GenericMessageCanvas __instance, Action? onOk, out CanvasMessages.Scope __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound || !active.NativeIdentityCurrent)
		{
			CanvasMessages.UnownedShow(__instance);
			return true;
		}
		CanvasMessages.Run run = CanvasMessages.Begin(active, __instance, onOk);
		if (run == null)
		{
			return false;
		}
		__state = new CanvasMessages.Scope(run);
		return true;
	}

	private static Exception? CanvasShowFinalizer(Exception? __exception, CanvasMessages.Scope __state)
	{
		try
		{
			if (__exception != null)
			{
				__state.Run?.Close(restore: true);
			}
		}
		catch (Exception cleanup)
		{
			__exception = RoutineErrors.Join("Native message show and cleanup failed.", __exception, cleanup);
		}
		try
		{
			__state.Dispose();
		}
		catch (Exception cleanup2)
		{
			__exception = RoutineErrors.Join("Native message context restoration failed.", __exception, cleanup2);
		}
		return __exception;
	}

	private static bool CanvasClickPrefix(GenericMessageCanvas __instance)
	{
		return CanvasMessages.Click(__instance);
	}

	private static bool CanvasHidePrefix(GenericMessageCanvas __instance)
	{
		return CanvasMessages.Hiding(__instance);
	}

	private static void CanvasDestroyedPrefix(GenericMessageCanvas __instance)
	{
		CanvasMessages.Disabled(__instance);
	}

	private static void CanvasInputChanging(MethodBase __originalMethod)
	{
		CanvasMessages.InputChanged(LocalSession.Active, __originalMethod.Name);
	}

	private static void CanvasUiChanging()
	{
		CanvasMessages.UiChanged(LocalSession.Active);
	}

	private static void CanvasModulePrefix(HollowKnightInputModule __instance, out CanvasMessages.Scope __state)
	{
		__state = CanvasMessages.EnterModule(LocalSession.Active, __instance);
	}

	private static Exception? CanvasModuleFinalizer(Exception? __exception, CanvasMessages.Scope __state)
	{
		__state.Dispose();
		return __exception;
	}

	private static void CanvasActionPostfix(HollowKnightInputModule __instance, MethodBase __originalMethod, ref PlayerAction __result)
	{
		PlayerSlot playerSlot = CanvasMessages.ForModule(LocalSession.Active, __instance);
		if (playerSlot != null)
		{
			HeroActions actions = playerSlot.Actions;
			__result = __originalMethod.Name switch
			{
				"get_SubmitAction" => actions.MenuSubmit, 
				"get_CancelAction" => actions.MenuCancel, 
				"get_JumpAction" => actions.Jump, 
				"get_CastAction" => actions.Cast, 
				"get_AttackAction" => actions.Attack, 
				_ => __result, 
			};
		}
	}

	private static void CanvasMovePostfix(HollowKnightInputModule __instance, ref PlayerTwoAxisAction __result)
	{
		PlayerSlot playerSlot = CanvasMessages.ForModule(LocalSession.Active, __instance);
		if (playerSlot != null)
		{
			__result = playerSlot.Actions.MoveVector;
		}
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static PlayerAction CanvasReadAction(HollowKnightInputModule module, int kind)
	{
		PlayerSlot playerSlot = CanvasMessages.ForModule(LocalSession.Active, module);
		if (playerSlot != null)
		{
			HeroActions actions = playerSlot.Actions;
			return kind switch
			{
				0 => actions.MenuSubmit, 
				1 => actions.MenuCancel, 
				2 => actions.Jump, 
				3 => actions.Cast, 
				4 => actions.Attack, 
				_ => throw new ArgumentOutOfRangeException("kind"), 
			};
		}
		return kind switch
		{
			0 => module.SubmitAction, 
			1 => module.CancelAction, 
			2 => module.JumpAction, 
			3 => module.CastAction, 
			4 => module.AttackAction, 
			_ => throw new ArgumentOutOfRangeException("kind"), 
		};
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static PlayerTwoAxisAction CanvasReadMove(HollowKnightInputModule module)
	{
		return CanvasMessages.ForModule(LocalSession.Active, module)?.Actions.MoveVector ?? module.MoveAction;
	}

	private static IEnumerable<CodeInstruction> CanvasModuleReadTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		List<CodeInstruction> list = new List<CodeInstruction>();
		foreach (CodeInstruction instruction in instructions)
		{
			if (!(instruction.operand is MethodInfo methodInfo) || methodInfo.DeclaringType != typeof(HollowKnightInputModule) || (instruction.opcode != OpCodes.Call && instruction.opcode != OpCodes.Callvirt))
			{
				list.Add(instruction);
				continue;
			}
			if (methodInfo.Name == "get_MoveAction")
			{
				list.Add(new CodeInstruction(instruction)
				{
					opcode = OpCodes.Call,
					operand = Callback("CanvasReadMove")
				});
				continue;
			}
			int num = methodInfo.Name switch
			{
				"get_SubmitAction" => 0, 
				"get_CancelAction" => 1, 
				"get_JumpAction" => 2, 
				"get_CastAction" => 3, 
				"get_AttackAction" => 4, 
				_ => -1, 
			};
			if (num < 0)
			{
				list.Add(instruction);
				continue;
			}
			CodeInstruction codeInstruction = new CodeInstruction(instruction)
			{
				opcode = OpCodes.Ldc_I4,
				operand = num
			};
			codeInstruction.blocks.Clear();
			CodeInstruction codeInstruction2 = new CodeInstruction(OpCodes.Call, Callback("CanvasReadAction"));
			foreach (ExceptionBlock block in instruction.blocks)
			{
				if (block.blockType == ExceptionBlockType.EndExceptionBlock)
				{
					codeInstruction2.blocks.Add(block);
				}
				else
				{
					codeInstruction.blocks.Add(block);
				}
			}
			list.Add(codeInstruction);
			list.Add(codeInstruction2);
		}
		return list;
	}

	private static Action CanvasBind(Action native, GenericMessageCanvas source)
	{
		return CanvasMessages.Bind(native, source);
	}

	private static IEnumerable<CodeInstruction> CanvasShowTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		List<CodeInstruction> list = new List<CodeInstruction>();
		MethodInfo methodInfo = null;
		int num = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (instruction.opcode == OpCodes.Ldftn)
			{
				methodInfo = instruction.operand as MethodInfo;
			}
			list.Add(instruction);
			if (instruction.opcode != OpCodes.Newobj || !(instruction.operand is ConstructorInfo constructorInfo) || constructorInfo.DeclaringType != typeof(Action) || methodInfo?.Name != "<ShowInternal>b__0")
			{
				continue;
			}
			CodeInstruction codeInstruction = new CodeInstruction(instruction);
			codeInstruction.blocks.RemoveAll((ExceptionBlock b) => b.blockType == ExceptionBlockType.EndExceptionBlock);
			list[list.Count - 1] = codeInstruction;
			list.Add(new CodeInstruction(OpCodes.Ldarg_0));
			CodeInstruction codeInstruction2 = new CodeInstruction(OpCodes.Call, Callback("CanvasBind"));
			foreach (ExceptionBlock block in instruction.blocks)
			{
				if (block.blockType == ExceptionBlockType.EndExceptionBlock)
				{
					codeInstruction2.blocks.Add(block);
				}
			}
			list.Add(codeInstruction2);
			num++;
		}
		if (num != 1)
		{
			throw new InvalidOperationException("Native error-message callback registration changed: " + num);
		}
		return list;
	}

	private void InstallCinematicEmitters()
	{
		Named(typeof(GameCameras), "OnCinematicBegin", "CinematicBeginPrefix", null, "CinematicCallFinalizer");
		Named(typeof(GameCameras), "OnCinematicEnd", "CinematicEndPrefix", null, "CinematicCallFinalizer");
		Patch(typeof(GameCameras).GetProperty("IsInCinematic").SetMethod, "CinematicFlagPrefix", "CinematicFlagPostfix");
		Named(typeof(GameCameras), "OnDestroy", "CinematicCameraDestroyed");
		Named(typeof(CinematicPlayer), "TriggerStartVideo", "CinematicTriggerPrefix");
		Named(typeof(GameManager), "SetState", "CinematicStateChanging");
		Patch(typeof(CinematicPlayer).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic), "CinematicDestroyPrefix", null, "CinematicDestroyFinalizer", "CinematicDestroyTranspiler");
		Patch(typeof(CinematicPlayer).GetMethod("FinishVideo", BindingFlags.Instance | BindingFlags.NonPublic), "CinematicFinishPrefix", null, "CinematicEmissionFinalizer", "CinematicFinishTranspiler");
		(Type, string)[] array = new (Type, string)[4]
		{
			(typeof(CinematicPlayer), "StartVideo"),
			(typeof(CinematicPlayer), "FinishInGameVideo"),
			(typeof(OpeningSequence), "StartAsync"),
			(typeof(OpeningSequence), "StartSync")
		};
		for (int i = 0; i < array.Length; i++)
		{
			(Type, string) item = array[i];
			Named(item.Item1, item.Item2, null, (item.Item2 == "FinishInGameVideo") ? "CinematicFinishFactoryPostfix" : "CinematicFactoryPostfix");
			Type type = item.Item1.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).Single((Type t) => t.Name.StartsWith("<" + item.Item2 + ">", StringComparison.Ordinal));
			Patch(type.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), (item.Item2 == "FinishInGameVideo") ? "CinematicFinishMovePrefix" : null, null, (item.Item2 == "FinishInGameVideo") ? "CinematicFinishMoveFinalizer" : null, "CinematicIteratorTranspiler");
		}
	}

	private static void CinematicBeginPrefix(GameCameras __instance, out NativeCinematics.CallScope __state)
	{
		__state = NativeCinematics.Call(__instance, beginning: true);
	}

	private static bool CinematicEndPrefix(GameCameras __instance, out NativeCinematics.CallScope __state)
	{
		__state = NativeCinematics.Call(__instance, beginning: false);
		return __state.EndAllowed;
	}

	private static Exception? CinematicCallFinalizer(Exception? __exception, NativeCinematics.CallScope __state)
	{
		__state?.Dispose();
		return __exception;
	}

	private static bool CinematicFlagPrefix(GameCameras __instance, bool value)
	{
		return NativeCinematics.CanSet(__instance, value);
	}

	private static void CinematicFlagPostfix(GameCameras __instance, bool value, bool __runOriginal)
	{
		NativeCinematics.FlagChanged(__instance, value, __runOriginal);
		if (!NativeCinematics.InCall)
		{
			LocalSession active = LocalSession.Active;
			if (active != null)
			{
				CinematicRestoration.Flush(active);
			}
		}
	}

	private static void CinematicCameraDestroyed(GameCameras __instance)
	{
		NativeCinematics.CameraDestroyed(__instance);
	}

	private static void CinematicTriggerPrefix(CinematicPlayer __instance)
	{
		NativeCinematics.Triggered(__instance);
	}

	private static void CinematicFactoryPostfix(object __instance, IEnumerator __result)
	{
		if (__result != null)
		{
			NativeCinematics.Start(__instance, __result);
		}
	}

	private static void CinematicFinishFactoryPostfix(object __instance, IEnumerator __result)
	{
		if (__result != null)
		{
			NativeCinematics.Start(__instance, __result, finishing: true);
		}
	}

	private static void CinematicFinishPrefix(CinematicPlayer __instance, out NativeCinematics.EmissionScope __state)
	{
		__state = NativeCinematics.Finish(__instance);
	}

	private static Exception? CinematicEmissionFinalizer(Exception? __exception, NativeCinematics.EmissionScope __state)
	{
		__state?.Dispose();
		return __exception;
	}

	private static void CinematicBeginIterator(GameCameras camera, IEnumerator iterator)
	{
		NativeCinematics.FromIterator(camera, iterator, begin: true);
	}

	private static void CinematicEndIterator(GameCameras camera, IEnumerator iterator)
	{
		NativeCinematics.FromIterator(camera, iterator, begin: false);
	}

	private static void CinematicEndSource(GameCameras camera, CinematicPlayer source)
	{
		NativeCinematics.FromSource(camera, source);
	}

	private static void CinematicStateChanging(GameManager __instance)
	{
		CanvasMessages.UiChanged(LocalSession.Active);
		CinematicRestoration.StateChanging(__instance);
	}

	private static bool CinematicFinishMovePrefix(IEnumerator __instance, ref bool __result, out CinematicRestoration.Step __state)
	{
		__state = CinematicRestoration.Enter(__instance);
		if (!__state.Allowed)
		{
			__result = false;
		}
		return __state.Allowed;
	}

	private static Exception? CinematicFinishMoveFinalizer(Exception? __exception, bool __result, CinematicRestoration.Step __state)
	{
		try
		{
			__state?.Finish(__result, __exception);
		}
		catch (Exception cleanup)
		{
			__exception = RoutineErrors.Join("Cinematic footer completion failed", __exception, cleanup);
		}
		try
		{
			__state?.Dispose();
		}
		catch (Exception cleanup2)
		{
			__exception = RoutineErrors.Join("Cinematic restoration failed", __exception, cleanup2);
		}
		return __exception;
	}

	private static void CinematicDestroyPrefix(CinematicPlayer __instance, out CinematicRestoration.Entry? __state)
	{
		__state = CinematicRestoration.Destroying(__instance);
	}

	private static Exception? CinematicDestroyFinalizer(Exception? __exception, CinematicRestoration.Entry? __state)
	{
		try
		{
			CinematicRestoration.Destroyed(__state, __exception);
			return __exception;
		}
		catch (Exception cleanup)
		{
			return RoutineErrors.Join("Cinematic destruction and restoration failed", __exception, cleanup);
		}
	}

	private static void CinematicStartedState(GameManager manager, GameState value, IEnumerator iterator)
	{
		CinematicRestoration.StartedState(manager, value, iterator);
	}

	private static void CinematicRestoreState(GameManager manager, GameState value, IEnumerator iterator)
	{
		CinematicRestoration.Queue(iterator, CinematicRestoration.Part.State, (CinematicBackend engine) =>
		{
			engine.State(manager, value);
		});
	}

	private static void CinematicRestoreInput(InputHandler input, IEnumerator iterator)
	{
		CinematicRestoration.Queue(iterator, CinematicRestoration.Part.Input, (CinematicBackend engine) =>
		{
			engine.Accept(input);
		});
	}

	private static void CinematicRestoreEvent(int id, GameObject? target, IEnumerator iterator)
	{
		CinematicRestoration.Queue(iterator, (id == EventRegisterEvents.CinematicSkipped) ? CinematicRestoration.Part.Skipped : CinematicRestoration.Part.End, (CinematicBackend engine) =>
		{
			engine.Event(id, target);
		});
	}

	private static void CinematicRestoreScreen(CinematicPlayer source, IEnumerator iterator)
	{
		CinematicRestoration.QueueScreen(source, iterator);
	}

	private static void CinematicRestorePrompt(UIManager ui, bool animate, Action? done, IEnumerator iterator)
	{
		CinematicRestoration.Queue(iterator, CinematicRestoration.Part.Prompt, (CinematicBackend engine) =>
		{
			engine.Hide(ui, animate, done);
		});
	}

	private static void CinematicRestoreSkip(InputHandler input, SkipPromptMode mode, IEnumerator iterator)
	{
		CinematicRestoration.QueueSkip(iterator, input, mode);
	}

	private static void CinematicRestoreCamera(GameCameras camera, bool active, IEnumerator iterator)
	{
		CinematicRestoration.Queue(iterator, CinematicRestoration.Part.Camera, (CinematicBackend engine) =>
		{
			engine.MainCamera(camera, active);
		});
	}

	private static void CinematicRestoreMaster(AudioMixerSnapshot snapshot, float duration, IEnumerator iterator)
	{
		CinematicRestoration.Queue(iterator, CinematicRestoration.Part.Master, (CinematicBackend engine) =>
		{
			engine.Master(snapshot, duration);
		});
	}

	private static Action CinematicBindTail(Action original, CinematicPlayer source)
	{
		return CinematicRestoration.BindTail(source, original);
	}

	private static void CinematicRunTail(CinematicPlayer source)
	{
		CinematicRestoration.DirectTail(source);
	}

	private static void CinematicRestoreVsync(CinematicPlayer source)
	{
		CinematicRestoration.RestoreVsync(source);
	}

	internal static IEnumerable<CodeInstruction> CinematicDestroyTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		int count = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (instruction.operand is MethodInfo methodInfo && methodInfo.DeclaringType == typeof(CinematicPlayer) && methodInfo.Name == "RestoreVsync")
			{
				yield return new CodeInstruction(instruction)
				{
					opcode = OpCodes.Call,
					operand = Callback("CinematicRestoreVsync")
				};
				count++;
			}
			else
			{
				yield return instruction;
			}
		}
		if (count != 1)
		{
			throw new InvalidOperationException("Native cinematic destruction/vsync contract changed");
		}
	}

	internal static IEnumerable<CodeInstruction> CinematicIteratorTranspiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
	{
		int begin = 0;
		int end = 0;
		int restores = 0;
		int states = 0;
		bool footer = __originalMethod.DeclaringType.Name.StartsWith("<FinishInGameVideo>", StringComparison.Ordinal);
		foreach (CodeInstruction row in instructions)
		{
			string protect = null;
			if (row.operand is MethodInfo methodInfo)
			{
				if (methodInfo.DeclaringType == typeof(GameManager) && methodInfo.Name == "SetState")
				{
					protect = (footer ? "CinematicRestoreState" : "CinematicStartedState");
					states++;
				}
				if (footer)
				{
					if (methodInfo.DeclaringType == typeof(InputHandler) && methodInfo.Name == "StartAcceptingInput")
					{
						protect = "CinematicRestoreInput";
					}
					else if (methodInfo.DeclaringType == typeof(EventRegister) && methodInfo.Name == "SendEvent")
					{
						protect = "CinematicRestoreEvent";
					}
					else if (methodInfo.DeclaringType == typeof(CinematicPlayer) && methodInfo.Name == "RestoreScreen")
					{
						protect = "CinematicRestoreScreen";
					}
					else if (methodInfo.DeclaringType == typeof(UIManager) && methodInfo.Name == "HideCutscenePrompt")
					{
						protect = "CinematicRestorePrompt";
					}
					else if (methodInfo.DeclaringType == typeof(InputHandler) && methodInfo.Name == "SetSkipMode")
					{
						protect = "CinematicRestoreSkip";
					}
					else if (methodInfo.DeclaringType == typeof(GameCameras) && methodInfo.Name == "SetMainCameraActive")
					{
						protect = "CinematicRestoreCamera";
					}
					else if (methodInfo.DeclaringType == typeof(AudioMixerSnapshot) && methodInfo.Name == "TransitionTo")
					{
						protect = "CinematicRestoreMaster";
					}
				}
			}
			if (protect != null)
			{
				CodeInstruction codeInstruction = new CodeInstruction(row)
				{
					opcode = OpCodes.Ldarg_0,
					operand = null
				};
				codeInstruction.blocks.Clear();
				yield return codeInstruction;
				CodeInstruction codeInstruction2 = new CodeInstruction(OpCodes.Call, Callback(protect));
				codeInstruction2.blocks.AddRange(row.blocks);
				yield return codeInstruction2;
				restores++;
				continue;
			}
			bool starts = row.Calls(typeof(GameCameras).GetMethod("OnCinematicBegin"));
			bool flag = row.Calls(typeof(GameCameras).GetMethod("OnCinematicEnd"));
			if (!starts && !flag)
			{
				yield return row;
				continue;
			}
			CodeInstruction codeInstruction3 = new CodeInstruction(row)
			{
				opcode = OpCodes.Ldarg_0,
				operand = null
			};
			codeInstruction3.blocks.Clear();
			yield return codeInstruction3;
			CodeInstruction codeInstruction4 = new CodeInstruction(OpCodes.Call, Callback(starts ? "CinematicBeginIterator" : "CinematicEndIterator"));
			codeInstruction4.blocks.AddRange(row.blocks);
			yield return codeInstruction4;
			if (starts)
			{
				begin++;
			}
			else
			{
				end++;
			}
		}
		string name = __originalMethod.DeclaringType.Name;
		int num = (name.StartsWith("<StartVideo>", StringComparison.Ordinal) ? 2 : ((!name.StartsWith("<FinishInGameVideo>", StringComparison.Ordinal)) ? 1 : 0));
		int num2 = ((!name.StartsWith("<StartVideo>", StringComparison.Ordinal)) ? 1 : 0);
		if (footer && restores != 9)
		{
			throw new InvalidOperationException("Native shared footer calls changed: " + restores);
		}
		if (name.StartsWith("<StartVideo>", StringComparison.Ordinal) && states != 1)
		{
			throw new InvalidOperationException("Native movie state start changed");
		}
		if (begin != num || end != num2)
		{
			throw new InvalidOperationException("Native cinematic emitter edges changed: " + __originalMethod?.ToString() + " " + begin + "/" + end);
		}
	}

	internal static IEnumerable<CodeInstruction> CinematicFinishTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		int count = 0;
		int direct = 0;
		int delayed = 0;
		CodeInstruction previous = null;
		foreach (CodeInstruction row in instructions)
		{
			if (row.operand is MethodInfo methodInfo && methodInfo.DeclaringType == typeof(CinematicPlayer) && methodInfo.Name == "<FinishVideo>g__End|77_0" && row.opcode != OpCodes.Ldftn)
			{
				yield return new CodeInstruction(row)
				{
					opcode = OpCodes.Call,
					operand = Callback("CinematicRunTail")
				};
				direct++;
			}
			else if (row.Calls(typeof(GameCameras).GetMethod("OnCinematicEnd")))
			{
				CodeInstruction codeInstruction = new CodeInstruction(row)
				{
					opcode = OpCodes.Ldarg_0,
					operand = null
				};
				codeInstruction.blocks.Clear();
				yield return codeInstruction;
				CodeInstruction codeInstruction2 = new CodeInstruction(OpCodes.Call, Callback("CinematicEndSource"));
				codeInstruction2.blocks.AddRange(row.blocks);
				yield return codeInstruction2;
				count++;
			}
			else
			{
				yield return row;
				if (row.opcode == OpCodes.Newobj && previous?.opcode == OpCodes.Ldftn && previous.operand is MethodInfo { Name: "<FinishVideo>g__End|77_0" })
				{
					yield return new CodeInstruction(OpCodes.Ldarg_0);
					yield return new CodeInstruction(OpCodes.Call, Callback("CinematicBindTail"));
					delayed++;
				}
			}
			previous = row;
		}
		if (count != 1 || direct != 1 || delayed != 1)
		{
			throw new InvalidOperationException("Native FinishVideo end edges changed.");
		}
	}

	private static bool AttackProducerPrefix(DamageEnemies __instance, out NativeContext.Lease __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound)
		{
			return true;
		}
		PlayerSlot playerSlot = active.Resolve(__instance);
		if (playerSlot == null)
		{
			return !active.RetiredSource(__instance.gameObject);
		}
		__state = active.Context.Enter(playerSlot);
		return true;
	}

	private static int DamageRound(float value, HitInstance hit)
	{
		PartyDamage partyDamage = LocalSession.Active?.Damage;
		if (partyDamage != null && value >= 2.1474836E+09f && partyDamage.TryScaleLarge(value, hit, out var result))
		{
			return result;
		}
		return partyDamage?.Scale(Mathf.RoundToInt(value), hit) ?? Mathf.RoundToInt(value);
	}

	private static bool CombatHitPrefix(HealthManager __instance, HitInstance hitInstance, MethodBase __originalMethod, out CombatHitScope __state)
	{
		PartyDamage.Observation valueOrDefault = (LocalSession.Active?.Damage?.Observe(__instance, hitInstance, __originalMethod.Name)).GetValueOrDefault();
		__state = new CombatHitScope(default, valueOrDefault, allowed: false);
		bool flag = HitPrefix(hitInstance, out var __state2);
		__state = new CombatHitScope(__state2, valueOrDefault, flag);
		return flag;
	}

	private static Exception? CombatHitFinalizer(Exception? __exception, CombatHitScope __state)
	{
		try
		{
			__state.Observation.Complete(__state.Allowed, __exception);
		}
		finally
		{
			__exception = ScopeFinalizer(__exception, __state.Lease);
		}
		return __exception;
	}

	private static int DamageExtra(int value, HitInstance hit)
	{
		return LocalSession.Active?.Damage?.Scale(value, hit) ?? value;
	}

	private static void DamageTickerHit(HealthManager target, int amount, DamageEffectTicker source)
	{
		PartyDamage partyDamage = LocalSession.Active?.Damage;
		PartyDamage.Observation observation = partyDamage?.ObserveEffect(target, amount, source) ?? default(PartyDamage.Observation);
		Exception error = null;
		try
		{
			target.ApplyExtraDamage(partyDamage?.ScaleEffect(amount, source) ?? amount);
		}
		catch (Exception ex)
		{
			error = ex;
			throw;
		}
		finally
		{
			observation.Complete(allowed: true, error);
		}
	}

	private static int DamageFluke(int amount, SpellFluke source)
	{
		return LocalSession.Active?.Damage?.ScaleEffect(amount, source) ?? amount;
	}

	private static CodeInstruction[] DamageCall(CodeInstruction original, OpCode argument, string callback)
	{
		CodeInstruction codeInstruction = new CodeInstruction(original)
		{
			opcode = argument,
			operand = null
		};
		codeInstruction.blocks.Clear();
		CodeInstruction codeInstruction2 = new CodeInstruction(OpCodes.Call, Callback(callback));
		foreach (ExceptionBlock block in original.blocks)
		{
			if (block.blockType == ExceptionBlockType.EndExceptionBlock)
			{
				codeInstruction2.blocks.Add(block);
			}
			else
			{
				codeInstruction.blocks.Add(block);
			}
		}
		return new CodeInstruction[2] { codeInstruction, codeInstruction2 };
	}

	private static IEnumerable<CodeInstruction> DamageFinalTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		List<CodeInstruction> list = instructions.ToList();
		int num = 0;
		MethodInfo method = typeof(Mathf).GetMethod("RoundToInt", new Type[1] { typeof(float) });
		for (int i = 5; i < list.Count; i++)
		{
			if (list[i].Calls(method) && list[i - 1].opcode == OpCodes.Mul && list[i - 2].LoadsField(typeof(HitInstance).GetField("Multiplier")) && list[i - 5].LoadsField(typeof(HitInstance).GetField("DamageDealt")))
			{
				CodeInstruction[] array = DamageCall(list[i], OpCodes.Ldarg_1, "DamageRound");
				list[i] = array[0];
				list.Insert(++i, array[1]);
				num++;
			}
		}
		if (num != 1)
		{
			throw new InvalidOperationException("Native final damage calculation changed: " + num);
		}
		return list;
	}

	private static IEnumerable<CodeInstruction> DamageExtraTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		return DamageFieldRewrite(instructions, typeof(HitInstance).GetField("DamageDealt"), OpCodes.Ldarg_1, "DamageExtra");
	}

	private static IEnumerable<CodeInstruction> DamageFlukeTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		return DamageFieldRewrite(instructions, FieldAccess.Field(typeof(SpellFluke), "damage"), OpCodes.Ldarg_0, "DamageFluke");
	}

	private static IEnumerable<CodeInstruction> DamageFieldRewrite(IEnumerable<CodeInstruction> instructions, FieldInfo field, OpCode argument, string callback)
	{
		List<CodeInstruction> list = new List<CodeInstruction>();
		int num = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (!instruction.LoadsField(field))
			{
				list.Add(instruction);
				continue;
			}
			CodeInstruction codeInstruction = new CodeInstruction(instruction);
			codeInstruction.blocks.Clear();
			CodeInstruction codeInstruction2 = new CodeInstruction(OpCodes.Call, Callback(callback));
			foreach (ExceptionBlock block in instruction.blocks)
			{
				if (block.blockType == ExceptionBlockType.EndExceptionBlock)
				{
					codeInstruction2.blocks.Add(block);
				}
				else
				{
					codeInstruction.blocks.Add(block);
				}
			}
			list.Add(codeInstruction);
			list.Add(new CodeInstruction(argument));
			list.Add(codeInstruction2);
			num++;
		}
		if (num != 1)
		{
			throw new InvalidOperationException("Native damage operand changed: " + field?.ToString() + " sites=" + num);
		}
		return list;
	}

	private static IEnumerable<CodeInstruction> DamageTickerTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		MethodInfo method = typeof(HealthManager).GetMethod("ApplyExtraDamage", new Type[1] { typeof(int) });
		List<CodeInstruction> list = new List<CodeInstruction>();
		int num = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (!instruction.Calls(method))
			{
				list.Add(instruction);
				continue;
			}
			list.AddRange(DamageCall(instruction, OpCodes.Ldarg_0, "DamageTickerHit"));
			num++;
		}
		if (num != 1)
		{
			throw new InvalidOperationException("Native damage ticker changed: " + num);
		}
		return list;
	}

	private static void SetBounceCooldown(DamageHero damager, float seconds, Component bounce)
	{
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = ((!(bounce is HeroDownAttack)) ? active?.Context.Current : active?.Resolve(bounce));
		if (active == null || playerSlot == null || active.Count < 2 || !active.IsCurrent(playerSlot))
		{
			damager.SetCooldown(seconds);
			return;
		}
		BounceCooldowns.GetValue(damager, (DamageHero _) => new ActorDamageCooldown()).Set(playerSlot.Handle, Time.timeAsDouble + (double)seconds);
	}

	private static bool CanContactDamage(DamageHero damager, HeroBox body)
	{
		bool canCauseDamage = damager.CanCauseDamage;
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = active?.Resolve(body);
		bool flag = playerSlot != null && BounceCooldowns.TryGetValue(damager, out ActorDamageCooldown value) && value.Blocks(playerSlot.Handle, Time.timeAsDouble);
		if ((!canCauseDamage | flag) && playerSlot != null && active != null && active.Trace?.Enabled == true)
		{
			string text = (canCauseDamage ? "personal bounce cooldown" : "native damager cooldown");
			active.Trace.RecordLimited("incoming", playerSlot.Index + 1, text + "/" + damager.GetInstanceID(), text + " source=" + SourceName(damager.gameObject) + " hazard=" + damager.hazardType);
		}
		if (canCauseDamage)
		{
			return !flag;
		}
		return false;
	}

	private static IEnumerable<CodeInstruction> BounceCooldownTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		return ReplaceDamageCooldownCall(instructions, typeof(DamageHero).GetMethod("SetCooldown"), "SetBounceCooldown");
	}

	private static IEnumerable<CodeInstruction> ContactCooldownTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		return ReplaceDamageCooldownCall(instructions, typeof(DamageHero).GetProperty("CanCauseDamage").GetMethod, "CanContactDamage");
	}

	private static IEnumerable<CodeInstruction> ReplaceDamageCooldownCall(IEnumerable<CodeInstruction> instructions, MethodInfo native, string replacement)
	{
		int count = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (!instruction.Calls(native))
			{
				yield return instruction;
				continue;
			}
			count++;
			CodeInstruction codeInstruction = new CodeInstruction(instruction)
			{
				opcode = OpCodes.Ldarg_0,
				operand = null
			};
			CodeInstruction call = new CodeInstruction(OpCodes.Call, Callback(replacement));
			codeInstruction.blocks.Clear();
			foreach (ExceptionBlock block in instruction.blocks)
			{
				if (block.blockType == ExceptionBlockType.EndExceptionBlock)
				{
					call.blocks.Add(block);
				}
				else
				{
					codeInstruction.blocks.Add(block);
				}
			}
			yield return codeInstruction;
			yield return call;
		}
		if (count != 1)
		{
			throw new InvalidOperationException("Native damage cooldown call changed: " + replacement);
		}
	}

	private static void DamageTagAddPrefix(TagDamageTaker __instance, DamageTag damageTag, out PartyDamage.TagAddition? __state)
	{
		__state = LocalSession.Active?.Damage?.ObserveTag(__instance, damageTag);
	}

	private static void DamageTagAddPostfix(PartyDamage.TagAddition? __state)
	{
		__state?.Complete();
	}

	private static Exception? DamageTagAddFinalizer(Exception? __exception, PartyDamage.TagAddition? __state)
	{
		__state?.Dispose();
		return __exception;
	}

	private static void DamageAddHitTag(TagDamageTaker target, DamageTag tag, int amount, HitInstance hit)
	{
		PartyDamage partyDamage = LocalSession.Active?.Damage;
		if (partyDamage == null)
		{
			target.AddDamageTagToStack(tag, amount);
		}
		else
		{
			partyDamage.AddTag(target, tag, amount, hit);
		}
	}

	private static void DamageAddImbuedTag(HealthManager target, DamageTag tag, int amount, HitInstance hit, DamageEnemies source)
	{
		PartyDamage partyDamage = LocalSession.Active?.Damage;
		if (partyDamage == null)
		{
			target.AddDamageTagToStack(tag, amount);
		}
		else
		{
			partyDamage.AddTag(target, tag, amount, hit, source);
		}
	}

	private static void DamageAddContactTag(TagDamageTaker target, DamageTag tag, int amount, TagDamager source)
	{
		PartyDamage partyDamage = LocalSession.Active?.Damage;
		if (partyDamage == null)
		{
			target.AddDamageTagToStack(tag, amount);
		}
		else
		{
			partyDamage.AddTag(target, tag, amount, default, source);
		}
	}

	private static bool DamageTagCall(ITagDamageTakerOwner target, DamageTag.DamageTagInstance value, DamageTag tag)
	{
		using (LocalSession.Active?.Damage?.EnterTag(target, tag))
		{
			return target.ApplyTagDamage(value);
		}
	}

	private static void DamageTaggedExtra(HealthManager target, HitInstance hit)
	{
		target.ApplyExtraDamage(LocalSession.Active?.Damage?.QualifyTag(target, hit) ?? hit);
	}

	private static IEnumerable<CodeInstruction> DamageNormalTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		return DamageTagCalls(DamageFinalTranspiler(instructions), typeof(TagDamageTaker).GetMethod("AddDamageTagToStack"), "DamageAddHitTag", 2, OpCodes.Ldarg_1);
	}

	private static IEnumerable<CodeInstruction> DamageImbueTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		return DamageTagCalls(instructions, typeof(HealthManager).GetMethod("AddDamageTagToStack"), "DamageAddImbuedTag", 1, OpCodes.Ldarg_2, OpCodes.Ldarg_0);
	}

	private static IEnumerable<CodeInstruction> DamageContactTagTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		return DamageTagCalls(instructions, typeof(TagDamageTaker).GetMethod("AddDamageTagToStack"), "DamageAddContactTag", 1, OpCodes.Ldarg_0);
	}

	private static IEnumerable<CodeInstruction> DamageTagTickTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		return DamageTagCalls(instructions, typeof(ITagDamageTakerOwner).GetMethod("ApplyTagDamage"), "DamageTagCall", 1, OpCodes.Ldarg_0);
	}

	private static IEnumerable<CodeInstruction> DamageTagTerminalTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		MethodInfo method = typeof(HealthManager).GetMethod("ApplyExtraDamage", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[1] { typeof(HitInstance) }, null);
		List<CodeInstruction> list = new List<CodeInstruction>();
		int num = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (instruction.Calls(method))
			{
				list.Add(new CodeInstruction(instruction)
				{
					opcode = OpCodes.Call,
					operand = Callback("DamageTaggedExtra")
				});
				num++;
			}
			else
			{
				list.Add(instruction);
			}
		}
		if (num != 1)
		{
			throw new InvalidOperationException("Native tag terminal changed: " + num);
		}
		return list;
	}

	private static IEnumerable<CodeInstruction> DamageTagCalls(IEnumerable<CodeInstruction> instructions, MethodInfo target, string callback, int expected, params OpCode[] arguments)
	{
		List<CodeInstruction> list = new List<CodeInstruction>();
		int num = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (!instruction.Calls(target))
			{
				list.Add(instruction);
				continue;
			}
			CodeInstruction codeInstruction = new CodeInstruction(instruction)
			{
				opcode = arguments[0],
				operand = null
			};
			codeInstruction.blocks.Clear();
			CodeInstruction codeInstruction2 = new CodeInstruction(OpCodes.Call, Callback(callback));
			foreach (ExceptionBlock block in instruction.blocks)
			{
				if (block.blockType == ExceptionBlockType.EndExceptionBlock)
				{
					codeInstruction2.blocks.Add(block);
				}
				else
				{
					codeInstruction.blocks.Add(block);
				}
			}
			list.Add(codeInstruction);
			for (int i = 1; i < arguments.Length; i++)
			{
				list.Add(new CodeInstruction(arguments[i]));
			}
			list.Add(codeInstruction2);
			num++;
		}
		if (num != expected)
		{
			throw new InvalidOperationException("Native tag producer changed: " + target?.ToString() + " sites=" + num);
		}
		return list;
	}

	private static void DialogueClosePostfix(DialogueBox __instance, MethodBase __originalMethod, ref IEnumerator __result)
	{
		if (__result != null)
		{
			LocalSession active = LocalSession.Active;
			if (active != null && active.Bound)
			{
				__result = ((__originalMethod.Name == "CloseAndEnd") ? active.InteractionRouting.CloseRoutines.Wrap(__instance, __result) : active.InteractionRouting.CloseRoutines.Child(__instance, __result));
			}
			if (!(__result is OwnedRoutine))
			{
				RoutinePostfix(ref __result);
			}
		}
	}

	private static void DialogueNpcPrefix(RunDialogueBase __instance, object[] __args, out NativeContext.Lease __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active != null && active.Bound && __args.Length == 1 && __args[0] is PlayMakerNPC playMakerNPC && active.InteractionRouting.LinkDialogue(__instance.Fsm, playMakerNPC))
		{
			__state = active.Context.Enter(active.InteractionRouting.For(playMakerNPC));
		}
	}

	private static void DialogueTempPostfix(object[] __args, PlayMakerNPC __result)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && active.Bound && __args.Length == 1 && __args[0] is PlayMakerFSM playMakerFSM && (object)__result != null)
		{
			active.InteractionRouting.LinkDialogue(playMakerFSM.Fsm, __result);
		}
	}

	private static void InteractionDialoguePrefix(object[] __args, out NativeContext.Lease __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active != null && active.Bound && __args.Length >= 2 && __args[1] is NPCControlBase source)
		{
			PlayerSlot playerSlot = active.InteractionRouting.BindDialogue(source);
			if (playerSlot != null)
			{
				__state = active.Context.Enter(playerSlot);
			}
		}
	}

	private static bool DialogueInputPrefix(DialogueBox __instance, MethodBase __originalMethod, out NativeContext.Lease __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = active?.InteractionRouting.For(__instance);
		if (playerSlot == null && active != null && active.InteractionRouting.HasBinding(__instance))
		{
			return false;
		}
		if (playerSlot != null)
		{
			if (active != null && active.MenuInput?.Allows(playerSlot) == false)
			{
				return false;
			}
			__state = active.Context.Enter(playerSlot);
			return true;
		}
		return ScopePrefix(__instance, __originalMethod, out __state);
	}

	private static bool HeroActionPrefix(HeroControllerMethods __instance, out HeroActionScope __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound)
		{
			return true;
		}
		Fsm fsm = __instance.Fsm;
		bool flag = SceneHeroBindings.Discover(active, fsm);
		bool flag2 = ActorFsmOwnership.TryOwner(active, fsm, out PlayerSlot player);
		if (flag2 && player == null)
		{
			return false;
		}
		PlayerSlot playerSlot = active.InteractionRouting.For(fsm);
		if (player == null && playerSlot == null && fsm != null && active.InteractionRouting.HasBinding(fsm))
		{
			return false;
		}
		PlayerSlot playerSlot2 = ((fsm == null) ? null : (active.FleaGames?.ScopeOwner(fsm) ?? active.Benches?.BenchOwner(fsm) ?? active.Transports?.Menus.Departure.Owner(fsm)));
		if (!flag2 && playerSlot2 == null && NativeControlOwners.TryOwner(active, fsm, out PlayerSlot player2) && player2 == null)
		{
			return false;
		}
		PlayerSlot playerSlot3 = player ?? playerSlot2 ?? active.Resolve(fsm) ?? playerSlot;
		if (!active.NativeStateCurrent && (playerSlot3 == null || !active.NativeIdentityCurrent))
		{
			return playerSlot3 == null;
		}
		PlayerSlot playerSlot4 = playerSlot3 ?? ((flag && active.Context.IsTargetSelection) ? active.Primary : active.Context.Current) ?? active.Primary;
		NativeContext.Lease lease = active.Context.Enter(playerSlot4, playerSlot3 == null && !flag && active.Context.IsTargetSelection);
		__state = new HeroActionScope(__instance, lease);
		try
		{
			ActionHero.Set(__instance, playerSlot4.Hero);
			ActionHasHero.Set(__instance, value: true);
		}
		catch
		{
			__state.Dispose();
			__state = default;
			throw;
		}
		return true;
	}

	private static Exception? HeroActionFinalizer(Exception? __exception, HeroActionScope __state)
	{
		try
		{
			return ScopeFinalizer(__exception, default);
		}
		finally
		{
			__state.Dispose();
		}
	}

	private static void InteractionRelease(HeroController hero)
	{
		if (!WeakEventRecovery.Repairing)
		{
			LocalSession active = LocalSession.Active;
			if (active == null || !active.Bound || active.InteractionRouting.CanReleaseBlocker(hero, InteractManager.BlockingInteractable))
			{
				InteractManager.BlockingInteractable = null;
			}
		}
	}

	private static InteractableBase? MovementQueueBlocker(HeroController hero)
	{
		InteractableBase blockingInteractable = InteractManager.BlockingInteractable;
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound || !active.InteractionRouting.ForeignQueueBlocker(hero, blockingInteractable))
		{
			return blockingInteractable;
		}
		return null;
	}

	internal static IEnumerable<CodeInstruction> InteractionQueueTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		MethodInfo getter = typeof(InteractManager).GetProperty("BlockingInteractable").GetMethod;
		List<CodeInstruction> list = new List<CodeInstruction>(instructions);
		int num = list.FindIndex((CodeInstruction row) => row.Calls(getter));
		if (num < 0 || list.FindLastIndex((CodeInstruction row) => row.Calls(getter)) != num)
		{
			throw new NotSupportedException("Changed native movement-queue interaction check.");
		}
		CodeInstruction codeInstruction = new CodeInstruction(list[num])
		{
			opcode = OpCodes.Ldarg_0,
			operand = null
		};
		codeInstruction.blocks.RemoveAll((ExceptionBlock block) => block.blockType == ExceptionBlockType.EndExceptionBlock);
		CodeInstruction codeInstruction2 = new CodeInstruction(OpCodes.Call, Callback("MovementQueueBlocker"));
		codeInstruction2.blocks.AddRange(list[num].blocks.FindAll((ExceptionBlock block) => block.blockType == ExceptionBlockType.EndExceptionBlock));
		list[num] = codeInstruction;
		list.Insert(num + 1, codeInstruction2);
		return list;
	}

	internal static IEnumerable<CodeInstruction> InteractionRegainTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		List<CodeInstruction> list = new List<CodeInstruction>(instructions);
		MethodInfo setMethod = typeof(InteractManager).GetProperty("BlockingInteractable").SetMethod;
		int num = 0;
		for (int i = 1; i < list.Count; i++)
		{
			if (list[i].Calls(setMethod))
			{
				if (list[i - 1].opcode != OpCodes.Ldnull)
				{
					throw new InvalidOperationException("RegainControl interaction-release argument changed.");
				}
				list[i - 1] = new CodeInstruction(list[i - 1])
				{
					opcode = OpCodes.Ldarg_0
				};
				list[i] = new CodeInstruction(list[i])
				{
					opcode = OpCodes.Call,
					operand = Callback("InteractionRelease")
				};
				num++;
			}
		}
		if (num != 1)
		{
			throw new InvalidOperationException("RegainControl interaction-release contract changed: " + num);
		}
		return list;
	}

	private void InstallDoorInspections()
	{
		Patch(typeof(InspectDoor).GetMethod("Interact"), "ScopePrefix", null, "ScopeFinalizer", "InspectDoorTranspiler");
		Patch(typeof(InspectDoor).GetMethod("<Interact>b__5_0", BindingFlags.Instance | BindingFlags.NonPublic), "ScopePrefix", null, "ScopeFinalizer", "InspectDoorTranspiler");
	}

	private static void InspectDoorDisable(InteractableBase source)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && source is InspectDoor source2)
		{
			active.Transitions.DisableInspection(source2);
		}
		else
		{
			NativeInspectDisable(source);
		}
	}

	private static void InspectDoorTarget(InteractableBase target, InspectDoor source)
	{
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			target.Interact();
		}
		else
		{
			active.Transitions.InspectedDoor(source, target);
		}
	}

	internal static IEnumerable<CodeInstruction> InspectDoorTranspiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
	{
		List<CodeInstruction> list = new List<CodeInstruction>();
		int num = 0;
		int num2 = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			CodeInstruction codeInstruction = new CodeInstruction(instruction);
			if (codeInstruction.operand is MethodInfo methodInfo && methodInfo.DeclaringType == typeof(InteractableBase) && methodInfo.Name == "DisableInteraction")
			{
				codeInstruction.opcode = OpCodes.Call;
				codeInstruction.operand = Callback("InspectDoorDisable");
				num++;
				list.Add(codeInstruction);
			}
			else if (codeInstruction.operand is MethodInfo methodInfo2 && methodInfo2.DeclaringType == typeof(InteractableBase) && methodInfo2.Name == "Interact")
			{
				CodeInstruction codeInstruction2 = new CodeInstruction(codeInstruction)
				{
					opcode = OpCodes.Ldarg_0,
					operand = null
				};
				codeInstruction2.blocks.Clear();
				codeInstruction.opcode = OpCodes.Call;
				codeInstruction.operand = Callback("InspectDoorTarget");
				((IList)typeof(CodeInstruction).GetField("labels").GetValue(codeInstruction)).Clear();
				foreach (ExceptionBlock block in instruction.blocks)
				{
					if (block.blockType != ExceptionBlockType.EndExceptionBlock)
					{
						codeInstruction2.blocks.Add(block);
					}
				}
				codeInstruction.blocks.RemoveAll((ExceptionBlock b) => b.blockType != ExceptionBlockType.EndExceptionBlock);
				list.Add(codeInstruction2);
				list.Add(codeInstruction);
				num2++;
			}
			else
			{
				list.Add(codeInstruction);
			}
		}
		if (num2 != 1 || num != ((__originalMethod.Name == "Interact") ? 1 : 0))
		{
			throw new InvalidOperationException("Changed InspectDoor native handoff: " + __originalMethod?.ToString() + " take=" + num + " handoff=" + num2);
		}
		return list;
	}

	private static bool WeakHeroLoopPrefix(HeroController __instance, MethodBase __originalMethod, out WeakHeroLoopScope __state)
	{
		__state = default;
		if (!ScopePrefix(__instance, __originalMethod, out var __state2))
		{
			return false;
		}
		try
		{
			LocalSession active = LocalSession.Active;
			__state = new WeakHeroLoopScope(__state2, (active != null && active.Bound) ? SharedWeakness.BodyView(active, __instance) : default(SharedWeakness.NativeView));
			return true;
		}
		catch
		{
			__state2.Dispose();
			throw;
		}
	}

	private static Exception? WeakHeroLoopFinalizer(Exception? __exception, WeakHeroLoopScope __state)
	{
		try
		{
			__state.View.Dispose();
		}
		catch (Exception ex)
		{
			__exception = ((__exception == null) ? ex : RoutineErrors.Join("Native hero loop and weak view cleanup failed.", __exception, ex));
		}
		return ScopeFinalizer(__exception, __state.Context);
	}

	private static bool EffectStatePrefix(FsmState __instance, MethodBase __originalMethod, out EffectScope __state)
	{
		__state = default;
		if (__originalMethod.Name == "OnExit")
		{
			AnimationCallbacks.RetireState(__instance);
		}
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound)
		{
			if (__originalMethod.Name == "OnExit")
			{
				TravelMenuStateExitPrefix(__instance);
			}
			return true;
		}
		Fsm fsm = __instance.Fsm;
		if (fsm == null)
		{
			if (__originalMethod.Name == "OnExit")
			{
				TravelMenuStateExitPrefix(__instance);
			}
			return true;
		}
		if (!ScopePrefix(fsm, __originalMethod, out var __state2))
		{
			return false;
		}
		__state = new EffectScope(__state2, __instance, null, __originalMethod.Name);
		try
		{
			if (__originalMethod.Name == "OnEnter")
			{
				SharedWeakness.StateEntered(active, __instance);
			}
			if (__originalMethod.Name == "OnExit")
			{
				TravelMenuStateExitPrefix(__instance);
			}
		}
		catch
		{
			__state.Dispose();
			__state = default;
			throw;
		}
		return true;
	}

	private static bool EffectActionPrefix(FsmStateAction __instance, MethodBase __originalMethod, out EffectScope __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound)
		{
			return true;
		}
		Fsm fsm = __instance.Fsm;
		if (fsm == null)
		{
			return true;
		}
		bool flag;
		switch (__instance.GetType().Name)
		{
		case "ListenForMenuActions":
		case "ListenForMenuActionsV2":
		case "ListenForMenuActionsContinuous":
		case "ListenForMenuButton":
		case "ListenForMenuCancel":
		case "ListenForMenuSubmit":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (flag && !MenuWindows.Allows(active, fsm))
		{
			return false;
		}
		if (!ScopePrefix(fsm, __originalMethod, out var __state2))
		{
			return false;
		}
		__state = new EffectScope(__state2, null, __instance, __originalMethod.Name);
		return true;
	}

	private static Exception? EffectFinalizer(Exception? __exception, EffectScope __state)
	{
		try
		{
			if (__exception != null)
			{
				try
				{
					WeakWalkGraph.ReportFailure(LocalSession.Active, FsmOrigins.ExecutingMachine, __exception);
				}
				catch
				{
				}
				try
				{
					SharedWeakness.Failed(LocalSession.Active, FsmOrigins.Action?.Fsm ?? FsmOrigins.State?.Fsm);
				}
				catch (Exception cleanup)
				{
					__exception = RoutineErrors.Join("Native effect and shared event cleanup failed.", __exception, cleanup);
				}
			}
			return ScopeFinalizer(__exception, default);
		}
		finally
		{
			__state.Dispose();
		}
	}

	private static void SubFsmAssign(Fsm child, Fsm host)
	{
		NativeFsmHost.Set(child, host);
		LocalSession active = LocalSession.Active;
		if (active != null)
		{
			ActorFsmOwnership.Inherit(active, child, host);
		}
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static Fsm CreateOwnedSubFsm(Fsm parent, FsmTemplateControl template)
	{
		return parent.CreateSubFsm(template);
	}

	private static IEnumerable<CodeInstruction> SubFsmCreationTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		return SubFsmCallRewrite(instructions, typeof(Fsm).GetProperty("Host").SetMethod, "SubFsmAssign");
	}

	private static IEnumerable<CodeInstruction> SubFsmCallerTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		return SubFsmCallRewrite(instructions, typeof(Fsm).GetMethod("CreateSubFsm"), "CreateOwnedSubFsm");
	}

	private static IEnumerable<CodeInstruction> SubFsmCallRewrite(IEnumerable<CodeInstruction> instructions, MethodInfo target, string replacement)
	{
		List<CodeInstruction> list = new List<CodeInstruction>();
		int num = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (instruction.Calls(target))
			{
				list.Add(new CodeInstruction(instruction)
				{
					opcode = OpCodes.Call,
					operand = Callback(replacement)
				});
				num++;
			}
			else
			{
				list.Add(instruction);
			}
		}
		if (num != 1)
		{
			throw new InvalidOperationException("Delegated effect creation changed: " + target?.ToString() + " sites=" + num);
		}
		return list;
	}

	private static void SubFsmBoundPostfix(Fsm __instance, Fsm value)
	{
		LocalSession active = LocalSession.Active;
		if (active != null)
		{
			ActorFsmOwnership.Inherit(active, __instance, value);
		}
	}

	private static void SceneHeroOutput(FsmGameObject variable, GameObject value, GetHero action)
	{
		variable.Value = value;
		LocalSession active = LocalSession.Active;
		if (active != null)
		{
			SceneHeroBindings.CaptureOutput(active, action.Fsm, value);
		}
	}

	private static IEnumerable<CodeInstruction> SceneHeroOutputTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		MethodInfo setMethod = typeof(FsmGameObject).GetProperty("Value").SetMethod;
		List<CodeInstruction> list = new List<CodeInstruction>();
		int num = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (instruction.Calls(setMethod))
			{
				CodeInstruction codeInstruction = new CodeInstruction(instruction)
				{
					opcode = OpCodes.Ldarg_0,
					operand = null
				};
				codeInstruction.blocks.Clear();
				CodeInstruction codeInstruction2 = new CodeInstruction(OpCodes.Call, Callback("SceneHeroOutput"));
				foreach (ExceptionBlock block in instruction.blocks)
				{
					if (block.blockType == ExceptionBlockType.EndExceptionBlock)
					{
						codeInstruction2.blocks.Add(block);
					}
					else
					{
						codeInstruction.blocks.Add(block);
					}
				}
				list.Add(codeInstruction);
				list.Add(codeInstruction2);
				num++;
			}
			else
			{
				list.Add(instruction);
			}
		}
		if (num != 1)
		{
			throw new InvalidOperationException("Native GetHero output changed: " + num);
		}
		return list;
	}

	private static void WeakSignalPrefix(SendEventToRegister __instance, out Action? __state)
	{
		LocalSession active = LocalSession.Active;
		__state = ((active != null && active.Bound) ? WeakEventRecovery.BeforeSignal(active, __instance) : null);
	}

	private static void WeakSignalPostfix(Action? __state)
	{
		__state?.Invoke();
	}

	private static bool WeakAnimationStopPrefix(HeroController __instance, MethodBase __originalMethod, out WeakAnimationStop __state)
	{
		__state = default;
		if (!ScopePrefix(__instance, __originalMethod, out var __state2))
		{
			return false;
		}
		try
		{
			LocalSession active = LocalSession.Active;
			__state = new WeakAnimationStop(__state2, (active != null && active.Bound) ? WeakEventRecovery.BeforeAnimationStop(active, __instance, FsmOrigins.ExecutingMachine) : null);
			return true;
		}
		catch
		{
			__state2.Dispose();
			throw;
		}
	}

	private static void WeakAnimationStopPostfix(WeakAnimationStop __state)
	{
		__state.Confirm?.Invoke();
	}

	private static Exception? WeakAnimationStopFinalizer(Exception? __exception, WeakAnimationStop __state)
	{
		return ScopeFinalizer(__exception, __state.Scope);
	}

	private static void ControlTracePostfix(HeroController __instance, MethodBase __originalMethod)
	{
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound)
		{
			return;
		}
		string name = __originalMethod.Name;
		Fsm executingMachine = FsmOrigins.ExecutingMachine;
		bool flag = name == "RegainControl" && !__instance.controlReqlinquished;
		PlayerSlot current = active.Context.Current;
		if (current != null && (object)current.Hero == __instance && active.IsCurrent(current) && !active.Context.IsTargetSelection)
		{
			NativeLocomotion.Observe(current, executingMachine, name);
			active.FleaGames?.TrackNativeControl(executingMachine, current, name);
			if (name == "RelinquishControl")
			{
				active.Transports?.Menus.Departure.ObserveFade(current, FsmOrigins.ExecutingAction);
			}
			if (flag)
			{
				active.FleaGames?.CompleteNativeRelease(executingMachine, current);
			}
		}
		active.Trace?.ControlBoundary(active, __instance, name, "after");
		if (name.StartsWith("RelinquishControl", StringComparison.Ordinal))
		{
			SharedWeakness.ConfirmControl(active, __instance, executingMachine);
		}
		if (flag)
		{
			SharedWeakness.Boundary(active, __instance, name, executingMachine);
		}
		WeakEventRecovery.AfterControl(active, __instance, name, FsmOrigins.ExecutingAction);
		DialogueHandoff.Observe(active, __instance, name, FsmOrigins.ExecutingAction);
	}

	private void InstallFleaGames()
	{
		Named(typeof(Fsm), "SwitchState", "FleaStatePrefix");
		string[] array = new string[2] { "TriggerEnter2D", "TriggerStay2D" };
		foreach (string name in array)
		{
			Patch(typeof(Trigger2dEventV2).GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), null, null, null, "FleaContactTranspiler");
		}
	}

	private static bool FleaStatePrefix(Fsm __instance, FsmState __0)
	{
		LocalSession localSession = NativeSession();
		if (localSession?.FleaGames == null || __0 == null)
		{
			return true;
		}
		try
		{
			if (localSession.FleaGames.BeforeState(__instance, __0))
			{
				return true;
			}
			ConsumeDeferredFleaState(__instance, __0);
			return false;
		}
		catch (Exception ex)
		{
			localSession.FleaGames.Recover("native state adaptation interrupted: " + ex.GetBaseException().Message);
			return true;
		}
	}

	internal static void ConsumeDeferredFleaState(Fsm fsm, FsmState state)
	{
		if (QueuedFleaState.Get(fsm) == state)
		{
			QueuedFleaState.Set(fsm, null);
		}
	}

	private static void FleaContactEvent(Fsm fsm, FsmEvent signal, Collider2D collider)
	{
		LocalSession localSession = NativeSession();
		string name = fsm.Name;
		bool flag = ((name == "Bonk Hero" || name == "Fake Surface Water") ? true : false);
		if (flag && localSession != null && localSession.FleaGames?.Active == true)
		{
			PlayerSlot p = localSession.Resolve(collider);
			if (!localSession.FleaGames.RegisterContact(fsm, p))
			{
				return;
			}
		}
		fsm.Event(signal);
	}

	private static IEnumerable<CodeInstruction> FleaContactTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		MethodInfo method = typeof(Fsm).GetMethod("Event", new Type[1] { typeof(FsmEvent) });
		List<CodeInstruction> list = new List<CodeInstruction>();
		int num = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (!instruction.Calls(method))
			{
				list.Add(instruction);
				continue;
			}
			CodeInstruction codeInstruction = new CodeInstruction(instruction)
			{
				opcode = OpCodes.Ldarg_1,
				operand = null
			};
			codeInstruction.blocks.Clear();
			CodeInstruction codeInstruction2 = new CodeInstruction(OpCodes.Call, Callback("FleaContactEvent"));
			foreach (ExceptionBlock block in instruction.blocks)
			{
				if (block.blockType == ExceptionBlockType.EndExceptionBlock)
				{
					codeInstruction2.blocks.Add(block);
				}
				else
				{
					codeInstruction.blocks.Add(block);
				}
			}
			list.Add(codeInstruction);
			list.Add(codeInstruction2);
			num++;
		}
		if (num != 1)
		{
			throw new InvalidOperationException("Native festival collision event changed: " + num);
		}
		return list;
	}

	private void InstallFrostRoutes()
	{
		MethodInfo method = typeof(HeroController).GetMethod("GetTotalFrostSpeed", BindingFlags.Instance | BindingFlags.NonPublic);
		Patch(method, null, null, null, "FrostExposureTranspiler");
		Named(typeof(FrostRegion), "OnInsideStateChanged", "FrostAggregatePrefix");
		string[] array = new string[2] { "OnEnable", "OnDisable" };
		foreach (string name in array)
		{
			Named(typeof(FrostEffectFader), name, "ScopePrefix", null, "ScopeFinalizer");
		}
		Named(typeof(HeroSlabCapture), "ApplyCaptured", "PrimaryPrefix", null, "ScopeFinalizer");
	}

	private static bool FrostInsideForHero(TrackTriggerObjects tracker, HeroController hero)
	{
		if (tracker is FrostRegion region)
		{
			LocalSession localSession = NativeSession();
			if (localSession != null && localSession.Resolve(hero) != null)
			{
				return PartyFrost.Contains(region, hero.gameObject);
			}
		}
		return tracker.IsInside;
	}

	private static IEnumerable<CodeInstruction> FrostExposureTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		MethodInfo getMethod = typeof(TrackTriggerObjects).GetProperty("IsInside").GetMethod;
		List<CodeInstruction> list = new List<CodeInstruction>();
		int num = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (!instruction.Calls(getMethod))
			{
				list.Add(instruction);
				continue;
			}
			CodeInstruction codeInstruction = new CodeInstruction(instruction)
			{
				opcode = OpCodes.Ldarg_0,
				operand = null
			};
			codeInstruction.blocks.Clear();
			CodeInstruction codeInstruction2 = new CodeInstruction(OpCodes.Call, Callback("FrostInsideForHero"));
			foreach (ExceptionBlock block in instruction.blocks)
			{
				if (block.blockType == ExceptionBlockType.EndExceptionBlock)
				{
					codeInstruction2.blocks.Add(block);
				}
				else
				{
					codeInstruction.blocks.Add(block);
				}
			}
			list.Add(codeInstruction);
			list.Add(codeInstruction2);
			num++;
		}
		if (num != 1)
		{
			throw new InvalidOperationException("Native frost-region exposure changed: " + num);
		}
		return list;
	}

	private static bool FrostAggregatePrefix()
	{
		return NativeSession() == null;
	}

	private static bool FrostTickPrefix(HeroController __instance, MethodBase __originalMethod, out NativeContext.Lease __state)
	{
		if (!ScopePrefix(__instance, __originalMethod, out __state))
		{
			return false;
		}
		try
		{
			LocalSession localSession = NativeSession();
			PlayerSlot playerSlot = localSession?.Resolve(__instance);
			if (playerSlot != null)
			{
				localSession.Frost?.Sample(playerSlot);
			}
			return true;
		}
		catch
		{
			__state.Dispose();
			__state = default;
			throw;
		}
	}

	private static void DamageWindowPostfix(HeroController __instance, MethodBase __originalMethod, ref IEnumerator __result)
	{
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound)
		{
			return;
		}
		PlayerSlot playerSlot = active.Resolve(__instance);
		if (playerSlot != null && !active.Context.IsTargetSelection && __result != null)
		{
			HitWindows value = HitWindowOwners.GetValue(playerSlot, (PlayerSlot _) => new HitWindows());
			HitWindow hitWindow = new HitWindow(active, playerSlot, __result);
			if (__originalMethod.Name == "StartRecoil")
			{
				value.Recoil = hitWindow;
			}
			else
			{
				value.Invulnerability = hitWindow;
			}
			__result = new OwnedRoutine(active, playerSlot, hitWindow);
		}
	}

	internal static void ClearInterruptedHits(LocalSession s, PlayerSlot p)
	{
		if (!HitWindowOwners.TryGetValue(p, out HitWindows value))
		{
			return;
		}
		HitWindow? invulnerability = value.Invulnerability;
		if (invulnerability == null || !invulnerability.Interrupted)
		{
			HitWindow? recoil = value.Recoil;
			if (recoil == null || !recoil.Interrupted)
			{
				return;
			}
		}
		if (!s.GameplayAllowed || !p.Alive || !p.Connected || p.Suspended || p.WaitingForExit || s.Transitions.Pending)
		{
			return;
		}
		PartyRoomArrival arrival = s.Arrival;
		if ((arrival != null && arrival.Holds(p)) || s.Sequences.Cinematic || s.Transports.Has(p) || s.Rescue.IsGhost(p))
		{
			return;
		}
		HeroController hero = p.Hero;
		HeroControllerStates cState = hero.cState;
		if (cState.transitioning || cState.hazardDeath || cState.hazardRespawning || cState.isInCutsceneMovement || p.Data.atBench)
		{
			return;
		}
		using (s.Context.Enter(p))
		{
			HitWindow invulnerability2 = value.Invulnerability;
			if (invulnerability2 != null && invulnerability2.Interrupted)
			{
				value.Invulnerability = null;
				if (invulnerability2.Actor.Current)
				{
					HazardInvulnerability.Set(hero, null);
					cState.invulnerable = false;
					InvulnerablePulse invulnerablePulse = DamagePulse.Get(hero);
					if ((bool)invulnerablePulse)
					{
						invulnerablePulse.StopInvulnerablePulse();
					}
					s.ReportFlow("hit", "cleared cancelled native invulnerability", p.Index + 1);
				}
			}
			HitWindow recoil2 = value.Recoil;
			if (recoil2 != null && recoil2.Interrupted)
			{
				value.Recoil = null;
				if (recoil2.Actor.Current)
				{
					DamageRecoil.Set(hero, null);
					DamageRecoilTimer.Set(hero, 0f);
					cState.recoiling = (cState.recoilFrozen = false);
					s.ReportFlow("hit", "cleared cancelled native recoil", p.Index + 1);
				}
			}
		}
	}

	private static void ParticleDamageStarted(ParticleDamageHero __instance)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && active.Bound)
		{
			active.ParticleHits.Track(__instance);
		}
	}

	private static bool ParticleDamageTrigger(ParticleDamageHero __instance)
	{
		LocalSession? active = LocalSession.Active;
		if (active == null)
		{
			return true;
		}
		return !active.ParticleHits.Route(__instance);
	}

	private static bool IncomingHitPrefix(HeroController __instance, MethodBase __originalMethod, HazardType hazardType, out IncomingHit __state)
	{
		__state = default;
		if (!ScopePrefix(__instance, __originalMethod, out __state.Lease))
		{
			return false;
		}
		LocalSession active = LocalSession.Active;
		if (active != null && active.Trace?.Enabled == true)
		{
			PlayerSlot playerSlot = active.Resolve(__instance);
			if (playerSlot != null)
			{
				__state.Player = playerSlot;
				__state.Health = playerSlot.Data.health;
				__state.Blue = playerSlot.Data.healthBlue;
				__state.Mode = __instance.damageMode.ToString();
				__state.NativeInvulnerable = playerSlot.Data.isInvincible;
				__state.Protection = HasProtectionSource(active, playerSlot, CombatHazard(hazardType));
				__state.BoxInactive = HeroBox.Inactive;
				HeroControllerStates cState = __instance.cState;
				__state.Guards = $"nativeInvuln={cState.Invulnerable} recoil={cState.recoiling} transition={cState.transitioning} pogo={cState.downspikeInvulnerabilitySteps} evade={cState.evading} parry={cState.parrying || cState.parryAttack}";
				__state.Grace = active.Protection.Remaining(playerSlot);
				return true;
			}
		}
		return true;
	}

	private static void IncomingHitPostfix(GameObject go, int damageAmount, HazardType hazardType, IncomingHit __state, bool __runOriginal)
	{
		if (!__runOriginal)
		{
			return;
		}
		PlayerSlot player = __state.Player;
		if (player == null)
		{
			return;
		}
		LocalSession active = LocalSession.Active;
		if (active == null || active.Trace?.Enabled != true || !active.IsCurrent(player))
		{
			return;
		}
		int health = player.Data.health;
		int healthBlue = player.Data.healthBlue;
		bool flag = health != __state.Health || healthBlue != __state.Blue;
		if (flag || damageAmount > 0)
		{
			string text = SourceName(go);
			string text2 = (flag ? "applied" : "no immediate health change");
			string detail = $"{text2} source={text} hazard={hazardType} amount={damageAmount} hp={__state.Health}->{health} blue={__state.Blue}->{healthBlue} mode={__state.Mode} invincible={__state.NativeInvulnerable} protection={__state.Protection} grace={__state.Grace:0.00}s boxInactive={__state.BoxInactive} {__state.Guards}";
			if (flag)
			{
				active.Trace.Record("incoming", detail, player.Index + 1);
				return;
			}
			active.Trace.RecordLimited("incoming", player.Index + 1, (go ? go.GetInstanceID() : 0) + "/" + hazardType.ToString() + "/" + __state.Mode + "/" + __state.Protection, detail);
		}
	}

	private static string SourceName(GameObject? source)
	{
		if (!source)
		{
			return "<script>";
		}
		Transform parent = source.transform.parent;
		if (!parent)
		{
			return source.name;
		}
		return parent.name + "/" + source.name;
	}

	private static Exception? IncomingHitFinalizer(Exception? __exception, IncomingHit __state)
	{
		return ScopeFinalizer(__exception, __state.Lease);
	}

	private static bool CombatHazard(HazardType hazard)
	{
		if (hazard == HazardType.ENEMY || hazard == HazardType.EXPLOSION)
		{
			return true;
		}
		return false;
	}

	private static bool CanTakeIncomingDamage(HeroController hero, HazardType hazard)
	{
		HeroController heroController = environmentalHit;
		environmentalHit = (CombatHazard(hazard) ? null : hero);
		try
		{
			return hero.CanTakeDamage();
		}
		finally
		{
			environmentalHit = heroController;
		}
	}

	private static bool HasIncomingProtection(HeroController hero, HazardType hazard)
	{
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = active?.Context.Current ?? active?.Primary;
		if (active == null || playerSlot == null || (object)playerSlot.Hero != hero)
		{
			return HeroInvincibilitySource.IsActive;
		}
		return HasProtectionSource(active, playerSlot, CombatHazard(hazard));
	}

	private static IEnumerable<CodeInstruction> IncomingDamageTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		MethodInfo canTake = typeof(HeroController).GetMethod("CanTakeDamage");
		MethodInfo invincible = typeof(HeroInvincibilitySource).GetProperty("IsActive").GetMethod;
		int checks = 0;
		int direct = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			bool can = instruction.Calls(canTake);
			if (!can && !instruction.Calls(invincible))
			{
				yield return instruction;
				continue;
			}
			CodeInstruction codeInstruction = new CodeInstruction(instruction)
			{
				opcode = (can ? OpCodes.Ldarg_S : OpCodes.Ldarg_0),
				operand = (can ? ((object)(byte)4) : null)
			};
			codeInstruction.blocks.Clear();
			CodeInstruction call = new CodeInstruction(OpCodes.Call, Callback(can ? "CanTakeIncomingDamage" : "HasIncomingProtection"));
			foreach (ExceptionBlock block in instruction.blocks)
			{
				if (block.blockType == ExceptionBlockType.EndExceptionBlock)
				{
					call.blocks.Add(block);
				}
				else
				{
					codeInstruction.blocks.Add(block);
				}
			}
			yield return codeInstruction;
			if (can)
			{
				checks++;
			}
			else
			{
				direct++;
				yield return new CodeInstruction(OpCodes.Ldarg_S, (byte)4);
			}
			yield return call;
		}
		if (checks != 1 || direct != 1)
		{
			throw new InvalidOperationException("Native incoming damage protection checks changed.");
		}
	}

	private void InstallMaggotRoutes()
	{
		Named(typeof(MaggotRegion), "OnHeroEnteredWater", "MaggotEntered");
		Named(typeof(MaggotRegion), "OnHeroExitedWater", "MaggotExited");
		Named(typeof(MaggotRegion), "OnDisable", "MaggotDisabled");
		Patch(typeof(MaggotRegion).GetProperty("IsInsideAny", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).GetMethod, "MaggotInside");
		Named(typeof(UnMaggotRegion), "OnHeroEnteredWater", "CureWaterEntered");
		Named(typeof(UnMaggotRegion), "OnHeroExitedWater", "CureWaterExited");
		Named(typeof(UnMaggotRegion), "Entered", "UsePartyCure");
		Named(typeof(UnMaggotRegion), "Exited", "UsePartyCure");
	}

	private static bool MaggotEntered(MaggotRegion __instance, HeroController __0)
	{
		return MaggotContact(__instance, __0, exit: false);
	}

	private static bool MaggotExited(MaggotRegion __instance, HeroController __0)
	{
		return MaggotContact(__instance, __0, exit: true);
	}

	private static bool MaggotContact(MaggotRegion region, HeroController hero, bool exit)
	{
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound)
		{
			return true;
		}
		PlayerSlot playerSlot = active.Resolve(hero);
		if (playerSlot == null)
		{
			return false;
		}
		active.Maggots.Contact(region, playerSlot, exit);
		return false;
	}

	private static void MaggotDisabled(MaggotRegion __instance)
	{
		LocalSession.Active?.Maggots?.Disable(__instance);
	}

	private static bool CureWaterEntered(UnMaggotRegion __instance, HeroController __0)
	{
		return CureWaterContact(__instance, __0, exit: false);
	}

	private static bool CureWaterExited(UnMaggotRegion __instance, HeroController __0)
	{
		return CureWaterContact(__instance, __0, exit: true);
	}

	private static bool CureWaterContact(UnMaggotRegion region, HeroController hero, bool exit)
	{
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound)
		{
			return true;
		}
		PlayerSlot playerSlot = active.Resolve(hero);
		if (playerSlot != null)
		{
			active.Maggots.CureContact(region, playerSlot, exit);
		}
		return false;
	}

	private static bool UsePartyCure()
	{
		LocalSession? active = LocalSession.Active;
		if (active == null)
		{
			return true;
		}
		return !active.Bound;
	}

	private static bool MaggotInside(ref bool __result)
	{
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound)
		{
			return true;
		}
		__result = active.Maggots.Inside(active.Context.Current ?? active.Primary);
		return false;
	}

	private void InstallMenuWindows()
	{
		Type[] array = new Type[2]
		{
			typeof(DialogueYesNoBox),
			typeof(QuestYesNoBox)
		};
		foreach (Type type in array)
		{
			Named(type, "Open", "QuestionOpenPrefix", null, "MenuWindowFinalizer");
			Named(type, "ForceClose", "QuestionForcePrefix", null, "MenuWindowFinalizer");
		}
		Patch(typeof(YesNoBox).GetMethod("InternalOpen", BindingFlags.Instance | BindingFlags.NonPublic), "QuestionInternalPrefix", null, "MenuWindowFinalizer", "QuestionOpenCallbackTranspiler");
		Named(typeof(YesNoBox), "DoOpen", "QuestionShowPrefix", null, "MenuWindowFinalizer");
		Named(typeof(YesNoBox), "DoEnd", "QuestionEndPrefix", null, "MenuWindowFinalizer");
		Named(typeof(YesNoBox), "<Awake>b__13_0", "QuestionFooterPrefix", "QuestionFooterPostfix", "MenuWindowFinalizer");
		Named(typeof(MapMarkerMenu), "Open", "MarkerOpenPrefix", null, "MenuWindowFinalizer");
		Patch(typeof(MapMarkerMenu).GetMethod("Close"), "MarkerClosePrefix", null, "MenuWindowFinalizer", "MarkerFadeTranspiler");
		ScanInventoryType(typeof(MapMarkerMenu));
		Patch(typeof(InputHandler).GetMethod("ActionButtonToPlayerAction"), null, "MenuBindingHintPostfix");
		array = typeof(DialogueYesNoBox).GetNestedTypes(BindingFlags.NonPublic);
		for (int i = 0; i < array.Length; i++)
		{
			MethodInfo[] methods = array[i].GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			foreach (MethodInfo methodInfo in methods)
			{
				if (methodInfo.Name == "<Open>b__1")
				{
					Patch(methodInfo, null, null, null, "QuestionCounterTranspiler");
				}
			}
		}
	}

	private static void QuestionOpenPrefix(MethodBase __originalMethod, object[] __args, out MenuWindows.Scope __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return;
		}
		YesNoBox yesNoBox = MenuWindows.Question(active, __originalMethod.DeclaringType);
		if ((object)yesNoBox != null)
		{
			MenuWindows.Run run = MenuWindows.Begin(active, yesNoBox);
			if (run != null)
			{
				run.Opening = true;
				MenuWindows.ResetSelection(yesNoBox);
				__state = run.Enter();
				__args[0] = run.Once(__args[0] as Action);
				__args[1] = run.Once(__args[1] as Action);
			}
		}
	}

	private static void QuestionInternalPrefix(YesNoBox __instance, ref Action yes, ref Action no, out MenuWindows.Scope __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return;
		}
		MenuWindows.Run current = MenuWindows.Current;
		MenuWindows.Run run = MenuWindows.Begin(active, __instance);
		if (run != null)
		{
			if (run != current)
			{
				MenuWindows.ResetSelection(__instance);
			}
			run.Bind();
			__state = run.Enter();
			yes = run.Answer(yes);
			no = run.Answer(no);
		}
	}

	private static bool QuestionShowPrefix(YesNoBox __instance, out MenuWindows.Scope __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return true;
		}
		if (MenuWindows.TryOwner(active, __instance, out PlayerSlot owner) && owner == null)
		{
			return false;
		}
		__state = MenuWindows.Enter(active, __instance);
		__state.Run?.Bind();
		return true;
	}

	private static bool QuestionFooterPrefix(YesNoBox __instance, out MenuWindows.Scope __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return true;
		}
		if (MenuWindows.TryOwner(active, __instance, out PlayerSlot owner) && owner == null)
		{
			return false;
		}
		__state = MenuWindows.Enter(active, __instance);
		return true;
	}

	private static void QuestionFooterPostfix(MenuWindows.Scope __state)
	{
		__state.Run?.Finish();
	}

	private static void QuestionEndPrefix(YesNoBox __instance, out MenuWindows.Scope __state)
	{
		LocalSession active = LocalSession.Active;
		__state = ((active == null) ? default(MenuWindows.Scope) : MenuWindows.Enter(active, __instance));
		if (__state.Run != null)
		{
			__state.Run.Closing = true;
		}
	}

	private static void QuestionForcePrefix(MethodBase __originalMethod, out MenuWindows.Scope __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active != null)
		{
			YesNoBox yesNoBox = MenuWindows.Question(active, __originalMethod.DeclaringType);
			if ((object)yesNoBox != null)
			{
				__state = MenuWindows.Enter(active, yesNoBox);
			}
		}
	}

	private static void MarkerOpenPrefix(MapMarkerMenu __instance, out MenuWindows.Scope __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		MenuWindows.Run run = ((active == null) ? null : MenuWindows.Begin(active, __instance));
		if (run != null)
		{
			__state = run.Enter();
		}
		MarkerData.Set(__instance, run?.Player.Data ?? PlayerData.instance);
	}

	private static void MarkerClosePrefix(MapMarkerMenu __instance, out MenuWindows.Scope __state)
	{
		LocalSession active = LocalSession.Active;
		__state = ((active == null) ? default(MenuWindows.Scope) : MenuWindows.Enter(active, __instance));
		if (__state.Run != null)
		{
			__state.Run.Closing = true;
		}
	}

	private static Exception? MenuWindowFinalizer(Exception? __exception, MenuWindows.Scope __state)
	{
		try
		{
			if (__exception != null)
			{
				__state.Run?.Fail(__exception);
			}
			return __exception;
		}
		finally
		{
			if (__state.Run != null)
			{
				__state.Run.Opening = false;
			}
			__state.Dispose();
		}
	}

	private static Action QuestionOpenCallback(Action callback)
	{
		return MenuWindows.Current?.Once(callback) ?? callback;
	}

	internal static IEnumerable<CodeInstruction> QuestionOpenCallbackTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		List<CodeInstruction> list = new List<CodeInstruction>();
		int num = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (instruction.operand is MethodInfo methodInfo && methodInfo.DeclaringType == typeof(DialogueBox) && methodInfo.Name == "EndConversation")
			{
				InsertMenuCallback(list, instruction, Callback("QuestionOpenCallback"));
				num++;
			}
			else
			{
				list.Add(new CodeInstruction(instruction));
			}
		}
		if (num != 1)
		{
			throw new InvalidOperationException("Changed native question delayed opener: " + num);
		}
		return list;
	}

	private static Action<bool> MarkerFadeCallback(Action<bool> callback)
	{
		return MenuWindows.Current?.Cleanup(callback) ?? callback;
	}

	private static Func<T, CurrencyCounterBase.StateEvents, bool> QuestionCounter<T>(Func<T, CurrencyCounterBase.StateEvents, bool> callback)
	{
		return MenuWindows.Counter(callback);
	}

	internal static IEnumerable<CodeInstruction> QuestionCounterTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		List<CodeInstruction> list = new List<CodeInstruction>();
		int num = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (instruction.operand is MethodInfo { Name: "RegisterTempCounterStateChangedHandler", DeclaringType: { IsGenericType: not false } } methodInfo && methodInfo.DeclaringType.GetGenericTypeDefinition() == typeof(CurrencyCounterTyped<>))
			{
				InsertMenuCallback(list, instruction, Callback("QuestionCounter").MakeGenericMethod(methodInfo.DeclaringType.GetGenericArguments()[0]));
				num++;
			}
			else
			{
				list.Add(new CodeInstruction(instruction));
			}
		}
		if (num != 2)
		{
			throw new InvalidOperationException("Changed native question counter callsites: " + num);
		}
		return list;
	}

	internal static IEnumerable<CodeInstruction> MarkerFadeTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		List<CodeInstruction> list = new List<CodeInstruction>();
		int num = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (instruction.operand is MethodInfo { Name: "FadeTo" } methodInfo && methodInfo.DeclaringType == typeof(NestedFadeGroupBase))
			{
				InsertMenuCallback(list, instruction, Callback("MarkerFadeCallback"));
				num++;
			}
			else
			{
				list.Add(new CodeInstruction(instruction));
			}
		}
		if (num != 1)
		{
			throw new InvalidOperationException("Changed native map close fade callsite: " + num);
		}
		return list;
	}

	private static void InsertMenuCallback(List<CodeInstruction> result, CodeInstruction original, MethodInfo callback)
	{
		CodeInstruction codeInstruction = new CodeInstruction(original)
		{
			opcode = OpCodes.Call,
			operand = callback
		};
		codeInstruction.blocks.Clear();
		CodeInstruction codeInstruction2 = new CodeInstruction(original.opcode, original.operand);
		foreach (ExceptionBlock block in original.blocks)
		{
			if (block.blockType == ExceptionBlockType.EndExceptionBlock)
			{
				codeInstruction2.blocks.Add(block);
			}
			else
			{
				codeInstruction.blocks.Add(block);
			}
		}
		result.Add(codeInstruction);
		result.Add(codeInstruction2);
	}

	private static void MenuBindingHintPostfix(InputHandler __instance, HeroActionButton actionButtonType, ref PlayerAction __result)
	{
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = active?.Context.Current;
		if (active == null || !active.Bound || playerSlot == null || active.Context.IsTargetSelection || (object)active.Input != __instance || !active.IsCurrent(playerSlot))
		{
			return;
		}
		if (!active.Inventory.InputFor(playerSlot))
		{
			PartyTransports transports = active.Transports;
			if (transports == null || !transports.Menus.InputFor(playerSlot))
			{
				PartyInteractionRouting interactionRouting = active.InteractionRouting;
				if ((interactionRouting == null || !interactionRouting.InputFor(playerSlot)) && !MenuWindows.InputFor(active, playerSlot))
				{
					return;
				}
			}
		}
		HeroActions actions = playerSlot.Actions;
		switch (actionButtonType)
		{
		case HeroActionButton.MENU_SUBMIT:
			__result = actions.Jump;
			break;
		case HeroActionButton.MENU_CANCEL:
			__result = ((actions.Attack.UnfilteredBindings.Count > 0) ? actions.Attack : actions.Cast);
			break;
		case HeroActionButton.MENU_EXTRA:
			__result = actions.Dash;
			break;
		case HeroActionButton.MENU_SUPER:
			__result = actions.DreamNail;
			break;
		}
	}

	private void InstallNailArts()
	{
		Type[] array = new Type[2]
		{
			typeof(ListenForAttack),
			typeof(ListenForAttackV2)
		};
		foreach (Type type in array)
		{
			Patch(type.GetMethod("OnUpdate", BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), "EffectActionPrefix", null, "EffectFinalizer", "AttackListenerTranspiler");
		}
		Patch(typeof(CreateObject).GetMethod("OnEnter", BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), "EffectActionPrefix", null, "EffectFinalizer", "NailArtCreationTranspiler");
		Patch(typeof(ActivateGameObject).GetMethod("DoActivateGameObject", BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), "EffectActionPrefix", null, "EffectFinalizer", "NailArtActivationTranspiler");
	}

	private static PlayerAction ListenerAttack(HeroActions original, FsmStateAction listener)
	{
		LocalSession active = LocalSession.Active;
		Fsm fsm = listener.Fsm;
		PlayerAction playerAction = AttackForMachine(original, active, fsm);
		PlayerSlot playerSlot = NailArtOwner(active, fsm);
		if (playerSlot != null && playerSlot.Actions.Attack == playerAction)
		{
			ObserveNailInput(active, playerSlot, playerAction);
		}
		return playerAction;
	}

	internal static PlayerAction AttackForMachine(HeroActions original, LocalSession? session, Fsm? machine)
	{
		HeroActions heroActions = NailArtOwner(session, machine)?.Actions;
		if (heroActions != null)
		{
			return heroActions.Attack;
		}
		if (session != null && machine != null && ActorFsmOwnership.TryOwner(session, machine, out PlayerSlot player) && player?.Actions != null)
		{
			return player.Actions.Attack;
		}
		return original.Attack;
	}

	private static PlayerAction OwnerChargeAttack(HeroActions original, HeroController receiver)
	{
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = active?.Resolve(receiver);
		PlayerAction playerAction = playerSlot?.Actions?.Attack ?? original.Attack;
		if (playerSlot != null)
		{
			ObserveNailInput(active, playerSlot, playerAction);
		}
		return playerAction;
	}

	internal static PlayerSlot? NailArtOwner(LocalSession? session, Fsm? machine)
	{
		if (session == null || !session.Bound || machine == null)
		{
			return null;
		}
		Fsm fsm = machine;
		int num = 0;
		while (num < 8 && fsm != null)
		{
			if (fsm.Name == "Nail Arts" && ActorFsmOwnership.TryOwner(session, fsm, out PlayerSlot player))
			{
				return player;
			}
			num++;
			fsm = fsm.Host;
		}
		return null;
	}

	private static bool KeyboardAttack(PlayerSlot p)
	{
		if (p.Index != 0)
		{
			return p.Device == InputDevice.Null;
		}
		return true;
	}

	private static bool AmbiguousKeyboardAttack(LocalSession session, PlayerSlot owner, BindingSource binding)
	{
		if (session.Controls.SharedKeyboard.Value)
		{
			return false;
		}
		PlayerSlot[] slots = session.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot == owner || !playerSlot.Ready || !playerSlot.Connected || playerSlot.Suspended || !session.IsCurrent(playerSlot) || !KeyboardAttack(playerSlot))
			{
				continue;
			}
			foreach (BindingSource unfilteredBinding in playerSlot.Actions.Attack.UnfilteredBindings)
			{
				if (LocalControls.Overlaps(binding, unfilteredBinding) && unfilteredBinding.GetState(InputDevice.Null))
				{
					return true;
				}
			}
		}
		return false;
	}

	private static void ObserveNailInput(LocalSession session, PlayerSlot owner, PlayerAction attack)
	{
		if (session.Count >= 2)
		{
			if (!Application.isFocused || session.PanelOpen || session.Inventory.Active || session.Manager.isPaused || !owner.Actions.Enabled || !owner.Connected || owner.Suspended || owner.WaitingForExit)
			{
				owner.ClearNailArtInput();
			}
			else
			{
				ObserveNailBinding(session, owner, attack, Time.frameCount);
			}
		}
	}

	internal static void ObserveNailBinding(LocalSession session, PlayerSlot owner, PlayerAction attack, int frame)
	{
		InputDevice inputDevice = EquipmentPanelInput.DeviceFor(session, owner);
		bool flag = KeyboardAttack(owner);
		(ActorHandle Actor, PlayerAction Action, BindingSource Binding, InputDevice Device, int Frame) hold = owner.NailArtHold;
		bool flag2 = hold.Actor == owner.Handle && hold.Action == attack && ((hold.Device == InputDevice.Null) ? flag : (hold.Device == inputDevice && inputDevice.IsAttached));
		if ((attack.WasReleased & flag2) && (uint)(frame - hold.Frame) <= 2u && attack.UnfilteredBindings.Any((BindingSource binding) => (object)binding == hold.Binding) && !hold.Binding.GetState(hold.Device))
		{
			owner.NailArtReleaseOwner = owner.Handle;
			owner.NailArtReleaseFrame = frame;
			owner.NailArtHold = default;
			return;
		}
		if (attack.IsPressed)
		{
			foreach (BindingSource unfilteredBinding in attack.UnfilteredBindings)
			{
				bool flag3 = ((unfilteredBinding is KeyBindingSource || unfilteredBinding is MouseBindingSource) ? true : false);
				bool flag4 = flag3;
				bool num;
				if (!flag4)
				{
					if (!(unfilteredBinding is DeviceBindingSource) || inputDevice == InputDevice.Null)
					{
						continue;
					}
					num = !inputDevice.IsAttached;
				}
				else
				{
					num = !flag;
				}
				if (!num)
				{
					InputDevice inputDevice2 = (flag4 ? InputDevice.Null : inputDevice);
					if (unfilteredBinding.GetState(inputDevice2) && (!flag4 || !AmbiguousKeyboardAttack(session, owner, unfilteredBinding)))
					{
						owner.NailArtHold = (Actor: owner.Handle, Action: attack, Binding: unfilteredBinding, Device: inputDevice2, Frame: frame);
						return;
					}
				}
			}
		}
		if (!flag2 || attack.IsPressed || (uint)(frame - hold.Frame) > 2u)
		{
			owner.NailArtHold = default;
		}
	}

	internal static bool HasNailRelease(PlayerSlot owner, int frame)
	{
		if (owner.Handle.Generation != 0 && owner.NailArtReleaseOwner == owner.Handle)
		{
			return (uint)(frame - owner.NailArtReleaseFrame) <= 2u;
		}
		return false;
	}

	private static GameObject CreateNailArtVisual(GameObject prefab, Vector3 position, Quaternion rotation, CreateObject action)
	{
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = NailArtOwner(active, action.Fsm);
		PooledSpawnSource pooledSpawnSource = ((playerSlot == null || active == null) ? default(PooledSpawnSource) : new PooledSpawnSource(active, playerSlot));
		GameObject gameObject = UnityEngine.Object.Instantiate(prefab, position, rotation);
		if (pooledSpawnSource.Current && (bool)gameObject && (bool)gameObject.GetComponentInChildren<DamageEnemies>(includeInactive: true) && !gameObject.GetComponent<HealthManager>() && !gameObject.GetComponent<DamageHero>())
		{
			pooledSpawnSource.Session.BindPooled(gameObject, pooledSpawnSource.Player);
			pooledSpawnSource.Session.Trace?.Record("nail-art", "bound detached strike " + gameObject.name, pooledSpawnSource.Player.Index + 1);
		}
		return gameObject;
	}

	private static GameObject? NailArtActivationTarget(Fsm fsm, FsmOwnerDefault reference, ActivateGameObject action)
	{
		GameObject ownerDefaultTarget = fsm.GetOwnerDefaultTarget(reference);
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = NailArtOwner(active, fsm);
		if (active == null || playerSlot == null || !ownerDefaultTarget || active.Count < 2)
		{
			return ownerDefaultTarget;
		}
		if (!ownerDefaultTarget.GetComponentInChildren<DamageEnemies>(includeInactive: true))
		{
			return ownerDefaultTarget;
		}
		GameObject gameObject = ActorReferences.Remap(active, playerSlot, ownerDefaultTarget) as GameObject;
		bool value = action.activate.Value;
		bool flag = false;
		if ((bool)gameObject && IsShamanStrike(gameObject.name))
		{
			PlayerSlot playerSlot2 = active.Resolve(gameObject.GetComponentInParent<HeroController>(includeInactive: true));
			PlayerSlot playerSlot3 = playerSlot2 ?? active.Resolve(gameObject);
			if (playerSlot.NailStrikes.TryGetValue(gameObject, out GameObject value2) && (bool)value2)
			{
				gameObject = value2;
			}
			else if (playerSlot3 != null && playerSlot3 != playerSlot)
			{
				GameObject gameObject2 = ((playerSlot2 == null) ? null : ActorReferences.Counterpart(gameObject, playerSlot2.Hero, playerSlot.Hero));
				if ((bool)gameObject2 && (bool)gameObject2.GetComponentInChildren<DamageEnemies>(includeInactive: true))
				{
					gameObject = gameObject2;
				}
				else if (!gameObject.GetComponentInChildren<HeroController>(includeInactive: true) && !gameObject.GetComponentInChildren<HealthManager>(includeInactive: true) && !gameObject.GetComponentInChildren<DamageHero>(includeInactive: true))
				{
					if (value && playerSlot2 == null && !gameObject.activeSelf)
					{
						flag = true;
					}
					else
					{
						gameObject = active.PersonalNailStrike(playerSlot, gameObject, playerSlot3, value);
					}
				}
			}
		}
		if ((bool)gameObject)
		{
			bool flag2 = IsShamanStrike(ownerDefaultTarget.name);
			PlayerSlot playerSlot4 = (flag2 ? active.Resolve(gameObject.GetComponentInParent<HeroController>(includeInactive: true)) : null) ?? active.Resolve(gameObject);
			if (flag || playerSlot4 == playerSlot || (playerSlot4 == null && !active.RetiredSource(gameObject)))
			{
				if (value && ((playerSlot4 == null) | flag2) && !gameObject.GetComponentInChildren<HealthManager>(includeInactive: true) && !gameObject.GetComponentInChildren<DamageHero>(includeInactive: true))
				{
					active.BindPooled(gameObject, playerSlot, bodyVisual: false, sceneStrike: true);
				}
				if (value & flag2)
				{
					active.Trace?.RecordLimited("nail-art", playerSlot.Index + 1, "shaman-delivered", "Shaman strike enabled with P" + (playerSlot.Index + 1) + " damage ownership");
				}
				return gameObject;
			}
		}
		active.Trace?.RecordLimited("nail-art", playerSlot.Index + 1, "foreign-activation", "ignored activation of another body's strike: " + ownerDefaultTarget.name);
		return null;
	}

	internal static bool IsShamanStrike(string name)
	{
		if (!(name == "Charge Slash Shaman"))
		{
			return name == "Charge Slash Shaman(Clone)";
		}
		return true;
	}

	private static IEnumerable<CodeInstruction> NailArtActivationTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		int matches = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (instruction.Calls(GetActionTarget))
			{
				matches++;
				CodeInstruction codeInstruction = new CodeInstruction(instruction)
				{
					opcode = OpCodes.Ldarg_0,
					operand = null
				};
				codeInstruction.blocks.Clear();
				CodeInstruction call = new CodeInstruction(OpCodes.Call, Callback("NailArtActivationTarget"));
				foreach (ExceptionBlock block in instruction.blocks)
				{
					if (block.blockType == ExceptionBlockType.EndExceptionBlock)
					{
						call.blocks.Add(block);
					}
					else
					{
						codeInstruction.blocks.Add(block);
					}
				}
				yield return codeInstruction;
				yield return call;
			}
			else
			{
				yield return instruction;
			}
		}
		if (matches != 1)
		{
			throw new InvalidOperationException("Native ActivateGameObject target sites changed: " + matches);
		}
	}

	private static IEnumerable<CodeInstruction> NailArtCreationTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		int matches = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (instruction.operand is MethodInfo methodInfo && methodInfo.DeclaringType == typeof(UnityEngine.Object) && methodInfo.Name == "Instantiate" && methodInfo.IsGenericMethod && methodInfo.ReturnType == typeof(GameObject))
			{
				matches++;
				CodeInstruction codeInstruction = new CodeInstruction(instruction)
				{
					opcode = OpCodes.Ldarg_0,
					operand = null
				};
				codeInstruction.blocks.Clear();
				CodeInstruction call = new CodeInstruction(OpCodes.Call, Callback("CreateNailArtVisual"));
				foreach (ExceptionBlock block in instruction.blocks)
				{
					if (block.blockType == ExceptionBlockType.EndExceptionBlock)
					{
						call.blocks.Add(block);
					}
					else
					{
						codeInstruction.blocks.Add(block);
					}
				}
				yield return codeInstruction;
				yield return call;
			}
			else
			{
				yield return instruction;
			}
		}
		if (matches != 1)
		{
			throw new InvalidOperationException("Native CreateObject instantiate sites changed: " + matches);
		}
	}

	private static IEnumerable<CodeInstruction> AttackListenerTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		return ReadOwnedAttack(instructions, "ListenerAttack", 4, chargeOnly: false);
	}

	private static IEnumerable<CodeInstruction> NailChargeHoldTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		return ReadOwnedAttack(instructions, "OwnerChargeAttack", 1, chargeOnly: true);
	}

	private static IEnumerable<CodeInstruction> ReadOwnedAttack(IEnumerable<CodeInstruction> instructions, string read, int expected, bool chargeOnly)
	{
		List<CodeInstruction> list = instructions.ToList();
		List<CodeInstruction> list2 = new List<CodeInstruction>(list.Count + expected);
		int num = 0;
		for (int i = 0; i < list.Count; i++)
		{
			CodeInstruction codeInstruction = list[i];
			bool flag = i + 4 < list.Count && list[i + 1].Calls(IsAttackHeld) && list[i + 4].Calls(CanCharge);
			if (codeInstruction.LoadsField(AttackField) && (!chargeOnly | flag))
			{
				CodeInstruction codeInstruction2 = new CodeInstruction(codeInstruction)
				{
					opcode = OpCodes.Ldarg_0,
					operand = null
				};
				codeInstruction2.blocks.Clear();
				CodeInstruction codeInstruction3 = new CodeInstruction(OpCodes.Call, Callback(read));
				foreach (ExceptionBlock block in codeInstruction.blocks)
				{
					if (block.blockType == ExceptionBlockType.EndExceptionBlock)
					{
						codeInstruction3.blocks.Add(block);
					}
					else
					{
						codeInstruction2.blocks.Add(block);
					}
				}
				list2.Add(codeInstruction2);
				list2.Add(codeInstruction3);
				num++;
			}
			else
			{
				list2.Add(codeInstruction);
			}
		}
		if (num != expected)
		{
			throw new InvalidOperationException("Native attack read changed: " + read + " sites=" + num);
		}
		return list2;
	}

	private static bool NailArtPrefix(HeroController __instance, MethodBase __originalMethod, ref bool __result, out NativeContext.Lease __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		Fsm executingMachine = FsmOrigins.ExecutingMachine;
		PlayerSlot playerSlot = NailArtOwner(active, executingMachine);
		if (active != null && playerSlot != null && active.Count > 1)
		{
			ObserveNailInput(active, playerSlot, playerSlot.Actions.Attack);
			if (!HasNailRelease(playerSlot, Time.frameCount))
			{
				__result = false;
				active.Trace?.RecordLimited("nail-art", playerSlot.Index + 1, "missing-release", "charge rejected: no personal attack release, state=" + executingMachine?.ActiveStateName);
				return false;
			}
		}
		if (active != null && executingMachine != null && ActorFsmOwnership.TryOwner(active, executingMachine, out PlayerSlot player))
		{
			player = playerSlot ?? player;
			if (player == null)
			{
				__result = false;
				return false;
			}
			if ((object)player.Hero != __instance)
			{
				using (active.Context.Enter(player))
				{
					active.Trace?.Record("nail-art", $"redirected predicate to P{player.Index + 1} from P{(active.Resolve(__instance)?.Index ?? (-1)) + 1} ({executingMachine.Name})", player.Index + 1);
					__result = player.Hero.CanNailArt();
					return false;
				}
			}
		}
		return ScopePrefix(__instance, __originalMethod, out __state);
	}

	private static void NailArtPostfix(HeroController __instance, bool __result, bool __runOriginal)
	{
		if (!__runOriginal || !__result)
		{
			return;
		}
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = active?.Resolve(__instance);
		if (playerSlot != null)
		{
			Fsm executingMachine = FsmOrigins.ExecutingMachine;
			if (NailArtOwner(active, executingMachine) == playerSlot)
			{
				playerSlot.NailArtReleaseOwner = default;
			}
			active.Trace?.Record("nail-art", string.Format("accepted by P{0} ({1}) release={2}", playerSlot.Index + 1, executingMachine?.Name ?? "native", playerSlot.Actions?.Attack.WasReleased ?? false), playerSlot.Index + 1);
		}
	}

	private static void NpcMovePostfix(NPCControlBase __instance, object[] __args, ref IEnumerator __result)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && active.Bound && __args.Length == 1 && __args[0] is Action callback)
		{
			if (active.InteractionRouting.HasBinding(__instance) && active.InteractionRouting.ApproachOwner(__instance, out object _) == null)
			{
				(__result as IDisposable)?.Dispose();
				__result = PartyDeath.Empty();
				return;
			}
			active.InteractionRouting.Approaches.Begin(__instance, callback);
		}
		RoutinePostfix(ref __result);
	}

	private static bool NpcArrivePrefix(NPCControlBase __instance, out NativeContext.Lease __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound)
		{
			return true;
		}
		PlayerSlot playerSlot = active.InteractionRouting.For(__instance);
		if (playerSlot == null)
		{
			return !active.InteractionRouting.HasBinding(__instance);
		}
		__state = active.Context.Enter(playerSlot);
		active.InteractionRouting.Approaches.Arrive(__instance);
		return true;
	}

	private static bool NpcCancelPrefix(NPCControlBase __instance, out IDisposable? __state)
	{
		__state = null;
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound)
		{
			return true;
		}
		PlayerSlot playerSlot = active.InteractionRouting.CleanupOwner(__instance);
		if (playerSlot == null)
		{
			return !active.InteractionRouting.HasBinding(__instance);
		}
		__state = (IDisposable?)(active.InteractionRouting.Approaches.Cancel(__instance) ?? ((object)active.Context.Enter(playerSlot)));
		return true;
	}

	private static Exception? NpcCancelFinalizer(Exception? __exception, IDisposable? __state)
	{
		Exception ex = ScopeFinalizer(__exception, default);
		try
		{
			__state?.Dispose();
		}
		catch (Exception cleanup)
		{
			ex = RoutineErrors.Join("Native NPC cancellation and cleanup failed.", ex, cleanup);
		}
		return ex;
	}

	private static void NpcDisablePrefix(NPCControlBase __instance, out NativeContext.Lease __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active != null && active.Bound)
		{
			PlayerSlot player = active.InteractionRouting.CleanupOwner(__instance);
			if (player == null)
			{
				ReceptacleUnlocks.TryCleanupOwner(active, __instance, out player);
			}
			if (player != null)
			{
				__state = active.Context.Enter(player);
			}
		}
	}

	private static HeroController? NpcDisableHero(NPCControlBase source)
	{
		LocalSession active = LocalSession.Active;
		PlayerSlot player;
		if (active != null && active.Bound && active.InteractionRouting.HasBinding(source))
		{
			if (active.InteractionRouting.CleanupOwner(source) == null)
			{
				return null;
			}
			if (active.InteractionRouting.Approaches.BeforeDisable(source))
			{
				return null;
			}
			if (ReceptacleUnlocks.TryCleanupOwner(active, source, out player))
			{
				return null;
			}
			return active.InteractionRouting.CleanupOwner(source)?.Hero;
		}
		if (active != null && active.Bound && ReceptacleUnlocks.TryCleanupOwner(active, source, out player))
		{
			return null;
		}
		if (active != null && active.Bound && NpcApproachLifetime.StaleBody(source))
		{
			return null;
		}
		return HeroController.instance;
	}

	internal static IEnumerable<CodeInstruction> NpcDisableTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		NpcContract();
		int count = 0;
		foreach (CodeInstruction row in instructions)
		{
			if (row.Calls(typeof(HeroController).GetProperty("instance").GetMethod))
			{
				CodeInstruction codeInstruction = new CodeInstruction(row)
				{
					opcode = OpCodes.Ldarg_0,
					operand = null
				};
				codeInstruction.blocks.Clear();
				yield return codeInstruction;
				CodeInstruction codeInstruction2 = new CodeInstruction(OpCodes.Call, Callback("NpcDisableHero"));
				codeInstruction2.blocks.AddRange(row.blocks);
				yield return codeInstruction2;
				count++;
			}
			else
			{
				yield return row;
			}
		}
		if (count != 1)
		{
			throw new InvalidOperationException("NPC OnDisable hero lookup changed.");
		}
	}

	private static void NpcApproachDisable(InteractableBase source)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && active.Bound)
		{
			active.InteractionRouting.Approaches.Disable(source);
		}
		else
		{
			new NpcApproachBackend().Disable(source);
		}
	}

	private static void NpcApproachStop(HeroController hero)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && active.Bound)
		{
			active.InteractionRouting.Approaches.Stop(hero);
		}
		else
		{
			hero.StopAnimationControl();
		}
	}

	private static void NpcApproachWalk(HeroController hero, bool walk)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && active.Bound)
		{
			active.InteractionRouting.Approaches.Walk(hero, walk);
		}
		else
		{
			hero.ForceWalkingSound = walk;
		}
	}

	private static void NpcApproachComplete(Action callback)
	{
		NpcApproachLifetime.Complete(callback);
	}

	private static void NpcCancelFacing(HeroController hero, NPCControlBase npc, bool right)
	{
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound || active.InteractionRouting.Approaches.MayRestoreFacing(npc, hero))
		{
			if (right)
			{
				hero.FaceRight();
			}
			else
			{
				hero.FaceLeft();
			}
		}
	}

	private static void NpcCancelFaceRight(HeroController hero, NPCControlBase npc)
	{
		NpcCancelFacing(hero, npc, right: true);
	}

	private static void NpcCancelFaceLeft(HeroController hero, NPCControlBase npc)
	{
		NpcCancelFacing(hero, npc, right: false);
	}

	internal static IEnumerable<CodeInstruction> NpcCancelTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		NpcContract();
		int count = 0;
		foreach (CodeInstruction row in instructions)
		{
			object operand = row.operand;
			MethodInfo method = operand as MethodInfo;
			bool flag = (object)method != null && method.DeclaringType == typeof(HeroController);
			if (flag)
			{
				string name = method.Name;
				bool flag2 = ((name == "FaceRight" || name == "FaceLeft") ? true : false);
				flag = flag2;
			}
			if (flag)
			{
				CodeInstruction codeInstruction = new CodeInstruction(row)
				{
					opcode = OpCodes.Ldarg_0,
					operand = null
				};
				codeInstruction.blocks.Clear();
				yield return codeInstruction;
				CodeInstruction codeInstruction2 = new CodeInstruction(OpCodes.Call, Callback((method.Name == "FaceRight") ? "NpcCancelFaceRight" : "NpcCancelFaceLeft"));
				codeInstruction2.blocks.AddRange(row.blocks);
				yield return codeInstruction2;
				count++;
			}
			else
			{
				yield return row;
			}
		}
		if (count != 2)
		{
			throw new InvalidOperationException("NPC cancellation facing contract changed.");
		}
	}

	private static void NpcContract()
	{
		if (typeof(NPCControlBase).Module.ModuleVersionId != new Guid("d16b7df8-836a-4f56-9471-1c32983a4eee"))
		{
			throw new NotSupportedException("El acercamiento nativo de NPC requiere revisar este ensamblado del juego.");
		}
	}

	internal static IEnumerable<CodeInstruction> NpcMoveTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		NpcContract();
		List<CodeInstruction> list = new List<CodeInstruction>();
		int num = 0;
		int num2 = 0;
		int num3 = 0;
		int num4 = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			CodeInstruction codeInstruction = new CodeInstruction(instruction);
			if (instruction.operand is MethodInfo methodInfo)
			{
				string text = null;
				if (methodInfo.DeclaringType == typeof(InteractableBase) && methodInfo.Name == "DisableInteraction")
				{
					text = "NpcApproachDisable";
					num++;
				}
				else if (methodInfo.DeclaringType == typeof(HeroController) && methodInfo.Name == "StopAnimationControl")
				{
					text = "NpcApproachStop";
					num2++;
				}
				else if (methodInfo.DeclaringType == typeof(HeroController) && methodInfo.Name == "set_ForceWalkingSound")
				{
					text = "NpcApproachWalk";
					num3++;
				}
				else if (methodInfo.DeclaringType == typeof(Action) && methodInfo.Name == "Invoke")
				{
					text = "NpcApproachComplete";
					num4++;
				}
				if (text != null)
				{
					codeInstruction.opcode = OpCodes.Call;
					codeInstruction.operand = Callback(text);
				}
			}
			list.Add(codeInstruction);
		}
		if (num != 2 || num2 != 2 || num3 != 2 || num4 != 1)
		{
			throw new InvalidOperationException("NPC MovePlayer ownership edges changed.");
		}
		return list;
	}

	private void InstallReceptacles()
	{
		Patch(typeof(ItemReceptacle).GetMethod("OnStartDialogue", BindingFlags.Instance | BindingFlags.NonPublic), "ReceptacleStartPrefix", null, "ScopeFinalizer", "ReceptacleStartTranspiler");
		Patch(typeof(ItemReceptacle).GetMethod("UnlockSequence", BindingFlags.Instance | BindingFlags.NonPublic), "ScopePrefix", "ReceptacleUnlockPostfix", "ScopeFinalizer");
		Patch(ReceptacleUnlocks.NativeType.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.NonPublic), null, null, null, "ReceptacleUnlockTranspiler");
	}

	private static void ReceptacleUnlockPostfix(ItemReceptacle __instance, ref IEnumerator __result)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && active.Bound)
		{
			__result = ReceptacleUnlocks.Wrap(active, __instance, __result);
		}
		if (!(__result is OwnedRoutine))
		{
			RoutinePostfix(ref __result);
		}
	}

	private static void ReceptacleUnlockStop(HeroController h, IEnumerator iterator)
	{
		ReceptacleUnlocks.Stop(h, iterator);
	}

	private static void ReceptacleUnlockStart(HeroController h, IEnumerator iterator)
	{
		ReceptacleUnlocks.Start(h, iterator);
	}

	private static void ReceptacleUnlockEnable(InteractableBase source, IEnumerator iterator)
	{
		ReceptacleUnlocks.Enable(source, iterator);
	}

	private static void ReceptacleUnlockPlay(tk2dSpriteAnimator sprite, tk2dSpriteAnimationClip clip, IEnumerator iterator)
	{
		ReceptacleUnlocks.Play(sprite, clip, iterator);
	}

	private static IEnumerator ReceptacleUnlockChild(MonoBehaviour host, IEnumerator child, IEnumerator iterator)
	{
		return ReceptacleUnlocks.Child(host, child, iterator);
	}

	internal static IEnumerable<CodeInstruction> ReceptacleUnlockTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		if (typeof(ItemReceptacle).Module.ModuleVersionId != new Guid("d16b7df8-836a-4f56-9471-1c32983a4eee"))
		{
			throw new NotSupportedException("Changed native item unlock assembly.");
		}
		List<CodeInstruction> list = new List<CodeInstruction>();
		int num = 0;
		int num2 = 0;
		int num3 = 0;
		int num4 = 0;
		int num5 = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			string text = null;
			if (instruction.operand is MethodInfo methodInfo)
			{
				if (methodInfo.DeclaringType == typeof(HeroController) && methodInfo.Name == "StopAnimationControl")
				{
					text = "ReceptacleUnlockStop";
					num++;
				}
				else if (methodInfo.DeclaringType == typeof(HeroController) && methodInfo.Name == "StartAnimationControl")
				{
					text = "ReceptacleUnlockStart";
					num2++;
				}
				else if (methodInfo.DeclaringType == typeof(tk2dSpriteAnimator) && methodInfo.Name == "Play")
				{
					text = "ReceptacleUnlockPlay";
					num3++;
				}
				else if (methodInfo.DeclaringType == typeof(MonoBehaviour) && methodInfo.Name == "StartCoroutine")
				{
					text = "ReceptacleUnlockChild";
					num4++;
				}
				else if (methodInfo.DeclaringType == typeof(InteractableBase) && methodInfo.Name == "EnableInteraction")
				{
					text = "ReceptacleUnlockEnable";
					num5++;
				}
			}
			if (text == null)
			{
				list.Add(new CodeInstruction(instruction));
				continue;
			}
			CodeInstruction codeInstruction = new CodeInstruction(instruction)
			{
				opcode = OpCodes.Ldarg_0,
				operand = null
			};
			codeInstruction.blocks.Clear();
			CodeInstruction codeInstruction2 = new CodeInstruction(instruction)
			{
				opcode = OpCodes.Call,
				operand = Callback(text)
			};
			((IList)typeof(CodeInstruction).GetField("labels").GetValue(codeInstruction2)).Clear();
			list.Add(codeInstruction);
			list.Add(codeInstruction2);
		}
		if (num != 1 || num2 != 1 || num3 != 2 || num4 != 1 || num5 != 1)
		{
			throw new InvalidOperationException("Changed native item unlock ownership edges.");
		}
		return list;
	}

	private static bool ReceptacleStartPrefix(ItemReceptacle __instance, MethodBase __originalMethod, out NativeContext.Lease __state)
	{
		if (!ScopePrefix(__instance, __originalMethod, out __state))
		{
			return false;
		}
		LocalSession active = LocalSession.Active;
		if (active != null && active.Bound)
		{
			ReceptaclePrompts.Begin(active, __instance);
		}
		return true;
	}

	private static void ReceptaclePrepared(ItemReceptacle source, bool hasItem)
	{
		ReceptaclePrompts.Prepared(source, hasItem);
	}

	private static Action ReceptacleCallback(Action callback, ItemReceptacle source)
	{
		return ReceptaclePrompts.Callback(source, callback);
	}

	internal static IEnumerable<CodeInstruction> ReceptacleStartTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		if (typeof(ItemReceptacle).Module.ModuleVersionId != new Guid("d16b7df8-836a-4f56-9471-1c32983a4eee"))
		{
			throw new NotSupportedException("La entrega nativa requiere revisar este ensamblado del juego.");
		}
		List<CodeInstruction> list = new List<CodeInstruction>();
		int num = 0;
		int num2 = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (instruction.opcode == OpCodes.Stfld && instruction.operand is FieldInfo { Name: "hasItem", DeclaringType: var declaringType } fieldInfo && declaringType?.DeclaringType == typeof(ItemReceptacle))
			{
				list.Add(new CodeInstruction(instruction));
				list.Add(new CodeInstruction(OpCodes.Ldarg_0));
				list.Add(new CodeInstruction(OpCodes.Ldloc_0));
				list.Add(new CodeInstruction(OpCodes.Ldfld, fieldInfo));
				list.Add(new CodeInstruction(OpCodes.Call, Callback("ReceptaclePrepared")));
				num++;
			}
			else if (instruction.operand is MethodInfo methodInfo && methodInfo.DeclaringType == typeof(DialogueBox) && methodInfo.Name == "StartConversation")
			{
				CodeInstruction codeInstruction = new CodeInstruction(instruction)
				{
					opcode = OpCodes.Ldarg_0,
					operand = null
				};
				codeInstruction.blocks.Clear();
				CodeInstruction codeInstruction2 = new CodeInstruction(instruction);
				((IList)typeof(CodeInstruction).GetField("labels").GetValue(codeInstruction2)).Clear();
				list.Add(codeInstruction);
				list.Add(new CodeInstruction(OpCodes.Call, Callback("ReceptacleCallback")));
				list.Add(codeInstruction2);
				num2++;
			}
			else
			{
				list.Add(new CodeInstruction(instruction));
			}
		}
		if (num != 1 || num2 != 1)
		{
			throw new InvalidOperationException("Changed native item inspection handoff: " + num + " / " + num2);
		}
		return list;
	}

	private void InstallRoomArrival()
	{
		MethodInfo method = typeof(GameManager).GetMethod("EnterHero", BindingFlags.Instance | BindingFlags.NonPublic);
		Patch(method, null, null, null, "EnterHeroTranspiler");
		Named(typeof(GameManager), "FadeSceneIn", "RoomRevealPrefix");
		MethodInfo method2 = typeof(HeroController).GetMethod("SendHeroInPosition", BindingFlags.Instance | BindingFlags.NonPublic);
		Patch(method2, "ScopePrefix", "RoomPositionedPostfix", "ScopeFinalizer", "GuestEntryPositionTranspiler");
		MethodInfo method3 = typeof(HeroController).GetMethod("FinishedEnteringScene", BindingFlags.Instance | BindingFlags.NonPublic);
		Patch(method3, "ScopePrefix", null, "ScopeFinalizer", "GuestEntryFinishTranspiler");
	}

	private static IEnumerator PrepareNativeEntry(HeroController hero, TransitionPoint gate, float delay, bool customFade, Action? end, bool skip)
	{
		LocalSession localSession = NativeSession();
		if (localSession?.Arrival != null)
		{
			try
			{
				localSession.Arrival.Expect(hero, gate, customFade, skip);
			}
			catch (Exception error)
			{
				localSession.ReportArrivalError(localSession.Primary, "entrada nativa", error);
			}
		}
		return hero.EnterScene(gate, delay, customFade, end, skip);
	}

	private static void RoomPositionedPostfix(HeroController __instance, bool __runOriginal)
	{
		LocalSession localSession = NativeSession();
		if (!__runOriginal || localSession?.Arrival == null || (object)__instance != localSession.Primary.Hero)
		{
			return;
		}
		try
		{
			localSession.Arrival.Positioned(__instance);
		}
		catch (Exception error)
		{
			localSession.ReportArrivalError(localSession.Primary, "posición nativa", error);
		}
	}

	private static void RoomRevealPrefix(GameManager __instance)
	{
		LocalSession localSession = NativeSession();
		if (localSession?.Arrival == null || (object)__instance != localSession.Manager)
		{
			return;
		}
		PlayerSlot current = localSession.Context.Current;
		if (current != null && current.Index > 0)
		{
			return;
		}
		try
		{
			localSession.Arrival.BeforeReveal();
		}
		catch (Exception error)
		{
			localSession.ReportArrivalError(localSession.Primary, "fundido nativo", error);
		}
	}

	private static IEnumerable<CodeInstruction> EnterHeroTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		int found = 0;
		MethodInfo target = typeof(HeroController).GetMethod("EnterScene", new Type[5]
		{
			typeof(TransitionPoint),
			typeof(float),
			typeof(bool),
			typeof(Action),
			typeof(bool)
		});
		foreach (CodeInstruction instruction in instructions)
		{
			if (instruction.Calls(target))
			{
				int num = found + 1;
				found = num;
				if (num == 1)
				{
					yield return ChangedCall(instruction, "PrepareNativeEntry");
					continue;
				}
			}
			yield return instruction;
		}
		if (found != 2)
		{
			throw new InvalidOperationException("Native EnterHero gate calls changed: " + found);
		}
	}

	private static Exception? RoomActorInitFinalizer(HeroController __instance, Exception? __exception, NativeContext.Lease __state)
	{
		try
		{
			LocalSession active = LocalSession.Active;
			if (__exception != null)
			{
				PlayerSlot playerSlot = active?.Context.Current;
				if (playerSlot != null && playerSlot.Index > 0 && (object)__instance == playerSlot.Hero)
				{
					active.Arrival?.InitializationFailed(playerSlot, __exception);
				}
			}
		}
		finally
		{
			ScopeFinalizer(__exception, __state);
		}
		return __exception;
	}

	private static bool StartingArrival()
	{
		LocalSession localSession = NativeSession();
		PlayerSlot playerSlot = localSession?.Context.Current;
		if (playerSlot != null && playerSlot.Index > 0 && playerSlot.Initializing && !localSession.Context.IsTargetSelection)
		{
			return localSession.Arrival?.Holds(playerSlot) ?? false;
		}
		return false;
	}

	private static void ResetEntryCameraTimer(CameraController camera)
	{
		if (!StartingArrival())
		{
			camera.ResetStartTimer();
		}
	}

	private static void DelaySharedEntryInteraction(float delay)
	{
		if (!StartingArrival())
		{
			InteractManager.SetEnabledDelay(delay);
		}
	}

	private static void SetEntryHazardPoint(PlayerData data, Vector3 point, bool facing)
	{
		if (!StartingArrival())
		{
			data.SetHazardRespawn(point, facing);
		}
	}

	private static void SetEntryHazardMarker(PlayerData data, HazardRespawnMarker marker)
	{
		if (!StartingArrival())
		{
			data.SetHazardRespawn(marker);
		}
	}

	private static IEnumerable<CodeInstruction> GuestEntryPositionTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		int found = 0;
		MethodInfo reset = typeof(CameraController).GetMethod("ResetStartTimer");
		foreach (CodeInstruction instruction in instructions)
		{
			if (instruction.Calls(reset))
			{
				found++;
				yield return ChangedCall(instruction, "ResetEntryCameraTimer");
			}
			else
			{
				yield return instruction;
			}
		}
		if (found != 1)
		{
			throw new InvalidOperationException("Native entry camera reset changed: " + found);
		}
	}

	private static IEnumerable<CodeInstruction> GuestEntryFinishTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		int delay = 0;
		int point = 0;
		int marker = 0;
		MethodInfo nativeDelay = typeof(InteractManager).GetMethod("SetEnabledDelay");
		MethodInfo hazardPoint = typeof(PlayerData).GetMethod("SetHazardRespawn", new Type[2]
		{
			typeof(Vector3),
			typeof(bool)
		});
		MethodInfo hazardMarker = typeof(PlayerData).GetMethod("SetHazardRespawn", new Type[1] { typeof(HazardRespawnMarker) });
		foreach (CodeInstruction instruction in instructions)
		{
			if (instruction.Calls(nativeDelay))
			{
				delay++;
				yield return ChangedCall(instruction, "DelaySharedEntryInteraction");
			}
			else if (instruction.Calls(hazardPoint))
			{
				point++;
				yield return ChangedCall(instruction, "SetEntryHazardPoint");
			}
			else if (instruction.Calls(hazardMarker))
			{
				marker++;
				yield return ChangedCall(instruction, "SetEntryHazardMarker");
			}
			else
			{
				yield return instruction;
			}
		}
		if (delay != 1 || point != 1 || marker != 1)
		{
			throw new InvalidOperationException("Native entry finish calls changed.");
		}
	}

	private static CodeInstruction ChangedCall(CodeInstruction code, string replacement)
	{
		return new CodeInstruction(code)
		{
			opcode = OpCodes.Call,
			operand = Callback(replacement)
		};
	}

	private void InstallRuntimeLifetimes()
	{
		string[] array = new string[2] { "OnEnable", "OnDisable" };
		foreach (string name in array)
		{
			Patch(typeof(TrackTriggerObjects).GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), "CameraLockOwnerPrefix", null, "ScopeFinalizer", "TrackerSubscriptionTranspiler");
		}
		Named(typeof(TrackTriggerObjects), "OnHeroInPosition", "LiveTrackerPrefix", null, "ScopeFinalizer");
		Named(typeof(PlayMakerFSM), "Update", "InitializedFsmUpdate");
		Named(typeof(UIManager), "OnApplicationFocus", "FocusHasEventSystem");
		Type type = typeof(GameManager).GetNestedTypes(BindingFlags.NonPublic).Single((Type t) => t.Name.StartsWith("<PauseGameToggle>", StringComparison.Ordinal));
		Patch(type.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.NonPublic), null, null, null, "PauseResumeUiTranspiler");
		Type type2 = typeof(MenuSelectable).GetNestedTypes(BindingFlags.NonPublic).Single((Type t) => t.Name.StartsWith("<ValidateDeselect>", StringComparison.Ordinal));
		Patch(type2.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.NonPublic), "FocusHasEventSystem");
	}

	private static void FinishNativePauseUi(UIManager? ui, UIState state)
	{
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound || state != UIState.PLAYING)
		{
			ui.SetState(state);
		}
		else
		{
			if ((object)ui == null || !ui)
			{
				return;
			}
			try
			{
				ui.SetState(state);
			}
			catch (NullReferenceException ex)
			{
				ui.uiState = UIState.PLAYING;
				CanvasGroup canvasGroup = PauseDimmer.Get(ui);
				if ((bool)canvasGroup)
				{
					canvasGroup.alpha = 0f;
					canvasGroup.interactable = false;
					canvasGroup.blocksRaycasts = false;
				}
				active.ReportFlow("input", "native pause UI unavailable during resume: " + ex.GetBaseException().Message, 1);
			}
		}
	}

	private static IEnumerable<CodeInstruction> PauseResumeUiTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		CodeInstruction[] rows = instructions.ToArray();
		int resumes = 0;
		for (int i = 0; i < rows.Length; i++)
		{
			CodeInstruction codeInstruction = rows[i];
			if (i > 0 && rows[i - 1].opcode == OpCodes.Ldc_I4_4 && codeInstruction.operand is MethodInfo methodInfo && methodInfo.DeclaringType == typeof(UIManager) && methodInfo.Name == "SetState")
			{
				resumes++;
				yield return new CodeInstruction(codeInstruction)
				{
					opcode = OpCodes.Call,
					operand = Callback("FinishNativePauseUi")
				};
			}
			else
			{
				yield return codeInstruction;
			}
		}
		if (resumes != 1)
		{
			throw new InvalidOperationException("The native pause resume UI edge changed.");
		}
	}

	private static bool FocusHasEventSystem()
	{
		LocalSession? active = LocalSession.Active;
		if (active != null && active.Bound)
		{
			return EventSystem.current;
		}
		return true;
	}

	private static bool InitializedFsmUpdate(PlayMakerFSM __instance)
	{
		LocalSession? active = LocalSession.Active;
		if (active != null && active.Bound)
		{
			if ((bool)__instance)
			{
				return ComponentFsm.Get(__instance) != null;
			}
			return false;
		}
		return true;
	}

	private static bool LiveTrackerPrefix(TrackTriggerObjects __instance, bool forceDirect, out NativeContext.Lease __state)
	{
		__state = default;
		LocalSession? active = LocalSession.Active;
		if (active == null || !active.Bound)
		{
			return true;
		}
		if ((bool)__instance)
		{
			CameraLockOwnerPrefix(__instance, out __state);
			return true;
		}
		if ((object)__instance != null)
		{
			MethodInfo method = typeof(TrackTriggerObjects).GetMethod("OnHeroInPosition", BindingFlags.Instance | BindingFlags.NonPublic);
			HeroController.HeroInPosition callback = (HeroController.HeroInPosition)Delegate.CreateDelegate(typeof(HeroController.HeroInPosition), __instance, method);
			UnsubscribeTracker(HeroController.SilentInstance, callback);
		}
		return false;
	}

	private static void SubscribeTracker(HeroController hero, HeroController.HeroInPosition callback)
	{
		if (callback.Target is TrackTriggerObjects key)
		{
			LocalSession? active = LocalSession.Active;
			if (active != null && active.Bound)
			{
				if (TrackerSubscriptions.TryGetValue(key, out TrackerSubscription value))
				{
					value.Hero.heroInPosition -= callback;
				}
				TrackerSubscriptions.Remove(key);
				TrackerSubscriptions.Add(key, new TrackerSubscription(hero));
			}
		}
		hero.heroInPosition += callback;
	}

	private static void UnsubscribeTracker(HeroController? hero, HeroController.HeroInPosition callback)
	{
		if (callback.Target is TrackTriggerObjects key && TrackerSubscriptions.TryGetValue(key, out TrackerSubscription value))
		{
			TrackerSubscriptions.Remove(key);
			hero = value.Hero;
		}
		if ((object)hero != null)
		{
			hero.heroInPosition -= callback;
		}
	}

	private static IEnumerable<CodeInstruction> TrackerSubscriptionTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		int count = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			MethodInfo methodInfo = instruction.operand as MethodInfo;
			bool flag = (object)methodInfo != null && methodInfo.DeclaringType == typeof(HeroController);
			if (flag)
			{
				string name = methodInfo.Name;
				bool flag2 = ((name == "add_heroInPosition" || name == "remove_heroInPosition") ? true : false);
				flag = flag2;
			}
			if (flag)
			{
				count++;
				yield return new CodeInstruction(instruction)
				{
					opcode = OpCodes.Call,
					operand = Callback(methodInfo.Name.StartsWith("add_", StringComparison.Ordinal) ? "SubscribeTracker" : "UnsubscribeTracker")
				};
			}
			else
			{
				yield return instruction;
			}
		}
		if (count != 1)
		{
			throw new InvalidOperationException("The native trigger subscription changed.");
		}
	}

	private static void SetUiNavigation(EventSystem? events, bool value)
	{
		if ((bool)events)
		{
			events.sendNavigationEvents = value;
		}
	}

	private static void SetUiMouse(UIManager? manager, bool value)
	{
		if ((bool)manager && (bool)manager.inputModule)
		{
			manager.inputModule.allowMouseInput = value;
		}
	}

	private static IEnumerable<CodeInstruction> SafeUiInputTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		int navigation = 0;
		int mouse = 0;
		CodeInstruction[] rows = instructions.ToArray();
		for (int i = 0; i < rows.Length; i++)
		{
			CodeInstruction codeInstruction = rows[i];
			if (codeInstruction.operand is MethodInfo methodInfo && methodInfo.DeclaringType == typeof(EventSystem) && methodInfo.Name == "set_sendNavigationEvents")
			{
				navigation++;
				yield return new CodeInstruction(codeInstruction)
				{
					opcode = OpCodes.Call,
					operand = Callback("SetUiNavigation")
				};
			}
			else if (codeInstruction.operand is FieldInfo fieldInfo && fieldInfo.DeclaringType == typeof(UIManager) && fieldInfo.Name == "inputModule" && i + 2 < rows.Length && rows[i + 2].opcode == OpCodes.Stfld && rows[i + 2].operand is FieldInfo { Name: "allowMouseInput" })
			{
				yield return new CodeInstruction(codeInstruction)
				{
					opcode = OpCodes.Nop,
					operand = null
				};
				int num = i + 1;
				i = num;
				yield return rows[num];
				num = i + 1;
				i = num;
				yield return new CodeInstruction(rows[num])
				{
					opcode = OpCodes.Call,
					operand = Callback("SetUiMouse")
				};
				mouse++;
			}
			else
			{
				yield return codeInstruction;
			}
		}
		if (navigation != 1 || mouse != 1)
		{
			throw new InvalidOperationException("The native UI input toggle changed.");
		}
	}

	private static bool FsmPulsePrefix(Fsm __instance, MethodBase __originalMethod, out FsmPulse __state)
	{
		LocalSession? active = LocalSession.Active;
		__state = new FsmPulse(default, -1);
		if (active == null || !active.Bound)
		{
			return true;
		}
		int stackCount = FsmExecutionStack.StackCount;
		__state = new FsmPulse(default, stackCount);
		MonoBehaviour owner = __instance.Owner;
		if ((object)owner != null && !owner)
		{
			return false;
		}
		bool result = ScopePrefix(__instance, __originalMethod, out var __state2);
		__state = new FsmPulse(__state2, stackCount);
		return result;
	}

	internal static void RestoreFsmStack(int previousDepth)
	{
		if (previousDepth >= 0)
		{
			while (FsmExecutionStack.StackCount > previousDepth)
			{
				FsmExecutionStack.PopFsm();
			}
		}
	}

	private static Exception? FsmPulseFinalizer(Fsm __instance, Exception? __exception, FsmPulse __state)
	{
		try
		{
			if (__exception != null)
			{
				RestoreFsmStack(__state.StackDepth);
				LocalSession active = LocalSession.Active;
				if (active != null)
				{
					GameplayTrace? trace = active.Trace;
					if (trace != null)
					{
						PlayerSlot? current = active.Context.Current;
						trace.RecordLimited("fsm-failure", (current != null) ? (current.Index + 1) : 0, __instance.Name ?? "unknown", (__instance.Name ?? "unknown") + " / " + __instance.ActiveStateName + " " + __exception);
					}
				}
			}
		}
		finally
		{
			__state.Lease.Dispose();
		}
		return __exception;
	}

	private void InstallOrdinaryShop()
	{
		Named(typeof(ShopMenuStock), "DisplayCurrencyCounters", "StockShowPrefix", null, "StockViewFinalizer");
		Named(typeof(ShopMenuStock), "HideCurrencyCounters", "StockHidePrefix", null, "StockViewFinalizer");
		Named(typeof(ShopSubItemSelection), "SetItem", "StockItemPrefix", null, "StockViewFinalizer");
		Named(typeof(ShopSubItemSelection), "Update", "StockUpdatePrefix", null, "StockViewFinalizer");
		Named(typeof(ShopSubItemSelection), "OnEnable", null, "StockEnabledPostfix");
	}

	private static void ShopGetterPrefix()
	{
		LocalSession active = LocalSession.Active;
		if (active != null && active.Bound)
		{
			ShopMenuStock shopMenuStock = ExistingShop.Get();
			if ((bool)shopMenuStock)
			{
				active.InteractionRouting.CaptureShop(FsmOrigins.ExecutingMachine, shopMenuStock);
			}
		}
	}

	private static void ShopGetterPostfix(GameObject __result)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && active.Bound && (bool)__result && __result.TryGetComponent<ShopMenuStock>(out var component))
		{
			active.InteractionRouting.CaptureShop(FsmOrigins.ExecutingMachine, component);
		}
	}

	private static void ShopObjectPrefix(GetShopObject __instance)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && active.Bound)
		{
			ShopMenuStock shopMenuStock = ExistingShop.Get();
			if ((bool)shopMenuStock)
			{
				active.InteractionRouting.CaptureShop(__instance.Fsm, shopMenuStock);
			}
		}
	}

	private static void ShopObjectPostfix(GetShopObject __instance)
	{
		LocalSession active = LocalSession.Active;
		GameObject gameObject = __instance.StoreObject?.Value;
		if (active != null && active.Bound && (bool)gameObject && gameObject.TryGetComponent<ShopMenuStock>(out var component))
		{
			active.InteractionRouting.CaptureShop(__instance.Fsm, component);
		}
	}

	private static bool StockShowPrefix(ShopMenuStock __instance, out StockScope __state)
	{
		LocalSession active = LocalSession.Active;
		PartyInteractionRouting partyInteractionRouting = active?.InteractionRouting;
		PartyInteractionRouting.StockView view = partyInteractionRouting?.OpenStockView(__instance, __instance, null, () => (bool)__instance && __instance.isActiveAndEnabled, () =>
		{
			__instance.HideCurrencyCounters();
		});
		return EnterStockScope(__instance, active, partyInteractionRouting, view, out __state);
	}

	private static bool StockItemPrefix(ShopSubItemSelection __instance, GameObject itemObj, out StockScope __state)
	{
		LocalSession active = LocalSession.Active;
		PartyInteractionRouting partyInteractionRouting = active?.InteractionRouting;
		PartyInteractionRouting.StockView view = null;
		ShopMenuStock shopMenuStock = partyInteractionRouting?.CapturedStock;
		if ((bool)shopMenuStock && (bool)itemObj && itemObj.TryGetComponent<ShopItemStats>(out var component) && HasStockItem(shopMenuStock, component))
		{
			PlayMakerFSM playMakerFSM = StockList.Get(__instance);
			view = partyInteractionRouting.OpenStockView(shopMenuStock, __instance, playMakerFSM ? playMakerFSM.Fsm : null, () => (bool)__instance && __instance.isActiveAndEnabled, () =>
			{
				__instance.gameObject.SetActive(value: false);
			});
		}
		return EnterStockScope(__instance, active, partyInteractionRouting, view, out __state);
	}

	internal static bool HasStockItem(ShopMenuStock stock, ShopItemStats item)
	{
		List<ShopItemStats> list = AvailableStock.Get(stock);
		if (list == null)
		{
			return false;
		}
		foreach (ShopItemStats item2 in list)
		{
			if ((object)item2 == item)
			{
				return true;
			}
		}
		return false;
	}

	private static bool EnterStockScope(Component reader, LocalSession? s, PartyInteractionRouting? routing, PartyInteractionRouting.StockView? view, out StockScope state)
	{
		if (s != null && view != null)
		{
			try
			{
				state = new StockScope(s.Context.Enter(view.Player), routing, view);
				return true;
			}
			catch
			{
				routing.CloseStockView(view);
				throw;
			}
		}
		bool result = InventoryScopePrefix(reader, out var __state);
		state = new StockScope(__state);
		return result;
	}

	private static bool StockHidePrefix(ShopMenuStock __instance, out StockScope __state)
	{
		LocalSession active = LocalSession.Active;
		PartyInteractionRouting partyInteractionRouting = active?.InteractionRouting;
		PartyInteractionRouting.StockView stockView = partyInteractionRouting?.CurrentStockView(__instance);
		if (active != null && stockView != null)
		{
			__state = new StockScope(active.Context.Enter(stockView.Player), partyInteractionRouting, stockView, closing: true);
			return true;
		}
		bool result = InventoryScopePrefix(__instance, out var __state2);
		__state = new StockScope(__state2);
		return result;
	}

	private static bool StockUpdatePrefix(ShopSubItemSelection __instance, out StockScope __state)
	{
		LocalSession active = LocalSession.Active;
		PartyInteractionRouting partyInteractionRouting = active?.InteractionRouting;
		PartyInteractionRouting.StockView stockView = partyInteractionRouting?.CurrentStockView(__instance);
		if (active != null && stockView != null && StockCloseTimer.Get(__instance) > 0f)
		{
			__state = new StockScope(active.Context.Enter(stockView.Player), partyInteractionRouting, stockView, closing: true);
			return true;
		}
		bool result = InventoryInputScopePrefix(__instance, out var __state2);
		__state = new StockScope(__state2, partyInteractionRouting, stockView);
		return result;
	}

	private static Exception? StockViewFinalizer(Exception? __exception, StockScope __state)
	{
		try
		{
			PartyInteractionRouting.StockView view = __state.View;
			if (view != null && (__exception != null || (__state.Closing && (!(view.Reader is ShopSubItemSelection instance) || StockCloseTimer.Get(instance) <= 0f))))
			{
				__state.Routing.CloseStockView(view);
			}
		}
		finally
		{
			ScopeFinalizer(__exception, __state.Lease);
		}
		return __exception;
	}

	private static void StockEnabledPostfix(ShopSubItemSelection __instance)
	{
		PartyInteractionRouting partyInteractionRouting = LocalSession.Active?.InteractionRouting;
		PartyInteractionRouting.StockView stockView = partyInteractionRouting?.CurrentStockView(__instance);
		if (stockView != null)
		{
			partyInteractionRouting.CloseStockView(stockView);
		}
	}

	private static bool InteractionPaneStartPrefix(InventoryPaneBase __instance, out NativeContext.Lease __state)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && active.Bound)
		{
			List<object> list = new List<object>();
			Component[] componentsInChildren = __instance.GetComponentsInChildren<Component>(includeInactive: true);
			foreach (Component component in componentsInChildren)
			{
				list.Add(component);
				if (component is PlayMakerFSM playMakerFSM)
				{
					list.Add(playMakerFSM.Fsm);
				}
			}
			if (__instance is InventoryPaneStandalone && FieldAccess.Field(typeof(InventoryPaneStandalone), "paneInput").GetValue(__instance) is InventoryPaneInput inventoryPaneInput && (bool)inventoryPaneInput)
			{
				list.Add(inventoryPaneInput);
			}
			active.InteractionRouting.PaneOpened(__instance, FsmOrigins.ExecutingMachine, list);
		}
		return InventoryScopePrefix(__instance, out __state);
	}

	private static bool InteractionPaneEndPrefix(InventoryPaneBase __instance, out NativeContext.Lease __state)
	{
		LocalSession active = LocalSession.Active;
		if (__instance is InventoryPaneStandalone pane)
		{
			TravelMenus.Activation activation = active?.Transports?.Menus.PaneOwner(pane);
			if (activation != null && !activation.BeginPaneClose())
			{
				__state = default;
				return false;
			}
		}
		bool flag = InventoryScopePrefix(__instance, out __state);
		if (flag)
		{
			active?.InteractionRouting.PaneClosed(__instance);
		}
		return flag;
	}

	private static void SimpleShopStockPostfix(SimpleShopMenu __instance)
	{
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound)
		{
			return;
		}
		Fsm executingMachine = FsmOrigins.ExecutingMachine;
		active.InteractionRouting.CaptureMenu(executingMachine, __instance.gameObject);
		string[] array = new string[2] { "pane", "confirmList" };
		foreach (string name in array)
		{
			if (FieldAccess.Field(typeof(SimpleShopMenu), name).GetValue(__instance) is Component component && (bool)component)
			{
				active.InteractionRouting.CaptureMenu(executingMachine, component.gameObject);
			}
		}
	}

	private static void SlideAcquiredControl(SlideSurface surface)
	{
		NativeSession()?.Slides?.Observe(surface, control: true);
	}

	private static void SlideAcquiredAnimation(SlideSurface surface)
	{
		NativeSession()?.Slides?.Observe(surface, control: false);
	}

	internal static IEnumerable<CodeInstruction> SlideAcquireTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		int controls = 0;
		int animations = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			CodeInstruction next = new CodeInstruction(instruction);
			yield return next;
			if (!(next.operand is MethodInfo methodInfo) || methodInfo.DeclaringType != typeof(HeroController))
			{
				continue;
			}
			string text;
			if (methodInfo.Name == "RelinquishControl")
			{
				text = "SlideAcquiredControl";
			}
			else
			{
				text = ((methodInfo.Name == "StopAnimationControl") ? "SlideAcquiredAnimation" : null);
			}
			if (text == null)
			{
				continue;
			}
			if (methodInfo.GetParameters().Length != 0)
			{
				throw new InvalidOperationException("Native slope acquisition signature changed.");
			}
			if (methodInfo.Name == "RelinquishControl")
			{
				controls++;
			}
			else
			{
				animations++;
			}
			CodeInstruction observe = new CodeInstruction(OpCodes.Call, Callback(text));
			for (int num = next.blocks.Count - 1; num >= 0; num--)
			{
				if (next.blocks[num].blockType == ExceptionBlockType.EndExceptionBlock)
				{
					observe.blocks.Insert(0, next.blocks[num]);
					next.blocks.RemoveAt(num);
				}
			}
			yield return new CodeInstruction(OpCodes.Ldarg_0);
			yield return observe;
		}
		if (controls != 1 || animations != 1)
		{
			throw new InvalidOperationException("Native slope acquisition count changed: " + controls + "/" + animations);
		}
	}

	private static bool SlideRelease(SlideSurface surface, SlideReleaseKind kind)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && active.Bound && active.Slides != null)
		{
			return active.Slides.AllowRelease(surface, kind);
		}
		return true;
	}

	private static void SlideRegain(HeroController hero, SlideSurface surface)
	{
		if ((bool)hero && SlideRelease(surface, SlideReleaseKind.Control))
		{
			hero.RegainControl();
		}
	}

	private static void SlideAnimate(HeroController hero, SlideSurface surface)
	{
		if ((bool)hero && SlideRelease(surface, SlideReleaseKind.Animation))
		{
			hero.StartAnimationControl();
		}
	}

	private static void SlideGravity(HeroController hero, bool enabled, SlideSurface surface)
	{
		if ((bool)hero && SlideRelease(surface, SlideReleaseKind.Gravity))
		{
			hero.AffectedByGravity(enabled);
		}
	}

	private static void SlideCollider(Behaviour collider, bool enabled, SlideSurface surface)
	{
		if ((bool)collider && SlideRelease(surface, SlideReleaseKind.Collider))
		{
			collider.enabled = enabled;
		}
	}

	internal static IEnumerable<CodeInstruction> SlideCancelTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		int controls = 0;
		int animations = 0;
		int gravity = 0;
		int colliders = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			string text = null;
			if (instruction.operand is MethodInfo methodInfo)
			{
				if (methodInfo.DeclaringType == typeof(HeroController) && methodInfo.Name == "RegainControl" && methodInfo.GetParameters().Length == 0)
				{
					text = "SlideRegain";
					controls++;
				}
				else if (methodInfo.DeclaringType == typeof(HeroController) && methodInfo.Name == "StartAnimationControl" && methodInfo.GetParameters().Length == 0)
				{
					text = "SlideAnimate";
					animations++;
				}
				else if (methodInfo.DeclaringType == typeof(HeroController) && methodInfo.Name == "AffectedByGravity" && methodInfo.GetParameters().Length == 1 && methodInfo.GetParameters()[0].ParameterType == typeof(bool))
				{
					text = "SlideGravity";
					gravity++;
				}
				else if (methodInfo.DeclaringType == typeof(Behaviour) && methodInfo.Name == "set_enabled")
				{
					text = "SlideCollider";
					colliders++;
				}
			}
			if (text == null)
			{
				yield return new CodeInstruction(instruction);
				continue;
			}
			CodeInstruction codeInstruction = new CodeInstruction(instruction)
			{
				opcode = OpCodes.Ldarg_0,
				operand = null
			};
			codeInstruction.blocks.Clear();
			CodeInstruction call = new CodeInstruction(OpCodes.Call, Callback(text));
			foreach (ExceptionBlock block in instruction.blocks)
			{
				if (block.blockType == ExceptionBlockType.EndExceptionBlock)
				{
					call.blocks.Add(block);
				}
				else
				{
					codeInstruction.blocks.Add(block);
				}
			}
			yield return codeInstruction;
			yield return call;
		}
		if (controls != 1 || animations != 1 || gravity != 1 || colliders != 1)
		{
			throw new InvalidOperationException("Native slope release count changed: " + controls + "/" + animations + "/" + gravity + "/" + colliders);
		}
	}

	private void InstallSurfaceEffects()
	{
		Named(typeof(SurfaceWaterRegion), "SetSpawnedGameObjectColorsTemp", "WaterTintPrefix");
		Patch(typeof(SurfaceWaterRegion).GetMethod("DoSplashHeroOut", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), null, null, null, "WaterExitEffectsTranspiler");
	}

	private static void WaterTintPrefix(List<GameObject> __0)
	{
		LocalSession localSession = NativeSession();
		if (localSession != null && localSession.Count >= 2)
		{
			__0.RemoveAll((GameObject effect) => !effect);
		}
	}

	private static void WaterPlayExitEffect(SurfaceWaterRegion region, Transform actor, Vector2 offset)
	{
		LocalSession localSession = NativeSession();
		try
		{
			WaterExitEffect.Play(region, actor, offset);
		}
		catch (NullReferenceException) when (localSession != null && localSession.Count >= 2 && localSession.Resolve(actor) != null)
		{
			localSession.ReportFlow("water", "skipped missing exit splash in " + region.name);
		}
	}

	internal static IEnumerable<CodeInstruction> WaterExitEffectsTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		List<CodeInstruction> list = new List<CodeInstruction>();
		int num = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (!instruction.Calls(WaterExitEffect.Method))
			{
				list.Add(instruction);
				continue;
			}
			list.Add(new CodeInstruction(instruction)
			{
				opcode = OpCodes.Call,
				operand = Callback("WaterPlayExitEffect")
			});
			num++;
		}
		if (num != 1)
		{
			throw new InvalidOperationException("Native water exit effect call changed: " + num);
		}
		return list;
	}

	private void InstallToolEffects()
	{
		Type[] array = new Type[4]
		{
			typeof(ToolPin),
			typeof(ToolRing),
			typeof(ToolBoomerang),
			typeof(ClockworkHatchlingDummy)
		};
		foreach (Type type in array)
		{
			Named(type, "CheckPoison", "ToolEffectPrefix", null, "ScopeFinalizer");
		}
		string[] array2 = new string[3] { "RecordPoisonStatus", "CheckPoison", "OnEquippedStateChanged" };
		foreach (string name in array2)
		{
			Named(typeof(ClockworkHatchling), name, "ToolEffectPrefix", null, "ScopeFinalizer");
		}
		array = new Type[2]
		{
			typeof(SimpleProjectile),
			typeof(PoisonPouchEventCaller)
		};
		foreach (Type type2 in array)
		{
			Named(type2, "OnEnable", "ToolEffectPrefix", null, "ScopeFinalizer");
		}
		Patch(typeof(PoisonTintBase).GetMethod("UpdatePoison", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null), "ToolEffectPrefix", null, "ScopeFinalizer");
		Patch(typeof(DamageEnemies).GetProperty("PoisonDamageTicks", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetMethod, "ToolEffectPrefix", null, "ScopeFinalizer");
		array2 = new string[3] { "<Awake>b__17_0", "SetElement", "Update" };
		foreach (string name2 in array2)
		{
			Named(typeof(HeroNailImbuement), name2, "ToolEffectPrefix", null, "ScopeFinalizer");
		}
		array = new Type[2]
		{
			typeof(ScreenFlashLifeblood),
			typeof(CheckIfToolEquipped)
		};
		foreach (Type type3 in array)
		{
			MethodInfo method = ((type3 == typeof(ScreenFlashLifeblood)) ? type3.GetMethod("OnEnter", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) : type3.GetProperty("IsTrue", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetMethod);
			Patch(method, "EffectActionPrefix", null, "EffectFinalizer");
		}
	}

	private static bool ToolEffectPrefix(Component __instance, out NativeContext.Lease __state)
	{
		__state = default;
		LocalSession localSession = NativeSession();
		if (localSession == null || !__instance)
		{
			return true;
		}
		PlayerSlot playerSlot = ToolEffectOwner(spawning > 0, localSession.Context.IsTargetSelection, localSession.Context.Current, localSession.Resolve(__instance));
		if (playerSlot == null)
		{
			return !localSession.RetiredSource(__instance.gameObject);
		}
		__state = localSession.Context.Enter(playerSlot);
		return true;
	}

	internal static PlayerSlot? ToolEffectOwner(bool activating, bool targetSelection, PlayerSlot? source, PlayerSlot? owner)
	{
		if (!activating || targetSelection)
		{
			return owner;
		}
		return source ?? owner;
	}

	private static void ToolUnlockPrefix(ref Action? afterTutorialMsg, out ToolUnlockScope __state)
	{
		LocalSession localSession = NativeSession();
		PlayerSlot playerSlot = localSession?.Context.Current;
		ToolUnlockOrigin toolUnlockOrigin = ((localSession != null && localSession.Bound && !localSession.Context.IsTargetSelection && playerSlot != null && playerSlot.Index > 0) ? new ToolUnlockOrigin(localSession, playerSlot) : null);
		if (toolUnlockOrigin != null && afterTutorialMsg != null)
		{
			afterTutorialMsg = toolUnlockOrigin.Bind(afterTutorialMsg);
		}
		__state = new ToolUnlockScope(NativeHooks.toolUnlockOrigin, localSession?.Context.Enter(localSession.Primary) ?? default(NativeContext.Lease));
		NativeHooks.toolUnlockOrigin = toolUnlockOrigin;
	}

	private static Exception? ToolUnlockFinalizer(Exception? __exception, ToolUnlockScope __state)
	{
		toolUnlockOrigin = __state.Previous;
		return ScopeFinalizer(__exception, __state.World);
	}

	private static void ToolTutorialForBuyer(ToolItem tool, Action? completion)
	{
		DispatchToolTutorial(tool, completion, ToolTutorialMsg.Spawn);
	}

	internal static void DispatchToolTutorial(ToolItem tool, Action? completion, Action<ToolItem, Action?> spawn)
	{
		ToolUnlockOrigin origin = toolUnlockOrigin;
		if (origin == null)
		{
			spawn(tool, completion);
		}
		else
		{
			if (!origin.Current)
			{
				return;
			}
			LocalSession session = origin.Session;
			using (session.Context.Enter(origin.Buyer))
			{
				bool completed = false;
				spawn(tool, (completion == null) ? null : ((Action)(() =>
				{
					if (completed || !origin.Current)
					{
						return;
					}
					completed = true;
					using (session.Context.Enter(session.Primary))
					{
						completion();
					}
				})));
			}
		}
	}

	private static IEnumerable<CodeInstruction> ToolUnlockTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		MethodInfo method = typeof(ToolTutorialMsg).GetMethod("Spawn", new Type[2]
		{
			typeof(ToolItem),
			typeof(Action)
		});
		List<CodeInstruction> list = new List<CodeInstruction>();
		int num = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (instruction.Calls(method))
			{
				list.Add(new CodeInstruction(instruction)
				{
					opcode = OpCodes.Call,
					operand = Callback("ToolTutorialForBuyer")
				});
				num++;
			}
			else
			{
				list.Add(instruction);
			}
		}
		if (num != 1)
		{
			throw new InvalidOperationException("Native tool tutorial call changed: " + num);
		}
		return list;
	}

	private void InstallTransitionLifetimes()
	{
		Named(typeof(Fsm), "ProcessEvent", "DoorFadeEventPrefix");
		Named(typeof(Fsm), "SetState", "DoorFadeStatePrefix");
		Named(typeof(InteractableBase), "Deactivate", "DoorSourcePrefix", null, "ScopeFinalizer");
		Patch(typeof(InteractableBase).GetProperty("IsDisabled", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetMethod, "DoorSourceChangedPrefix");
		Named(typeof(TransitionPoint), "EnterDoorSequence", "DoorScopePrefix", "DoorRoutinePostfix", "DoorScopeFinalizer");
		Named(typeof(TransitionPointDoorAnim), "DoorEnterAnimRoutine", "DoorAnimationPrefix", "DoorAnimationPostfix", "DoorScopeFinalizer");
		BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		Patch(typeof(TransitionPoint).GetMethod("OnDisable", flags), "DoorDisablePrefix", null, "DoorScopeFinalizer", "DoorDisableTranspiler");
		Patch(typeof(TransitionPoint).GetMethod("DoSceneTransition", flags), "DoorScenePrefix", null, "DoorScopeFinalizer", "DoorSceneTranspiler");
		Type type = typeof(TransitionPoint).GetNestedTypes(BindingFlags.NonPublic).Single((Type t) => t.Name.StartsWith("<EnterDoorSequence>", StringComparison.Ordinal));
		Patch(type.GetMethod("MoveNext", flags), null, null, null, "DoorMoveTranspiler");
		Type type2 = typeof(TransitionPoint).GetNestedTypes(BindingFlags.NonPublic).Single((Type t) => t.GetMethods(flags).Any((MethodInfo m) => m.Name == "<DoSceneTransition>b__1"));
		Patch(type2.GetMethod("<DoSceneTransition>b__1", flags), null, null, null, "DoorCompletionTranspiler");
	}

	private static Exception? BeginTransitionFinalizer(GameManager __instance, Exception? __exception, NativeContext.Lease __state)
	{
		try
		{
			if (__exception != null)
			{
				TransitionLifetimes.RejectUnstartedWorld(__instance);
			}
		}
		catch (Exception cleanup)
		{
			__exception = RoutineErrors.Join("Door world start cleanup failed.", __exception, cleanup);
		}
		return ScopeFinalizer(__exception, __state);
	}

	private static void DoorScopePrefix(TransitionPoint __instance, out TransitionLifetimes.Scope __state)
	{
		__state = TransitionLifetimes.Enter(__instance);
	}

	private static void DoorDisablePrefix(TransitionPoint __instance, out TransitionLifetimes.Scope __state)
	{
		__state = TransitionLifetimes.Enter(__instance, disabling: true);
	}

	private static void DoorScenePrefix(TransitionPoint __instance, ref bool doFade, out TransitionLifetimes.Scope __state)
	{
		__state = TransitionLifetimes.Enter(__instance);
		try
		{
			TransitionLifetimes.PrepareScene(ref doFade);
		}
		catch
		{
			__state.Dispose();
			throw;
		}
	}

	private static Exception? DoorScopeFinalizer(Exception? __exception, TransitionLifetimes.Scope __state)
	{
		try
		{
			__state?.Dispose();
		}
		catch (Exception cleanup)
		{
			return RoutineErrors.Join("Native door callback cleanup failed.", __exception, cleanup);
		}
		return __exception;
	}

	private static void DoorRoutinePostfix(TransitionPoint __instance, ref IEnumerator __result)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && __result != null)
		{
			__result = active.Transitions.Lifetimes.Wrap(__instance, __result);
		}
	}

	private static void DoorAnimationPrefix(TransitionPointDoorAnim __instance, out TransitionLifetimes.Scope __state)
	{
		__state = TransitionLifetimes.EnterAnimation(__instance);
	}

	private static void DoorAnimationPostfix(TransitionPointDoorAnim __instance, ref IEnumerator __result)
	{
		if (LocalSession.Active != null && __result != null)
		{
			__result = TransitionLifetimes.WrapAnimation(__instance, __result);
		}
	}

	private static HeroController? DoorCleanupHero(TransitionPoint source)
	{
		return TransitionLifetimes.CleanupHero(source);
	}

	private static void DoorFadeEventPrefix(Fsm __instance, FsmEvent fsmEvent)
	{
		TransitionLifetimes.ObserveFade(__instance, fsmEvent);
	}

	private static void DoorFadeStatePrefix(Fsm __instance)
	{
		TransitionLifetimes.ObserveFadeState(__instance);
	}

	private static bool DoorSourcePrefix(InteractableBase __instance, MethodBase __originalMethod, out NativeContext.Lease __state)
	{
		TransitionLifetimes.SourceChanged(__instance);
		__state = default;
		LocalSession active = LocalSession.Active;
		if (__instance is TransitionPoint transitionPoint && TransitionLifetimes.Known(transitionPoint))
		{
			PlayerSlot playerSlot = active?.Transitions?.Lifetimes.For(transitionPoint);
			if (playerSlot == null)
			{
				return false;
			}
			__state = active.Context.Enter(playerSlot);
			return true;
		}
		return ScopePrefix(__instance, __originalMethod, out __state);
	}

	private static void DoorSourceChangedPrefix(InteractableBase __instance)
	{
		TransitionLifetimes.SourceChanged(__instance);
	}

	internal static IEnumerable<CodeInstruction> DoorDisableTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		int count = 0;
		foreach (CodeInstruction row in instructions)
		{
			if (row.Calls(typeof(HeroController).GetProperty("instance").GetMethod))
			{
				CodeInstruction codeInstruction = new CodeInstruction(row)
				{
					opcode = OpCodes.Ldarg_0,
					operand = null
				};
				codeInstruction.blocks.Clear();
				yield return codeInstruction;
				CodeInstruction codeInstruction2 = new CodeInstruction(OpCodes.Call, Callback("DoorCleanupHero"));
				codeInstruction2.blocks.AddRange(row.blocks);
				yield return codeInstruction2;
				count++;
			}
			else
			{
				yield return row;
			}
		}
		if (count != 1)
		{
			throw new InvalidOperationException("Door OnDisable hero lookup changed.");
		}
	}

	internal static IEnumerable<CodeInstruction> DoorMoveTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		Dictionary<MethodInfo, string> targets = new Dictionary<MethodInfo, string>
		{
			[typeof(InteractableBase).GetMethod("DisableInteraction", BindingFlags.Instance | BindingFlags.NonPublic)] = "Disable",
			[typeof(HeroController).GetMethod("RelinquishControl", Type.EmptyTypes)] = "Relinquish",
			[typeof(HeroController).GetMethod("IgnoreInput", Type.EmptyTypes)] = "IgnoredInput",
			[typeof(HeroController).GetMethod("StopAnimationControl", Type.EmptyTypes)] = "StopAnimation",
			[typeof(HeroController).GetMethod("StartAnimationControl", Type.EmptyTypes)] = "StartAnimation",
			[typeof(HeroController).GetProperty("ForceWalkingSound").SetMethod] = "Walking"
		};
		int count = 0;
		int presentation = 0;
		int enterEvent = 0;
		FieldInfo fieldInfo = default;
		foreach (CodeInstruction instruction in instructions)
		{
			if (instruction.Calls(typeof(UnityEvent).GetMethod("Invoke", Type.EmptyTypes)))
			{
				yield return new CodeInstruction(instruction)
				{
					opcode = OpCodes.Call,
					operand = typeof(TransitionLifetimes).GetMethod("InvokeEnterEvent", BindingFlags.Static | BindingFlags.NonPublic)
				};
				enterEvent++;
				continue;
			}
			if (instruction.Calls(typeof(PlayMakerFSM).GetMethod("SendEvent", new Type[1] { typeof(string) })))
			{
				yield return new CodeInstruction(instruction)
				{
					opcode = OpCodes.Call,
					operand = typeof(TransitionLifetimes).GetMethod("SceneFade", BindingFlags.Static | BindingFlags.NonPublic)
				};
				presentation++;
				continue;
			}
			if (instruction.Calls(typeof(InteractableBase).GetMethod("Deactivate", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)))
			{
				yield return new CodeInstruction(instruction)
				{
					opcode = OpCodes.Call,
					operand = typeof(TransitionLifetimes).GetMethod("Deactivate", BindingFlags.Static | BindingFlags.NonPublic)
				};
				presentation++;
				continue;
			}
			if (instruction.operand is MethodInfo key && targets.TryGetValue(key, out string value))
			{
				yield return new CodeInstruction(instruction)
				{
					opcode = OpCodes.Call,
					operand = typeof(TransitionLifetimes).GetMethod(value, BindingFlags.Static | BindingFlags.NonPublic)
				};
				count++;
				continue;
			}
			int num;
			if (instruction.opcode == OpCodes.Stfld)
			{
				fieldInfo = instruction.operand as FieldInfo;
				if ((object)fieldInfo != null)
				{
					num = ((fieldInfo.DeclaringType == typeof(PlayerData)) ? 1 : 0);
					goto IL_03c2;
				}
			}
			num = 0;
			goto IL_03c2;
			IL_03c2:
			bool flag = (byte)num != 0;
			if (flag)
			{
				string name = fieldInfo.Name;
				bool flag2 = ((name == "disablePause" || name == "isInvincible") ? true : false);
				flag = flag2;
			}
			if (flag)
			{
				yield return new CodeInstruction(instruction)
				{
					opcode = OpCodes.Call,
					operand = typeof(TransitionLifetimes).GetMethod((fieldInfo.Name == "disablePause") ? "Pause" : "Invincible", BindingFlags.Static | BindingFlags.NonPublic)
				};
				count++;
			}
			else if (instruction.Calls(typeof(FSMUtility).GetMethod("SendEventToGameObject", new Type[3]
			{
				typeof(GameObject),
				typeof(string),
				typeof(bool)
			})))
			{
				yield return new CodeInstruction(instruction)
				{
					opcode = OpCodes.Call,
					operand = typeof(TransitionLifetimes).GetMethod("Send", BindingFlags.Static | BindingFlags.NonPublic)
				};
			}
			else
			{
				yield return instruction;
			}
		}
		if (count != 9)
		{
			throw new InvalidOperationException("Door native control/animation writes changed: " + count);
		}
		if (presentation != 2)
		{
			throw new InvalidOperationException("Door native fade/deactivation edges changed: " + presentation);
		}
		if (enterEvent != 1)
		{
			throw new InvalidOperationException("Door native enter event edge changed: " + enterEvent);
		}
	}

	internal static IEnumerable<CodeInstruction> DoorSceneTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		int count = 0;
		int readiness = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (instruction.Calls(typeof(EventBase).GetEvent("ReceivedEvent").AddMethod))
			{
				yield return new CodeInstruction(instruction)
				{
					opcode = OpCodes.Call,
					operand = typeof(TransitionLifetimes).GetMethod("Subscribe", BindingFlags.Static | BindingFlags.NonPublic)
				};
				count++;
				continue;
			}
			if (instruction.Calls(typeof(FSMUtility).GetMethod("SendEventToGameObject", new Type[3]
			{
				typeof(GameObject),
				typeof(string),
				typeof(bool)
			})))
			{
				yield return new CodeInstruction(instruction)
				{
					opcode = OpCodes.Call,
					operand = typeof(TransitionLifetimes).GetMethod("Send", BindingFlags.Static | BindingFlags.NonPublic)
				};
				continue;
			}
			if (instruction.opcode == OpCodes.Stfld)
			{
				object operand = instruction.operand;
				if (operand is FieldInfo { Name: "CanActivateFunc", DeclaringType: var declaringType } field && declaringType?.DeclaringType == typeof(TransitionPoint) && field.FieldType == typeof(Func<bool>))
				{
					yield return new CodeInstruction(instruction)
					{
						opcode = OpCodes.Call,
						operand = typeof(TransitionLifetimes).GetMethod("GuardSceneReadiness", BindingFlags.Static | BindingFlags.NonPublic)
					};
					yield return new CodeInstruction(OpCodes.Stfld, field);
					readiness++;
					continue;
				}
			}
			yield return instruction;
		}
		if (count != 1 || readiness != 1)
		{
			throw new InvalidOperationException("Door completion registration or readiness changed.");
		}
	}

	internal static IEnumerable<CodeInstruction> DoorCompletionTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		int count = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (instruction.Calls(typeof(HeroController).GetMethod("ResetSceneExitedStates", Type.EmptyTypes)))
			{
				yield return new CodeInstruction(instruction)
				{
					opcode = OpCodes.Call,
					operand = typeof(TransitionLifetimes).GetMethod("ResetExited", BindingFlags.Static | BindingFlags.NonPublic)
				};
				count++;
			}
			else
			{
				yield return instruction;
			}
		}
		if (count != 1)
		{
			throw new InvalidOperationException("Door completion hero reset changed.");
		}
	}

	private static bool TravelPaneFooterPrefix(InventoryPaneStandalone __instance, out TravelPaneScope __state)
	{
		__state = default;
		if (!InventoryScopePrefix(__instance, out var __state2))
		{
			return false;
		}
		try
		{
			__state = new TravelPaneScope(__state2, (LocalSession.Active?.Transports?.Menus.EnterPaneFooter(__instance)).GetValueOrDefault());
			return true;
		}
		catch
		{
			__state2.Dispose();
			throw;
		}
	}

	private static Exception? TravelPaneFooterFinalizer(Exception? __exception, TravelPaneScope __state)
	{
		try
		{
			__state.Footer.Finish();
		}
		catch (Exception ex)
		{
			__exception = ((__exception == null) ? ex : RoutineErrors.Join("Travel pane footer cleanup failed.", __exception, ex));
		}
		return ScopeFinalizer(__exception, __state.Lease);
	}

	private static bool TravelItemPrefix(UISelectionListItem __instance, MethodBase __originalMethod, out NativeContext.Lease __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active?.Transports == null)
		{
			return true;
		}
		TravelMenus.Activation activation = active.Transports?.Menus.Input(__instance);
		if (activation == null)
		{
			PartyTransports transports = active.Transports;
			if (transports != null && transports.Menus.KnownItemReader(__instance))
			{
				return false;
			}
			return InventoryScopePrefix(__instance, out __state);
		}
		if (!active.NativeStateCurrent)
		{
			return false;
		}
		if (!activation.SelectionAllowed(__originalMethod.Name == "Submit", __instance))
		{
			return false;
		}
		__state = active.Context.Enter(activation.Initiator);
		return true;
	}

	private void InstallUiMessages()
	{
		Patch(typeof(UIMsgProxy).GetMethod("SetIsInMsg", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), "UiMessageStatePrefix");
		Type[] array = new Type[2]
		{
			typeof(CollectableItemPickup),
			typeof(InventoryPaneInput)
		};
		foreach (Type type in array)
		{
			Patch(type.GetProperty((type == typeof(CollectableItemPickup)) ? "IsPickupPaused" : "IsInputBlocked", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).GetSetMethod(nonPublic: true), "UiMessageFlagPrefix");
		}
	}

	private static bool UiMessageStatePrefix(UIMsgProxy __instance, bool value)
	{
		return UiMessages.State(__instance, value);
	}

	private static void UiMessageFlagPrefix(MethodBase __originalMethod, ref bool value)
	{
		UiMessages.ForeignFlag(LocalSession.Active, __originalMethod.DeclaringType == typeof(CollectableItemPickup), ref value);
	}

	private static void BlockerTracePostfix(HeroController __instance, object blocker, MethodBase __originalMethod, bool __runOriginal)
	{
		if (__runOriginal)
		{
			UiMessages.Blocker(__instance, blocker, __originalMethod.Name == "AddInputBlocker");
		}
	}

	// ---- Process-lifetime, frame-sliced installation -------------------------------------------
	// Installing ~3400 Harmony patches costs ~2 ms each. Doing it in one frame when co-op binds (and
	// unpatching on exit to menu) froze the game for 10-20 s. Instead the hook plan is built once at
	// startup, applied a few patches per frame while the intro/title screen runs, and never removed.
	// Every callback is a no-op while LocalSession.Active is null, so live hooks outside a session
	// are inert. EnsureInstalled() flushes whatever is left if a save is entered before it finishes.
	private static NativeHooks? shared;

	private readonly Queue<KeyValuePair<MethodBase, Action>> deferred = new Queue<KeyValuePair<MethodBase, Action>>();

	private bool deferring;

	private int appliedCount;

	private int failedCount;

	private int sliceFrames;

	private double applyMilliseconds;

	private static BepInEx.Logging.ManualLogSource? hookLog;

	internal static bool StartupInstallStarted => shared != null;

	internal static int PendingCount => shared?.deferred.Count ?? 0;

	internal static string InstallStatus => (shared == null) ? "not started" : (shared.appliedCount + " applied, " + shared.deferred.Count + " pending, " + shared.failedCount + " failed");

	internal static void BeginStartupInstall(BepInEx.Logging.ManualLogSource log)
	{
		if (shared != null)
		{
			return;
		}
		hookLog = log;
		Stopwatch stopwatch = Stopwatch.StartNew();
		NativeHooks nativeHooks = new NativeHooks(null);
		nativeHooks.deferring = true;
		nativeHooks.Install();
		shared = nativeHooks;
		log.LogInfo("HOOKS planned " + nativeHooks.deferred.Count + " patches in " + stopwatch.ElapsedMilliseconds + " ms; applying in the background");
	}

	// Applies queued patches until the frame budget is spent.
	internal static void Step(double budgetMilliseconds)
	{
		NativeHooks nativeHooks = shared;
		if (nativeHooks == null || nativeHooks.deferred.Count == 0)
		{
			return;
		}
		nativeHooks.sliceFrames++;
		Stopwatch stopwatch = Stopwatch.StartNew();
		do
		{
			nativeHooks.ApplyNext();
		}
		while (nativeHooks.deferred.Count > 0 && stopwatch.Elapsed.TotalMilliseconds < budgetMilliseconds);
		nativeHooks.applyMilliseconds += stopwatch.Elapsed.TotalMilliseconds;
		if (nativeHooks.deferred.Count == 0)
		{
			nativeHooks.Finished("background");
		}
	}

	// Called when co-op binds: returns the process-wide hooks, finishing any queued patches now.
	internal static NativeHooks EnsureInstalled(LocalSession session)
	{
		NativeHooks nativeHooks = shared;
		if (nativeHooks == null)
		{
			nativeHooks = (shared = new NativeHooks(session));
			Stopwatch stopwatch = Stopwatch.StartNew();
			nativeHooks.Install();
			hookLog?.LogWarning("HOOKS startup install had not begun; installed " + nativeHooks.appliedCount + " patches synchronously in " + stopwatch.ElapsedMilliseconds + " ms");
			return nativeHooks;
		}
		if (nativeHooks.deferred.Count > 0)
		{
			int count = nativeHooks.deferred.Count;
			Stopwatch stopwatch2 = Stopwatch.StartNew();
			while (nativeHooks.deferred.Count > 0)
			{
				nativeHooks.ApplyNext();
			}
			nativeHooks.applyMilliseconds += stopwatch2.Elapsed.TotalMilliseconds;
			hookLog?.LogWarning("HOOKS save entered before background install finished; flushed " + count + " patches synchronously in " + stopwatch2.ElapsedMilliseconds + " ms (this is the load hitch)");
			nativeHooks.Finished("flush");
		}
		nativeHooks.deferring = false;
		return nativeHooks;
	}

	private void ApplyNext()
	{
		KeyValuePair<MethodBase, Action> keyValuePair = deferred.Dequeue();
		try
		{
			keyValuePair.Value();
			appliedCount++;
		}
		catch (Exception ex)
		{
			failedCount++;
			if (failedCount <= 20)
			{
				hookLog?.LogWarning("HOOKS failed to patch " + keyValuePair.Key?.DeclaringType?.FullName + "." + keyValuePair.Key?.Name + ": " + ex.GetBaseException().Message);
			}
		}
	}

	private void Finished(string how)
	{
		deferring = false;
		hookLog?.LogInfo("HOOKS install complete (" + how + "): " + appliedCount + " applied, " + failedCount + " failed, " + applyMilliseconds.ToString("0") + " ms of patching over " + sliceFrames + " frames");
	}

	private void Apply(MethodBase method, Action patch)
	{
		if (deferring)
		{
			deferred.Enqueue(new KeyValuePair<MethodBase, Action>(method, patch));
		}
		else
		{
			patch();
			appliedCount++;
		}
	}

	internal NativeHooks(LocalSession? s, bool planning = false)
	{
		this.s = s;
		this.planning = planning;
		if (!planning)
		{
			harmony = new Harmony("io.github.raulsb-code.silksonglocal8.actors");
		}
	}

	private static MethodInfo Callback(string name)
	{
		return typeof(NativeHooks).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic);
	}

	private void Patch(MethodBase method, string? prefix = null, string? postfix = null, string? finalizer = null, string? transpiler = null)
	{
		Validate(method, prefix, postfix, finalizer);
		if (transpiler != null && Callback(transpiler).ReturnType != typeof(IEnumerable<CodeInstruction>))
		{
			throw new InvalidOperationException("Changed inventory transpiler contract.");
		}
		if (!installed.Contains(method))
		{
			installed.Add(method);
			if (planning)
			{
				planned++;
				(plannedBindings ?? (plannedBindings = new Dictionary<MethodBase, string[]>()))[method] = new string[4]
				{
					prefix ?? "",
					postfix ?? "",
					finalizer ?? "",
					transpiler ?? ""
				};
			}
			else
			{
				Harmony h = harmony;
				Apply(method, () =>
				{
					h.Patch(method, (prefix == null) ? null : new HarmonyMethod(Callback(prefix)), (postfix == null) ? null : new HarmonyMethod(Callback(postfix)), (transpiler == null) ? null : new HarmonyMethod(Callback(transpiler)), (finalizer == null) ? null : new HarmonyMethod(Callback(finalizer)), null);
				});
			}
		}
	}

	private static void Validate(MethodBase method, string? prefix, string? postfix, string? finalizer)
	{
		if (method == null)
		{
			throw new MissingMethodException("Null native hook target.");
		}
		Type type = ((prefix == null) ? null : Callback(prefix).GetParameters().FirstOrDefault((ParameterInfo p) => p.Name == "__state")?.ParameterType);
		if ((object)type != null && type.IsByRef)
		{
			type = type.GetElementType();
		}
		string[] array = new string[3] { prefix, postfix, finalizer };
		foreach (string text in array)
		{
			if (text == null)
			{
				continue;
			}
			MethodInfo methodInfo = Callback(text);
			if (methodInfo == null)
			{
				throw new MissingMethodException(typeof(NativeHooks).FullName, text);
			}
			ParameterInfo[] parameters = methodInfo.GetParameters();
			foreach (ParameterInfo parameterInfo in parameters)
			{
				string n = parameterInfo.Name;
				Type type2 = (parameterInfo.ParameterType.IsByRef ? parameterInfo.ParameterType.GetElementType() : parameterInfo.ParameterType);
				if (n == "__instance")
				{
					if (method.IsStatic || !type2.IsAssignableFrom(method.DeclaringType))
					{
						throw new InvalidOperationException("Hook instance mismatch: " + method?.ToString() + " -> " + text);
					}
					continue;
				}
				if (n == "__result")
				{
					MethodInfo methodInfo2 = method as MethodInfo;
					if (methodInfo2 == null || methodInfo2.ReturnType == typeof(void) || !type2.IsAssignableFrom(methodInfo2.ReturnType))
					{
						throw new InvalidOperationException("Hook result mismatch: " + method?.ToString() + " -> " + text);
					}
					continue;
				}
				if (n == "__state")
				{
					if (type == null || type != type2)
					{
						throw new InvalidOperationException("Hook state mismatch: " + method?.ToString() + " -> " + text);
					}
					continue;
				}
				if (n == "__runOriginal")
				{
					if (type2 != typeof(bool) || parameterInfo.ParameterType.IsByRef)
					{
						throw new InvalidOperationException("Hook run-original mismatch: " + method?.ToString() + " -> " + text);
					}
					continue;
				}
				bool flag;
				switch (n)
				{
				case "__originalMethod":
				case "__args":
				case "__exception":
					flag = true;
					break;
				default:
					flag = false;
					break;
				}
				if (!flag && (n.Length <= 2 || !n.StartsWith("__", StringComparison.Ordinal) || !int.TryParse(n.Substring(2), out var result) || (uint)result >= (uint)method.GetParameters().Length || !(method.GetParameters()[result].ParameterType == type2)))
				{
					Type type3 = method.GetParameters().FirstOrDefault((ParameterInfo p) => p.Name == n)?.ParameterType;
					if ((object)type3 != null && type3.IsByRef)
					{
						type3 = type3.GetElementType();
					}
					if (type3 == null || type2 != type3)
					{
						throw new InvalidOperationException("Hook argument mismatch: " + method?.ToString() + " -> " + text + "." + n);
					}
				}
			}
		}
	}

	private static NativeHooks BuildPlan()
	{
		NativeHooks nativeHooks = new NativeHooks(null, planning: true);
		nativeHooks.Install();
		Type[] array = new Type[11]
		{
			typeof(HeroController),
			typeof(HeroAnimationController),
			typeof(HeroBox),
			typeof(HeroWaterController),
			typeof(HeroVibrationController),
			typeof(HeroTalkAnimation),
			typeof(HeroChargeEffects),
			typeof(CollectableItemHeroReaction),
			typeof(HeroPerformanceRegion),
			typeof(VibrationPlayer),
			typeof(tk2dSpriteAnimator)
		};
		foreach (Type type in array)
		{
			nativeHooks.ScanActorType(type);
		}
		return nativeHooks;
	}

	internal static int InspectTargets()
	{
		return BuildPlan().planned;
	}

	internal static MethodBase[] InspectPlan()
	{
		return BuildPlan().installed.ToArray();
	}

	internal static IReadOnlyDictionary<MethodBase, string[]> InspectBindings()
	{
		return BuildPlan().plannedBindings;
	}

	private void Named(Type type, string name, string? prefix = null, string? postfix = null, string? finalizer = null)
	{
		MethodInfo[] array = (from m in type.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
			where m.Name == name && !m.ContainsGenericParameters && m.GetMethodBody() != null
			select m).ToArray();
		if (array.Length == 0)
		{
			throw new MissingMethodException(type.FullName, name);
		}
		MethodInfo[] array2 = array;
		foreach (MethodInfo method in array2)
		{
			Patch(method, prefix, postfix, finalizer);
		}
	}

	internal void Install()
	{
		InstallPartyControllers();
		InstallRuntimeLifetimes();
		InstallMaggotRoutes();
		InstallFrostRoutes();
		InstallFleaGames();
		InstallToolEffects();
		Named(typeof(SetParticleScale), "OnEnable", "ParticleScaleEnabled");
		Named(typeof(SetParticleScale), "OnUpdate", "ParticleScaleUpdate");
		string[] array = new string[3] { "OnTriggerEnter2D", "OnTriggerStay2D", "OnTriggerExit2D" };
		foreach (string text in array)
		{
			Patch(typeof(SlideSurface).GetMethod(text, BindingFlags.Instance | BindingFlags.NonPublic), "SlideContactPrefix", null, "ScopeFinalizer", (text == "OnTriggerStay2D") ? "SlideAcquireTranspiler" : null);
		}
		array = new string[10] { "Update", "FixedUpdate", "OnHeroInterrupted", "OnAnimationCompleted", "Cancel", "Detach", "JumpOff", "OnEnable", "OnDisable", "OnDestroy" };
		foreach (string text2 in array)
		{
			NativeHooks nativeHooks = this;
			MethodInfo method = typeof(SlideSurface).GetMethod(text2, BindingFlags.Instance | BindingFlags.NonPublic);
			string postfix = ((text2 == "OnDestroy") ? "SlideDestroyedPostfix" : null);
			string? transpiler;
			if (text2 == "Cancel")
			{
				transpiler = "SlideCancelTranspiler";
			}
			else
			{
				transpiler = ((text2 == "JumpOff") ? "SlideAcquireTranspiler" : null);
			}
			nativeHooks.Patch(method, "SlideOwnerPrefix", postfix, "ScopeFinalizer", transpiler);
		}
		array = new string[3] { "IsHeroInside", "IsHeroSliding", "IsInJumpGracePeriod" };
		foreach (string name in array)
		{
			Patch(typeof(SlideSurface).GetProperty(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).GetMethod, "SlideQueryPrefix");
		}
		array = new string[4] { "AddStatus", "RemoveStatus", "AddTempStatus", "SetFrostVignetteAmount" };
		foreach (string name2 in array)
		{
			Named(typeof(StatusVignette), name2, "PersonalScreenStatusPrefix");
		}
		Patch(typeof(SaveGameData).GetConstructor(new Type[2]
		{
			typeof(PlayerData),
			typeof(SceneData)
		}), "SaveDataPrefix", null, "ScopeFinalizer");
		Named(typeof(GameManager), "PreparePlayerDataForSave", "PrimaryPrefix", null, "ScopeFinalizer");
		array = new string[2] { "EnteredNewMapZone", "LoadedFromMenu" };
		foreach (string name3 in array)
		{
			Named(typeof(GameManager), name3, "MemoryPrefix", "MemoryPostfix", "MemoryFinalizer");
		}
		Named(typeof(QueueMemoryFullHeal), "OnEnter", null, "MemoryHealPostfix");
		Named(typeof(AbyssWater), "OnHeroEnteredWater", "AbyssEnterPrefix", null, "ScopeFinalizer");
		Named(typeof(AbyssWater), "OnHeroExitedWater", "AbyssExitPrefix", null, "ScopeFinalizer");
		Named(typeof(AbyssWater), "EffectFollowHero", null, "AbyssRoutinePostfix");
		Patch(AbyssIterator.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), null, null, null, "AbyssReadTranspiler");
		Named(typeof(PlayerData), "AddHealth", "BindHealthPrefix", "BindHealthPostfix");
		Named(typeof(HeroUtility), "CancelCancellables", "CancelCancellablesPrefix");
		Named(typeof(PlayerData), "IntAdd", "BindHealthIntPrefix", "BindHealthPostfix");
		Named(typeof(GetPlayerDataInt), "OnEnter", null, "BindFullHealthRead");
		Patch(typeof(ToolItemManager).GetMethod("AutoEquip", new Type[3]
		{
			typeof(ToolCrest),
			typeof(bool),
			typeof(bool)
		}), "StoryCrestPrefix", null, "StoryCrestFinalizer");
		Named(typeof(GameManager), "FinishedEnteringScene", "LeaderOnly");
		Named(typeof(GameManager), "BeginSceneTransition", "BeginTransitionPrefix", null, "BeginTransitionFinalizer");
		array = new string[2] { "PlayerDead", "PlayerDeadFromHazard" };
		foreach (string name4 in array)
		{
			Named(typeof(GameManager), name4, "ManagerDeathPrefix", "ManagerDeathPostfix", "DeathFinalizer");
		}
		Named(typeof(GameManager), "HazardRespawn", "ManagerHazardPrefix");
		InstallRoomArrival();
		InstallCinematicEmitters();
		InstallTransitionLifetimes();
		InstallCanvasMessages();
		Named(typeof(TransitionPoint), "TryDoTransition", "TransitionPrefix", null, "ContactTransitionFinalizer");
		Named(typeof(TransitionPoint), "Interact", "DoorPrefix", null, "ScopeFinalizer");
		EventInfo eventInfo = typeof(GameManager).GetEvent("UnloadingLevel");
		Patch(eventInfo.AddMethod, "UnloadAddPrefix");
		Patch(eventInfo.RemoveMethod, "UnloadRemovePrefix");
		array = new string[4] { "AddInside", "LocalAddInside", "RemoveInside", "LocalRemoveInside" };
		foreach (string name5 in array)
		{
			Named(typeof(InteractableBase), name5, "InteractContactPrefix");
		}
		Named(typeof(InteractableBase), "OnDisable", "InteractDisabledPrefix", null, "ScopeFinalizer");
		Named(typeof(InteractManager), "OnHeroInterrupted", "InteractionInterruptedPrefix", null, "ScopeFinalizer");
		Named(typeof(InteractableBase), "QueueInteraction", "InteractionRequestPrefix", "InteractionQueuedPostfix", "InteractionRequestFinalizer");
		Named(typeof(InteractableBase), "EnableInteraction", "ScopePrefix", "InteractionCompletePostfix", "ScopeFinalizer");
		Named(typeof(NPCControlBase), "MovePlayer", "ScopePrefix", "NpcMovePostfix", "ScopeFinalizer");
		Named(typeof(NPCControlBase), "StartDialogue", "NpcArrivePrefix", null, "ScopeFinalizer");
		Named(typeof(PlayMakerNPC), "ForceEndDialogue", "NpcCancelPrefix", null, "NpcCancelFinalizer");
		Patch(typeof(NPCControlBase).GetMethod("CancelHeroMove", BindingFlags.Instance | BindingFlags.NonPublic), "NpcCancelPrefix", null, "NpcCancelFinalizer", "NpcCancelTranspiler");
		Type type = typeof(NPCControlBase).GetNestedTypes(BindingFlags.NonPublic).Single((Type t) => t.Name.StartsWith("<MovePlayer>", StringComparison.Ordinal));
		Patch(type.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.NonPublic), null, null, null, "NpcMoveTranspiler");
		Patch(typeof(NPCControlBase).GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic), "NpcDisablePrefix", null, "ScopeFinalizer", "NpcDisableTranspiler");
		InstallDoorInspections();
		InstallReceptacles();
		MethodInfo[] methods;
		foreach (Type item in from t in typeof(InteractableBase).Assembly.GetTypes()
			where t.Namespace == null && t.IsClass && !t.IsNested && typeof(InteractableBase).IsAssignableFrom(t)
			select t)
		{
			methods = item.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			foreach (MethodInfo methodInfo in methods)
			{
				bool flag = !methodInfo.IsSpecialName && !methodInfo.IsAbstract && !methodInfo.ContainsGenericParameters && methodInfo.GetMethodBody() != null;
				if (flag)
				{
					bool flag2;
					switch (methodInfo.Name)
					{
					case "AddInside":
					case "OnDisable":
					case "EnableInteraction":
					case "LocalRemoveInside":
					case "QueueInteraction":
					case "LocalAddInside":
					case "RemoveInside":
						flag2 = true;
						break;
					default:
						flag2 = false;
						break;
					}
					flag = !flag2;
				}
				if (flag)
				{
					Patch(methodInfo, "ScopePrefix", typeof(IEnumerator).IsAssignableFrom(methodInfo.ReturnType) ? "RoutinePostfix" : null, "ScopeFinalizer");
				}
			}
		}
		Type[] array2 = new Type[2]
		{
			typeof(NPCControlBase),
			typeof(PlayMakerNPC)
		};
		foreach (Type type2 in array2)
		{
			Named(type2, "OnDisable", "ScopePrefix", null, "ScopeFinalizer");
		}
		array2 = new Type[4]
		{
			typeof(DialogueBox),
			typeof(YesNoBox),
			typeof(DialogueYesNoBox),
			typeof(QuestYesNoBox)
		};
		foreach (Type type3 in array2)
		{
			methods = type3.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			foreach (MethodInfo methodInfo2 in methods)
			{
				bool flag = !methodInfo2.IsSpecialName && !methodInfo2.IsAbstract && methodInfo2.GetMethodBody() != null;
				if (flag)
				{
					bool flag2 = type3 == typeof(YesNoBox);
					if (flag2)
					{
						bool flag3;
						switch (methodInfo2.Name)
						{
						case "InternalOpen":
						case "DoOpen":
						case "DoEnd":
						case "<Awake>b__13_0":
							flag3 = true;
							break;
						default:
							flag3 = false;
							break;
						}
						flag2 = flag3;
					}
					flag = !flag2;
				}
				if (flag)
				{
					MethodBase methodBase = methodInfo2;
					string text3 = ((type3 == typeof(DialogueBox) && methodInfo2.Name == "Update") ? "DialogueInputPrefix" : "ScopePrefix");
					flag = type3 == typeof(DialogueBox);
					if (flag)
					{
						string name6 = methodInfo2.Name;
						bool flag2 = ((name6 == "CloseAndEnd" || name6 == "Close") ? true : false);
						flag = flag2;
					}
					NativeHooks nativeHooks2 = this;
					MethodBase method2 = methodBase;
					string prefix = text3;
					string? postfix2;
					if (flag)
					{
						postfix2 = "DialogueClosePostfix";
					}
					else
					{
						postfix2 = (typeof(IEnumerator).IsAssignableFrom(methodInfo2.ReturnType) ? "RoutinePostfix" : null);
					}
					nativeHooks2.Patch(method2, prefix, postfix2, "ScopeFinalizer");
				}
			}
		}
		Named(typeof(DialogueBox), "StartConversation", "InteractionDialoguePrefix", null, "ScopeFinalizer");
		Named(typeof(RunDialogueBase), "DoAction", "DialogueNpcPrefix", null, "ScopeFinalizer");
		Named(typeof(PlayMakerNPC), "GetNewTemp", null, "DialogueTempPostfix");
		InstallMenuWindows();
		InstallUiMessages();
		InstallBenchTargets();
		InstallNailArts();
		array2 = new Type[2]
		{
			typeof(ListenForInventory),
			typeof(ListenForInventoryShortcut)
		};
		foreach (Type type4 in array2)
		{
			Named(type4, "OnUpdate", "InventoryListenPrefix", null, "ScopeFinalizer");
		}
		array2 = new Type[2]
		{
			typeof(ListenForQuickMap),
			typeof(ListenForQuickMapV2)
		};
		foreach (Type type6 in array2)
		{
			Named(type6, "OnUpdate", "QuickMapListenPrefix", null, "ScopeFinalizer");
		}
		Named(typeof(InventoryPaneList), "OnClosingInventory", "InventoryScopePrefix", "InventoryClosingPostfix", "ScopeFinalizer");
		Named(typeof(InventoryPaneList), "BeginPane", "InventoryScopePrefix", "InventoryPaneBeganPostfix", "ScopeFinalizer");
		Named(typeof(GameManager), "SetIsInventoryOpen", "InventoryOpenPrefix", "InventoryOpenPostfix", "InventoryOpenFinalizer");
		Patch(typeof(GameManager).GetMethod("SetPausedState", BindingFlags.Instance | BindingFlags.NonPublic), null, null, null, "InventoryTimeTranspiler");
		Named(typeof(GameManager), "PauseGameToggle", "InventoryPausePrefix");
		Named(typeof(GameManager), "IncreaseGameTimer", "InventoryTimerPrefix");
		Patch(typeof(Platform).GetMethod("GetMenuAction", new Type[3]
		{
			typeof(HeroActions),
			typeof(bool),
			typeof(bool)
		}), "InventoryActionPrefix");
		Patch(typeof(InventoryItemToolManager).GetMethod("CanChangeEquips", Type.EmptyTypes), "InventoryScopePrefix", "InventoryBenchPostfix", "ScopeFinalizer");
		Named(typeof(InventoryPaneStandalone), "<PaneEnd>b__26_0", "TravelPaneFooterPrefix", null, "TravelPaneFooterFinalizer");
		array2 = typeof(InventoryPaneList).Assembly.GetTypes();
		foreach (Type type5 in array2)
		{
			if (type5.Name.IndexOf("Inventory", StringComparison.Ordinal) >= 0 && typeof(MonoBehaviour).IsAssignableFrom(type5))
			{
				ScanInventoryType(type5);
			}
		}
		Named(typeof(CurrencyObjectBase), "HandleHeroEnter", "PickupContactPrefix", null, "ScopeFinalizer");
		Named(typeof(CurrencyManager), "ChangeCurrency", "ShardCurrencyPrefix");
		Named(typeof(CollectableItemPickup), "DoPickupInstant", "AutomaticPickupPrefix", null, "ScopeFinalizer");
		Named(typeof(CollectableItemPickup), "Update", "PickupUpdatePrefix");
		Named(typeof(CollectableItemPickup), "OnDisable", "PickupDisabledPrefix");
		Named(typeof(DamageEnemies), "DoDamage", "AttackProducerPrefix", null, "ScopeFinalizer");
		Named(typeof(HitTaker), "Hit", "HitSourcePrefix", null, "ScopeFinalizer");
		Named(typeof(HealthFlyer), "Hit", "HitSourcePrefix", null, "ScopeFinalizer");
		Named(typeof(TinkEffect), "Hit", "HitSourcePrefix", null, "ScopeFinalizer");
		Named(typeof(TinkEffect), "TryDoTinkReaction", "AttackArgumentPrefix", null, "ScopeFinalizer");
		Named(typeof(TinkEffect), "TryDoTinkReactionNoDamager", "TinkSourcePrefix", null, "ScopeFinalizer");
		Named(typeof(NailSlashRecoil), "HitResponse", "AlliedRecoilPrefix", null, "ScopeFinalizer");
		Named(typeof(GrassCut), "ShouldCut", "PickupContactPrefix", null, "ScopeFinalizer");
		array2 = new Type[2]
		{
			typeof(BouncePod),
			typeof(BounceBalloon)
		};
		foreach (Type type6 in array2)
		{
			Named(type6, "Hit", "BounceHitPrefix", null, "ScopeFinalizer");
			Named(type6, "OnDestroy", "BounceOwnerPrefix", "BounceDestroyedPostfix", "ScopeFinalizer");
		}
		Named(typeof(BouncePod), "WillRespond", "BounceRespondPrefix", null, "ScopeFinalizer");
		Named(typeof(BouncePod), "OnDisable", "BounceOwnerPrefix", null, "ScopeFinalizer");
		Named(typeof(BouncePod), "CancelBouncePull", "BounceOwnerPrefix", null, "ScopeFinalizer");
		Named(typeof(BounceBalloon), "Update", "BounceOwnerPrefix", null, "ScopeFinalizer");
		Named(typeof(BounceBalloon), "CancelBounce", "BounceOwnerPrefix", null, "ScopeFinalizer");
		Patch(typeof(BouncePod).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic), "BounceLatePrefix", null, null, "BounceQueueTranspiler");
		array = new string[2] { "OnEnable", "Refresh" };
		foreach (string name7 in array)
		{
			Named(typeof(HeroPlatformStick), name7, "PlatformRefreshPrefix");
		}
		Named(typeof(HeroPlatformStick), "OnDisable", "PlatformDisablePrefix");
		array = new string[2] { "OnCollisionEnter2D", "OnCollisionExit2D" };
		foreach (string name8 in array)
		{
			Named(typeof(HeroPlatformStick), name8, "PlatformContactPrefix");
		}
		Named(typeof(HeroPlatformCollisionSplit), "Start", "PrimaryPrefix", "PlatformSplitPostfix", "ScopeFinalizer");
		Named(typeof(HeroPlatformCollisionSplit), "OnOthersEnterDetectorEntered", "PlatformSplitContactPrefix");
		array = new string[3] { "OnTriggerEnter2D", "OnTriggerExit2D", "CallOnTriggerStay2D" };
		foreach (string name9 in array)
		{
			Named(typeof(TriggerEnterEvent), name9, "TriggerContactPrefix", null, "TriggerContactFinalizer");
		}
		Patch(typeof(TriggerEnterEvent).GetProperty("ShouldDelay", BindingFlags.Instance | BindingFlags.NonPublic).GetMethod, "TriggerDelayPrefix");
		Named(typeof(TriggerEnterEvent), "ProcessList", "TriggerListPrefix");
		Named(typeof(TriggerEnterEvent), "OnDisable", "TriggerDisabledPrefix");
		array = new string[2] { "HeroOnRing", "HeroOffRing" };
		foreach (string name10 in array)
		{
			Named(typeof(HarpoonRingSlider), name10, "HarpoonContactPrefix");
		}
		Named(typeof(HarpoonRingSlider), "MoveRoutine", "HarpoonRoutinePrefix");
		array = new string[2] { "HeroOnRing", "HeroOffRing" };
		foreach (string name11 in array)
		{
			Named(typeof(HarpoonRingSlideLock), name11, "HarpoonContactPrefix");
		}
		Named(typeof(HarpoonRingSlideLock), "DropSequence", null, "HarpoonDropPostfix");
		Type type7 = typeof(HarpoonRingSlideLock).GetNestedTypes(BindingFlags.NonPublic).Single((Type t) => t.Name.StartsWith("<DropSequence>", StringComparison.Ordinal));
		Patch(type7.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), null, null, null, "HarpoonDropTranspiler");
		Named(typeof(WeaverLift), "BeginTransport", "WeaverChargePrefix");
		Named(typeof(WeaverLift), "Teleport", "WeaverTeleportPrefix", null, "ScopeFinalizer");
		Named(typeof(WeaverLift), "TeleportRoutine", null, "WeaverRoutinePostfix");
		Type type8 = typeof(WeaverLift).GetNestedTypes(BindingFlags.NonPublic).Single((Type t) => t.Name.StartsWith("<TeleportRoutine>", StringComparison.Ordinal));
		Patch(type8.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), null, null, null, "WeaverCameraTranspiler");
		Named(typeof(WeaverLift), "ChargeUp", null, "WeaverChargePostfix");
		array = new string[2] { "Awake", "SetStartPos" };
		foreach (string name12 in array)
		{
			Named(typeof(ManualLift), name12, "PrimaryPrefix", null, "ScopeFinalizer");
		}
		Named(typeof(BellBench), "Start", "PrimaryPrefix", null, "ScopeFinalizer");
		ScanInventoryType(typeof(InventoryPaneInput));
		ScanInventoryType(typeof(UISelectionList));
		array = new string[2] { "Submit", "Cancel" };
		foreach (string name13 in array)
		{
			Named(typeof(UISelectionListItem), name13, "TravelItemPrefix", null, "ScopeFinalizer");
		}
		Named(typeof(LiftControl), "MoveRoutine", null, "LiftRoutinePostfix");
		Named(typeof(CameraController), "SetMode", null, null, "CameraModeFinalizer");
		Type type9 = typeof(LiftControl).GetNestedTypes(BindingFlags.NonPublic).Single((Type t) => t.Name.StartsWith("<MoveRoutine>", StringComparison.Ordinal));
		Patch(type9.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), null, null, null, "LiftCameraTranspiler");
		Patch(typeof(ManualLift).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic), "PrimaryPrefix", null, "ScopeFinalizer", "WorldSubscriptionTranspiler");
		array2 = typeof(ManualLift).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic);
		for (int i = 0; i < array2.Length; i++)
		{
			methods = array2[i].GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			foreach (MethodInfo methodInfo3 in methods)
			{
				if (methodInfo3.Name.StartsWith("<Start>", StringComparison.Ordinal))
				{
					Patch(methodInfo3, "PrimaryPrefix", null, "ScopeFinalizer", "WorldUnsubscriptionTranspiler");
				}
			}
		}
		Patch(typeof(SpawnStagMenu).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic), "PrimaryPrefix", null, "ScopeFinalizer", "WorldSubscriptionTranspiler");
		array2 = typeof(SpawnStagMenu).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic);
		for (int i = 0; i < array2.Length; i++)
		{
			methods = array2[i].GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			foreach (MethodInfo methodInfo4 in methods)
			{
				if (methodInfo4.Name.StartsWith("<Start>", StringComparison.Ordinal))
				{
					Patch(methodInfo4, "PrimaryPrefix", null, "ScopeFinalizer", "WorldUnsubscriptionTranspiler");
				}
			}
		}
		Named(typeof(SpawnStagMenu), "SendEvent", "PrimaryPrefix", null, "ScopeFinalizer");
		Named(typeof(FastTravelCutscene), "Start", null, "TravelCutsceneCreatedPostfix");
		Patch(TravelStartIterator.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), "TravelCutsceneStepPrefix", "TravelCutsceneStepPostfix", "TravelCutsceneStepFinalizer", "TravelCutsceneAddTranspiler");
		Patch(typeof(FastTravelCutscene).GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic), "TravelCutsceneDisabledPrefix", null, null, "TravelCutsceneRemoveTranspiler");
		Patch(typeof(FastTravelCutscene).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic), "TravelCutsceneDisabledPrefix", null, null, "TravelDestroyTranspiler");
		Named(typeof(SpawnStagMenu), "OnDestroy", "ArrivalDestroyedPrefix", null, "ScopeFinalizer");
		array2 = new Type[2]
		{
			typeof(OpenFastTravelUI),
			typeof(OpenTubeTravelMap)
		};
		foreach (Type type10 in array2)
		{
			Patch(type10.GetMethod("OnEnter", BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public), "TravelMenuEnterPrefix", null, "TravelMenuEnterFinalizer", "TravelMenuSubscriptionsTranspiler");
		}
		Named(typeof(FsmState), "OnExit", "EffectStatePrefix", null, "EffectFinalizer");
		array = new string[2] { "OnCollisionEnter2D", "OnCollisionExit2D" };
		foreach (string name14 in array)
		{
			Named(typeof(PressurePlateBase), name14, "PlateCollisionPrefix", null, "PlateCollisionFinalizer");
		}
		Named(typeof(PressurePlateBase), "OnTouchStart", "PlateTouchPrefix");
		Named(typeof(PressurePlateBase), "OnTouchEnd", "PlateTouchPrefix");
		array = new string[2] { "OnTriggerEntered", "OnTriggerExited" };
		foreach (string name15 in array)
		{
			Named(typeof(SimpleButton), name15, "ButtonTouchPrefix");
		}
		array = new string[3] { "OnCollisionEnter2D", "OnCollisionStay2D", "OnCollisionExit2D" };
		foreach (string name16 in array)
		{
			Named(typeof(CollisionEnterEvent), name16, "ShroomContactPrefix", null, "ScopeFinalizer");
		}
		Patch(typeof(MonoBehaviour).GetMethod("StartCoroutine", new Type[1] { typeof(IEnumerator) }), "StartRoutinePrefix", "StartRoutinePostfix", "StartRoutineFinalizer");
		Patch(typeof(MonoBehaviour).GetMethod("StopCoroutine", new Type[1] { typeof(IEnumerator) }), "StopRoutinePrefix", "StopRoutinePostfix");
		Patch(typeof(MonoBehaviour).GetMethod("StopCoroutine", new Type[1] { typeof(Coroutine) }), "StopRoutineHandlePrefix", "StopRoutinePostfix");
		Patch(typeof(MonoBehaviour).GetMethod("StartCoroutine", new Type[2]
		{
			typeof(string),
			typeof(object)
		}), "StartNamedCutscenePrefix", "StartNamedCutscenePostfix", "StartNamedCutsceneFinalizer");
		Patch(typeof(MonoBehaviour).GetMethod("StopCoroutine", new Type[1] { typeof(string) }), "StopNamedCutscenePrefix", "StopCutsceneRoutinePostfix");
		MethodInfo method3 = typeof(MonoBehaviour).GetMethod("StopAllCoroutines", Type.EmptyTypes);
		if (method3.GetMethodBody() != null)
		{
			Patch(method3, "StopWorldHostPrefix", null, "StopWorldHostFinalizer");
		}
		Patch(typeof(GameManager).GetMethod("FreezeMoment", new Type[5]
		{
			typeof(float),
			typeof(float),
			typeof(float),
			typeof(float),
			typeof(Action)
		}), "FreezePrefix", "FreezePostfix");
		Named(typeof(VibrationManager), "GetMixer", "VibrationMixerPrefix");
		Named(typeof(PlatformVibrationHelper), "UpdateVibration", "VibrationUpdatePrefix");
		Named(typeof(VibrationManager), "StopAllVibration", null, "StopVibrationPostfix");
		Named(typeof(VibrationManager), "StopAllVibrationsWithTag", null, "StopVibrationTagPostfix");
		array = new string[3] { "OnStateEnter", "OnStateExit", "OnStateUpdate" };
		foreach (string name17 in array)
		{
			Named(typeof(AnimatorStateVibration), name17, "AnimatorOwnerPrefix", null, "ScopeFinalizer");
		}
		Patch(typeof(ObjectPool).GetMethod("Spawn", new Type[5]
		{
			typeof(GameObject),
			typeof(Transform),
			typeof(Vector3),
			typeof(Quaternion),
			typeof(bool)
		}), "SpawnPrefix", "SpawnPostfix", "SpawnFinalizer");
		Named(typeof(ObjectPool), "RecycleProcess", "RecyclePrefix");
		Named(typeof(EventRegister), "ReceiveEvent", "ReceivePrefix", null, "ScopeFinalizer");
		methods = typeof(Fsm).GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
		foreach (MethodInfo methodInfo5 in methods)
		{
			bool flag = !methodInfo5.IsSpecialName && !methodInfo5.IsAbstract && methodInfo5.GetMethodBody() != null;
			if (flag)
			{
				bool flag2 = Messages.Contains(methodInfo5.Name);
				if (!flag2)
				{
					bool flag3;
					switch (methodInfo5.Name)
					{
					case "Event":
					case "EnterState":
					case "ChangeState":
					case "UpdateDelayedEvents":
					case "UpdateStateChanges":
						flag3 = true;
						break;
					default:
						flag3 = false;
						break;
					}
					flag2 = flag3;
				}
				flag = flag2;
			}
			if (flag)
			{
				switch (methodInfo5.Name)
				{
				case "Update":
				case "FixedUpdate":
				case "LateUpdate":
					flag = true;
					break;
				default:
					flag = false;
					break;
				}
				bool flag4 = flag;
				MethodBase methodBase = methodInfo5;
				string text3;
				if (flag4)
				{
					text3 = "FsmPulsePrefix";
				}
				else
				{
					text3 = ((methodInfo5.Name == "Event") ? "FsmEventPrefix" : "ScopePrefix");
				}
				string name6 = methodInfo5.Name;
				flag = ((name6 == "EnterState" || name6 == "ChangeState") ? true : false);
				Patch(methodBase, text3, flag ? "FsmTracePostfix" : null, flag4 ? "FsmPulseFinalizer" : "ScopeFinalizer");
			}
		}
		Named(typeof(CameraController), "LateUpdate", "CameraPrefix", "CameraPostfix");
		if (!planning && harmony != null)
		{
			// Every tk2d play funnels into Play(clip, startTime, fps). The Play(clip) postfix requested in
			// InstallAnimationCallbacks can be silently skipped when a generic actor-type scan claims the
			// method first, so clip observers get their own direct postfix here.
			MethodInfo corePlay = typeof(tk2dSpriteAnimator).GetMethod("Play", new Type[3]
			{
				typeof(tk2dSpriteAnimationClip),
				typeof(float),
				typeof(float)
			});
			Harmony h4 = harmony;
			Apply(corePlay, () =>
			{
				h4.Patch(corePlay, null, new HarmonyMethod(AccessTools.Method(typeof(NativeHooks), "CorePlayPostfix")));
			});
			MethodInfo downContact = AccessTools.Method(typeof(HeroDownAttack), "OnTriggerEnter2D");
			if (downContact != null)
			{
				Harmony h7 = harmony;
				Apply(downContact, () =>
				{
					h7.Patch(downContact, new HarmonyMethod(AccessTools.Method(typeof(MovementDiagnostics), "DownAttackContact"))
					{
						priority = 900
					});
				});
			}
			MethodInfo roarNamed = AccessTools.Method(typeof(FSMUtility), "SendEventToGameObject", new Type[3]
			{
				typeof(GameObject),
				typeof(string),
				typeof(bool)
			});
			MethodInfo roarEvent = AccessTools.Method(typeof(FSMUtility), "SendEventToGameObject", new Type[3]
			{
				typeof(GameObject),
				typeof(FsmEvent),
				typeof(bool)
			});
			Harmony h8 = harmony;
			Apply(roarNamed, () =>
			{
				h8.Patch(roarNamed, null, new HarmonyMethod(AccessTools.Method(typeof(PartyRoar), "NamedPostfix")));
			});
			Apply(roarEvent, () =>
			{
				h8.Patch(roarEvent, null, new HarmonyMethod(AccessTools.Method(typeof(PartyRoar), "EventPostfix")));
			});
			MethodInfo skipButton = AccessTools.PropertyGetter(typeof(InputHandler), "WasSkipButtonPressed");
			if (skipButton != null)
			{
				Harmony h9 = harmony;
				Apply(skipButton, () =>
				{
					h9.Patch(skipButton, null, new HarmonyMethod(AccessTools.Method(typeof(PartyDialogueInput), "SkipPostfix")));
				});
			}
			MethodInfo addBlocker = AccessTools.Method(typeof(HeroController), "AddInputBlocker", new Type[1] { typeof(object) });
			MethodInfo removeBlocker = AccessTools.Method(typeof(HeroController), "RemoveInputBlocker", new Type[1] { typeof(object) });
			Harmony h10 = harmony;
			Apply(addBlocker, () =>
			{
				h10.Patch(addBlocker, null, new HarmonyMethod(AccessTools.Method(typeof(PartyInputBlockers), "AddPostfix")));
			});
			Apply(removeBlocker, () =>
			{
				h10.Patch(removeBlocker, null, new HarmonyMethod(AccessTools.Method(typeof(PartyInputBlockers), "RemovePostfix")));
			});
			MethodInfo setCState = AccessTools.Method(typeof(HeroController), "SetCState", new Type[2]
			{
				typeof(string),
				typeof(bool)
			});
			Harmony h11 = harmony;
			Apply(setCState, () =>
			{
				h11.Patch(setCState, null, new HarmonyMethod(AccessTools.Method(typeof(PartyHeroStates), "SetCStatePostfix")));
			});
			// Movement/visibility breadcrumbs (MovementDiagnostics).
			MethodInfo doorTouch = AccessTools.Method(typeof(TransitionPoint), "OnTriggerEnter2D");
			MethodInfo hazardDeath = AccessTools.Method(typeof(HeroController), "DieFromHazard");
			MethodInfo hazardRespawn = AccessTools.Method(typeof(HeroController), "HazardRespawn");
			Harmony h5 = harmony;
			if (doorTouch != null)
			{
				Apply(doorTouch, () =>
				{
					h5.Patch(doorTouch, new HarmonyMethod(AccessTools.Method(typeof(MovementDiagnostics), "DoorTouched")));
				});
			}
			if (hazardDeath != null)
			{
				Apply(hazardDeath, () =>
				{
					h5.Patch(hazardDeath, new HarmonyMethod(AccessTools.Method(typeof(MovementDiagnostics), "HazardDeath")));
				});
			}
			if (hazardRespawn != null)
			{
				Apply(hazardRespawn, () =>
				{
					h5.Patch(hazardRespawn, new HarmonyMethod(AccessTools.Method(typeof(MovementDiagnostics), "HazardRespawn")));
				});
			}
			MethodInfo stateEnter = AccessTools.Method(typeof(FsmState), "OnEnter");
			MethodInfo stateExit = AccessTools.Method(typeof(FsmState), "OnExit");
			Harmony h6 = harmony;
			Apply(stateEnter, () =>
			{
				// Prefix: per-player script copies decide which of the state's actions are world-only.
				h6.Patch(stateEnter, new HarmonyMethod(AccessTools.Method(typeof(ShadowScripts), "StateEnterPrefix")), new HarmonyMethod(AccessTools.Method(typeof(SequenceMirror), "StateEntered")));
			});
			MethodInfo createSub = AccessTools.Method(typeof(Fsm), "CreateSubFsm");
			if (createSub != null)
			{
				Apply(createSub, () =>
				{
					h6.Patch(createSub, null, new HarmonyMethod(AccessTools.Method(typeof(ShadowScripts), "SubFsmCreated")));
				});
			}
			Apply(stateExit, () =>
			{
				h6.Patch(stateExit, new HarmonyMethod(AccessTools.Method(typeof(SequenceMirror), "StateExiting")));
			});
			// Scripted-sequence mirroring (SequenceMirror): repeat hero-targeted actions for followers.
			Type[] mirrorTypes = new Type[5]
			{
				typeof(CallMethodProper),
				typeof(HeroControllerMethods),
				typeof(SendMessage),
				typeof(SendEvent),
				typeof(SendEventByName)
			};
			foreach (Type mirrorType in mirrorTypes)
			{
				MethodInfo enter = AccessTools.Method(mirrorType, "OnEnter");
				Harmony h3 = harmony;
				Apply(enter, () =>
				{
					h3.Patch(enter, null, new HarmonyMethod(AccessTools.Method(typeof(SequenceMirror), "ActionPostfix"))
					{
						priority = 0
					});
				});
			}
		}
		if (!planning && harmony != null)
		{
			// Direct patch: QueueInteraction is already claimed by a generic scan (see Local8-native-hooks.txt).
			MethodInfo queue = AccessTools.Method(typeof(InteractableBase), "QueueInteraction");
			Harmony h2 = harmony;
			Apply(queue, () =>
			{
				h2.Patch(queue, new HarmonyMethod(AccessTools.Method(typeof(SceneScriptHolds), "QueuePrefix"))
				{
					priority = 900
				});
			});
		}
		if (!planning && harmony != null)
		{
			// Added directly (not via Patch) so it still applies if a generic scan already claimed this method.
			MethodInfo cocoon = AccessTools.Method(typeof(HeroController), "CocoonBroken", new Type[2]
			{
				typeof(bool),
				typeof(bool)
			});
			Harmony h = harmony;
			Apply(cocoon, () =>
			{
				h.Patch(cocoon, new HarmonyMethod(AccessTools.Method(typeof(PartyCocoon), "BrokenPrefix"))
				{
					priority = 800
				});
			});
		}
		array = new string[4] { "SnapTo", "SnapToY", "PositionToHero", "PositionToHeroInstant" };
		foreach (string name18 in array)
		{
			Named(typeof(CameraController), name18, "CameraPositioningPrefix");
		}
		Named(typeof(CameraController), "DoPositionToHeroInstant", "CameraInstantPrefix", null, "CameraInstantFinalizer");
		Patch(CameraPositionIterator.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), null, null, null, "CameraPositionTranspiler");
		Named(typeof(TrackTriggerObjects), "OnTriggerEnter2D", "CameraLockContactPrefix");
		Named(typeof(TrackTriggerObjects), "OnTriggerExit2D", "CameraLockContactPrefix");
		array = new string[2] { "OnTriggerEnter2D", "OnTriggerExit2D" };
		foreach (string name19 in array)
		{
			Named(typeof(CameraOffsetArea), name19, "CameraOffsetContactPrefix");
		}
		Named(typeof(BattleScene), "OnTriggerEnter2D", "BattleContactPrefix", null, "BattleContactFinalizer");
		Named(typeof(BattleScene), "DoStartBattle", null, "BattleRoutinePostfix");
		Named(typeof(BattleScene), "LockInBattle", null, "BattleLockedPostfix");
		Named(typeof(CameraLockArea), "OnInsideStateChanged", "CameraLockOwnerPrefix", null, "ScopeFinalizer");
		Patch(typeof(TrackTriggerObjects).GetMethod("GetOverlappedColliders", BindingFlags.Instance | BindingFlags.NonPublic), "CameraLockOwnerPrefix", null, "ScopeFinalizer", "CameraLockQueryTranspiler");
		Patch(typeof(FsmGameObject).GetProperty("Value").GetMethod, null, "GameObjectPostfix");
		Patch(typeof(FsmObject).GetProperty("Value").GetMethod, null, "ObjectPostfix");
		Named(typeof(FindGameObject), "Find", "FindPrefix");
		Patch(typeof(HealthManager).GetMethod("TakeDamage", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[1] { typeof(HitInstance) }, null), "CombatHitPrefix", null, "CombatHitFinalizer", "DamageNormalTranspiler");
		Patch(typeof(HealthManager).GetMethod("ApplyExtraDamage", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[1] { typeof(HitInstance) }, null), "CombatHitPrefix", null, "CombatHitFinalizer", "DamageExtraTranspiler");
		Patch(typeof(TagDamageTaker).GetMethod("AddDamageTagToStack"), "DamageTagAddPrefix", "DamageTagAddPostfix", "DamageTagAddFinalizer");
		Patch(typeof(DamageTag).GetMethod("OnHit"), null, null, null, "DamageTagTickTranspiler");
		Patch(typeof(HealthManager).GetMethod("ApplyTagDamage"), null, null, null, "DamageTagTerminalTranspiler");
		Patch(typeof(DamageEnemies).GetMethod("DoEnemyDamageNailImbuement", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), "ScopePrefix", null, "ScopeFinalizer", "DamageImbueTranspiler");
		Patch(typeof(TagDamager).GetMethod("OnTriggerEnter2D", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), "ScopePrefix", null, "ScopeFinalizer", "DamageContactTagTranspiler");
		Patch(typeof(DamageEffectTicker).GetMethod("Update", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), null, null, null, "DamageTickerTranspiler");
		Patch(typeof(SpellFluke).GetMethod("DoDamage", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), null, null, null, "DamageFlukeTranspiler");
		Named(typeof(HealthManager), "Hit", "CombatHitPrefix", null, "CombatHitFinalizer");
		Named(typeof(AlertRange), "FixedUpdate", "AlertPrefix", null, "ScopeFinalizer");
		Named(typeof(AlertRange), "UpdateLineOfSight", "AlertPrefix", "AlertPostfix", "ScopeFinalizer");
		Named(typeof(AlertRange), "IsHeroInRange", "AlertQueryPrefix");
		Named(typeof(LineOfSightDetector), "Update", "EnemyPrefix", null, "EnemyFinalizer");
		array2 = new Type[2]
		{
			typeof(Walker),
			typeof(WalkerV2)
		};
		foreach (Type type11 in array2)
		{
			Named(type11, "Start", "PrimaryPrefix", null, "ScopeFinalizer");
		}
		array = new string[3] { "Update", "UpdateWaitingForConditions", "UpdateWalking" };
		foreach (string name20 in array)
		{
			Named(typeof(Walker), name20, "EnemyPrefix", null, "EnemyFinalizer");
		}
		Named(typeof(WalkerV2), "StartWalking", "EnemyPrefix", null, "EnemyFinalizer");
		Named(WalkerIterator, "MoveNext", "EnemyIteratorPrefix", null, "EnemyFinalizer");
		Named(typeof(HeroPerformanceRegion), "Start", "ScopePrefix", null, "ScopeFinalizer");
		Named(typeof(HeroPerformanceRegion), "OnDestroy", "PerformanceDestroyPrefix");
		Patch(typeof(HeroPerformanceRegion).GetMethod("SetIsPerforming", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), "ScopePrefix", null, "ScopeFinalizer", "PerformanceNotificationTranspiler");
		Patch(typeof(HeroPerformanceRegion).GetProperty("IsPerforming").GetMethod, "PerformancePlayingPrefix");
		Named(typeof(HeroPerformanceRegion), "GetAffectedState", "PerformanceAffectedPrefix");
		Named(typeof(HeroPerformanceRegion), "GetAffectedStateWithRadius", "PerformanceRadiusPrefix");
		Named(typeof(HeroPerformanceRegion), "IsPlayingInRange", "PerformanceRangePrefix");
		Named(typeof(tk2dSpriteAnimator), "Play", null, "AppearanceAnimationPostfix");
		InstallAnimationCallbacks();
		Named(typeof(SendEventToRegister), "OnEnter", "WeakSignalPrefix", "WeakSignalPostfix");
		Named(typeof(GetShopObject), "DoAction", "ShopObjectPrefix", "ShopObjectPostfix");
		Patch(typeof(ShopOwnerBase).GetProperty("ShopObject").GetGetMethod(), "ShopGetterPrefix", "ShopGetterPostfix");
		InstallOrdinaryShop();
		Named(typeof(SimpleShopMenu), "SetStock", null, "SimpleShopStockPostfix");
		Patch(typeof(GetHero).GetMethod("OnEnter"), "EffectActionPrefix", null, "EffectFinalizer", "SceneHeroOutputTranspiler");
		array = new string[3] { "OnEnter", "OnUpdate", "SendMethod" };
		foreach (string name21 in array)
		{
			Named(typeof(HeroControllerMethods), name21, "HeroActionPrefix", null, "HeroActionFinalizer");
		}
		array = new string[5] { "OnEnter", "OnUpdate", "OnFixedUpdate", "OnLateUpdate", "OnExit" };
		foreach (string name22 in array)
		{
			Named(typeof(FsmState), name22, "EffectStatePrefix", null, "EffectFinalizer");
		}
		Patch(typeof(Fsm).GetProperty("Host").SetMethod, null, "SubFsmBoundPostfix");
		Patch(typeof(Fsm).GetMethod("CreateSubFsm"), null, null, null, "SubFsmCreationTranspiler");
		array2 = new Type[2]
		{
			typeof(RunFSM),
			typeof(ArrayForEach)
		};
		foreach (Type type12 in array2)
		{
			Patch(type12.GetMethod("Awake", BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), null, null, null, "SubFsmCallerTranspiler");
		}
		array = new string[3] { "OnEnter", "OnUpdate", "OnExit" };
		foreach (string name23 in array)
		{
			Named(typeof(HeroRelinquishControlDynamic), name23, "EffectActionPrefix", null, "EffectFinalizer");
		}
		array = new string[2] { "OnEnter", "OnExit" };
		foreach (string name24 in array)
		{
			Named(typeof(SetHeroStunned), name24, "EffectActionPrefix", null, "EffectFinalizer");
		}
		array2 = new Type[2]
		{
			typeof(AddHeroInputBlocker),
			typeof(RemoveHeroInputBlocker)
		};
		foreach (Type type13 in array2)
		{
			Named(type13, "OnEnter", "EffectActionPrefix", null, "EffectFinalizer");
		}
		Named(typeof(ToolItemManager), "SendEquippedChangedEvent", "EquippedPrefix");
		Patch(typeof(HeroInvincibilitySource).GetProperty("IsActive").GetMethod, "InvulPrefix");
		array = new string[5] { "RefreshSilk", "ChangeSilk", "DrawSpool", "SetRegen", "SetMossState" };
		foreach (string name25 in array)
		{
			Named(typeof(SilkSpool), name25, "SpoolPrefix");
		}
		array = new string[2] { "AddUsing", "RemoveUsing" };
		foreach (string name26 in array)
		{
			Named(typeof(SilkSpool), name26, "SpoolUsingPrefix");
		}
		Patch(typeof(ToolItem).GetMethod("Unlock", new Type[2]
		{
			typeof(Action),
			typeof(ToolItem.PopupFlags)
		}), "ToolUnlockPrefix", null, "ToolUnlockFinalizer", "ToolUnlockTranspiler");
		Named(typeof(ToolItem), "SetUnlockedTestsComplete", "PrimaryPrefix", null, "ScopeFinalizer");
		Named(typeof(ToolCrest), "Unlock", "PrimaryPrefix", "CrestUnlockedPostfix", "ScopeFinalizer");
		Named(typeof(ParticleDamageHero), "Start", null, "ParticleDamageStarted");
		Named(typeof(ParticleDamageHero), "OnParticleTrigger", "ParticleDamageTrigger");
		Patch(typeof(HeroBox).GetMethod("TakeDamageFromDamager", BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), "FriendlyFirePrefix", null, null, "ContactCooldownTranspiler");
		Patch(typeof(HeroDownAttack).GetMethod("ContinueBounceTrigger", BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), null, null, null, "BounceCooldownTranspiler");
		Patch(typeof(BouncePod).GetMethod("DoBounce", BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), null, null, null, "BounceCooldownTranspiler");
		array2 = new Type[15]
		{
			typeof(ConveyorSpeedZone),
			typeof(EnemyUpdraftRegion),
			typeof(GrassBehaviour),
			typeof(GrassCut),
			typeof(BreakableObject),
			typeof(BreakableInfectedVine),
			typeof(InfectedBurstLarge),
			typeof(InfectedBurstSmall),
			typeof(HeroBouncer),
			typeof(ObjectBounce),
			typeof(StalactiteControl),
			typeof(ThunkTarget),
			typeof(RestBench),
			typeof(LiftPlatform),
			typeof(KillOnContact)
		};
		for (int i = 0; i < array2.Length; i++)
		{
			methods = array2[i].GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			foreach (MethodInfo methodInfo6 in methods)
			{
				if ((methodInfo6.Name.StartsWith("OnTrigger", StringComparison.Ordinal) || methodInfo6.Name.StartsWith("OnCollision", StringComparison.Ordinal)) && methodInfo6.GetMethodBody() != null)
				{
					Patch(methodInfo6, "WorldColliderPrefix", null, "ScopeFinalizer");
				}
			}
		}
		Named(typeof(WalkArea), "OnTriggerEnter2D", "WalkEnter");
		Named(typeof(WalkArea), "OnTriggerStay2D", "WalkEnter");
		Named(typeof(WalkArea), "OnTriggerExit2D", "WalkExit");
		Named(typeof(WalkArea), "OnDisable", "WalkDisable");
		Named(typeof(HazardRespawnTrigger), "OnTriggerEnter2D", "HazardPrefix");
		Named(typeof(WaterfallRegion), "OnTriggerEnter2D", "WaterfallEnter");
		Named(typeof(WaterfallRegion), "OnTriggerExit2D", "WaterfallExit");
		Named(typeof(WaterfallRegion), "FixedUpdate", "WaterfallTick");
		Named(typeof(ConveyorZone), "OnTriggerEnter2D", "ConveyorEnter");
		Named(typeof(ConveyorZone), "OnTriggerExit2D", "ConveyorExit");
		Named(typeof(ConveyorZone), "OnDisable", "ConveyorDisable");
		Named(typeof(ConveyorZone), "SetSpeed", null, "ConveyorChanged");
		foreach (Type item2 in from t in typeof(tk2dBaseSprite).Assembly.GetTypes()
			where typeof(tk2dBaseSprite).IsAssignableFrom(t)
			select t)
		{
			methods = item2.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			foreach (MethodInfo methodInfo7 in methods)
			{
				if (methodInfo7.Name == "UpdateMaterial" && !methodInfo7.IsAbstract && methodInfo7.GetMethodBody() != null)
				{
					Patch(methodInfo7, null, "AppearanceSpritePostfix");
				}
			}
		}
		Named(typeof(SurfaceWaterRegion), "OnTriggerEnter2D", "WaterEnter");
		Named(typeof(SurfaceWaterRegion), "OnTriggerExit2D", "WaterExit");
		Named(typeof(SurfaceWaterRegion), "OnDisable", "WaterDisable");
		Named(typeof(SurfaceWaterRegion), "TryReentry", "WaterReentry");
		InstallSurfaceEffects();
		Patch(typeof(SurfaceWaterRegion).GetProperty("InsideCount").GetMethod, "WaterCount");
		array = new string[5] { "SetUpdraft", "SetSliding", "SetSprint", "SetWallSprint", "ShorterDetach" };
		foreach (string name27 in array)
		{
			Named(typeof(CameraTarget), name27, "PrimaryCameraTarget");
		}
		Named(typeof(CameraTargetMethods), "SendMethod", "CameraTargetMethodPrefix", null, "ScopeFinalizer");
		Named(typeof(DeliveryQuestItem), "BreakTimedNoEffects", "InitializingGuard");
		Named(typeof(HeroController), "SetupDeliveryItems", "DeliverySetupPrefix");
		Named(typeof(HeroController), "TickDeliveryItems", "DeliveryTickPrefix");
		Named(typeof(HeroController), "GetDeliveryTimers", "DeliveryTimersPrefix");
		Named(typeof(DeliveryQuestItem), "OnCollected", "DeliveryCollectedPrefix");
		Named(typeof(DeliveryQuestItem), "OnTaken", null, "DeliveryTakenPostfix");
		Patch(typeof(DeliveryQuestItem).GetMethod("TakeHit", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[1] { typeof(int) }, null), "DeliveryHitPrefix");
	}

	internal void EnsureActorTypes(GameObject root)
	{
		Component[] componentsInChildren = root.GetComponentsInChildren<Component>(includeInactive: true);
		foreach (Component component in componentsInChildren)
		{
			if ((bool)component)
			{
				Type type = component.GetType();
				while (type != null && type != typeof(MonoBehaviour))
				{
					ScanActorType(type);
					type = type.BaseType;
				}
			}
		}
	}

	internal void EnsureInventoryTypes(GameObject root)
	{
		MonoBehaviour[] componentsInChildren = root.GetComponentsInChildren<MonoBehaviour>(includeInactive: true);
		foreach (MonoBehaviour monoBehaviour in componentsInChildren)
		{
			if ((bool)monoBehaviour)
			{
				Type type = monoBehaviour.GetType();
				while (type != null && type != typeof(MonoBehaviour))
				{
					ScanInventoryType(type);
					type = type.BaseType;
				}
			}
		}
	}

	private void ScanInventoryType(Type type)
	{
		if (type.Assembly != typeof(InventoryPaneList).Assembly || type.IsGenericType || !inventoryTypes.Add(type))
		{
			return;
		}
		MethodInfo[] methods = type.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
		foreach (MethodInfo methodInfo in methods)
		{
			if (methodInfo.IsAbstract || methodInfo.ContainsGenericParameters || methodInfo.GetMethodBody() == null)
			{
				continue;
			}
			MethodBase method = methodInfo;
			string prefix;
			if (methodInfo.Name == "PaneStart" && typeof(InventoryPaneBase).IsAssignableFrom(type))
			{
				prefix = "InteractionPaneStartPrefix";
			}
			else
			{
				string text;
				if (methodInfo.Name == "PaneEnd" && typeof(InventoryPaneBase).IsAssignableFrom(type))
				{
					text = "InteractionPaneEndPrefix";
				}
				else
				{
					string text2;
					if (methodInfo.Name == "Update" && (type == typeof(InventoryPaneInput) || type == typeof(UISelectionList) || type == typeof(ShopSubItemSelection) || type == typeof(SimpleShopMenu) || type == typeof(MapMarkerMenu)))
					{
						text2 = "InventoryInputScopePrefix";
					}
					else
					{
						bool flag = type == typeof(InventoryPaneInput);
						if (flag)
						{
							string name = methodInfo.Name;
							bool flag2 = ((name == "OnEnable" || name == "OnDisable") ? true : false);
							flag = flag2;
						}
						text2 = (flag ? "InventoryInputLifecyclePrefix" : "InventoryScopePrefix");
					}
					text = text2;
				}
				prefix = text;
			}
			Patch(method, prefix, null, "ScopeFinalizer");
		}
	}

	private void ScanActorType(Type type)
	{
		if (type.IsGenericType || type.ContainsGenericParameters || (type.Assembly != typeof(HeroController).Assembly && type != typeof(PlayMakerFSM) && type != typeof(tk2dSpriteAnimator)) || !scanned.Add(type))
		{
			return;
		}
		bool flag = type == typeof(HeroController) || type == typeof(HeroAnimationController) || type == typeof(HeroWaterController) || type == typeof(HeroBox) || type == typeof(HeroVibrationController) || type == typeof(HeroTalkAnimation) || type == typeof(HeroChargeEffects) || type == typeof(CollectableItemHeroReaction) || type == typeof(VibrationPlayer);
		MethodInfo[] methods = type.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
		foreach (MethodInfo methodInfo in methods)
		{
			if (methodInfo.IsSpecialName || methodInfo.ContainsGenericParameters || methodInfo.IsAbstract || methodInfo.GetMethodBody() == null || (!flag && !Messages.Contains(methodInfo.Name) && !methodInfo.Name.StartsWith("OnAnimation", StringComparison.Ordinal) && !typeof(IEnumerator).IsAssignableFrom(methodInfo.ReturnType)))
			{
				continue;
			}
			if (type == typeof(HeroChargeEffects))
			{
				Patch(methodInfo, "ChargeOwnerPrefix", typeof(IEnumerator).IsAssignableFrom(methodInfo.ReturnType) ? "RoutinePostfix" : null, "ScopeFinalizer");
				continue;
			}
			bool flag2 = type == typeof(HeroController);
			if (flag2)
			{
				string name = methodInfo.Name;
				bool flag3 = ((name == "Die" || name == "DieFromHazard") ? true : false);
				flag2 = flag3;
			}
			if (flag2)
			{
				Patch(methodInfo, "DeathPrefix", "DeathPostfix", "DeathFinalizer");
				continue;
			}
			flag2 = type == typeof(HeroController);
			if (flag2)
			{
				string name = methodInfo.Name;
				bool flag3 = ((name == "Awake" || name == "Start") ? true : false);
				flag2 = flag3;
			}
			if (flag2)
			{
				Patch(methodInfo, "ScopePrefix", (methodInfo.Name == "Start") ? "StartedPostfix" : null, "RoomActorInitFinalizer");
				continue;
			}
			flag2 = type == typeof(HeroController);
			if (flag2)
			{
				string name = methodInfo.Name;
				bool flag3 = ((name == "Update" || name == "FixedUpdate") ? true : false);
				flag2 = flag3;
			}
			if (flag2)
			{
				Patch(methodInfo, "WeakHeroLoopPrefix", null, "WeakHeroLoopFinalizer", (methodInfo.Name == "Update") ? "NailChargeHoldTranspiler" : "BoundedSilkRegenTranspiler");
				continue;
			}
			if (type == typeof(HeroController) && methodInfo.Name == "TickFrostEffect")
			{
				Patch(methodInfo, "FrostTickPrefix", null, "ScopeFinalizer");
				continue;
			}
			if (type == typeof(HeroController) && methodInfo.Name == "MaxRegenSilk")
			{
				Patch(methodInfo, "ScopePrefix", null, "ScopeFinalizer", "BoundedSilkRegenTranspiler");
				continue;
			}
			flag2 = type == typeof(HeroController);
			if (flag2)
			{
				string name = methodInfo.Name;
				bool flag3 = ((name == "Invulnerable" || name == "StartRecoil") ? true : false);
				flag2 = flag3;
			}
			if (flag2)
			{
				Patch(methodInfo, "ScopePrefix", "DamageWindowPostfix", "ScopeFinalizer");
				continue;
			}
			if (type == typeof(HeroController) && methodInfo.Name == "LookForQueueInput")
			{
				Patch(methodInfo, "ScopePrefix", null, "ScopeFinalizer", "InteractionQueueTranspiler");
				continue;
			}
			if (type == typeof(HeroController) && methodInfo.Name == "CanNailArt")
			{
				Patch(methodInfo, "NailArtPrefix", "NailArtPostfix", "ScopeFinalizer");
				continue;
			}
			flag2 = type == typeof(HeroController);
			if (flag2)
			{
				bool flag3;
				switch (methodInfo.Name)
				{
				case "RelinquishControl":
				case "RelinquishControlNotVelocity":
				case "RegainControl":
					flag3 = true;
					break;
				default:
					flag3 = false;
					break;
				}
				flag2 = flag3;
			}
			if (flag2)
			{
				Patch(methodInfo, "ControlTracePrefix", "ControlTracePostfix", "ScopeFinalizer", (methodInfo.Name == "RegainControl" && methodInfo.GetParameters().Length == 1) ? "InteractionRegainTranspiler" : null);
				continue;
			}
			if (type == typeof(HeroController) && methodInfo.Name == "StopAnimationControl")
			{
				Patch(methodInfo, "WeakAnimationStopPrefix", "WeakAnimationStopPostfix", "WeakAnimationStopFinalizer");
				continue;
			}
			flag2 = type == typeof(HeroController);
			if (flag2)
			{
				string name = methodInfo.Name;
				bool flag3 = ((name == "AddInputBlocker" || name == "RemoveInputBlocker") ? true : false);
				flag2 = flag3;
			}
			if (flag2)
			{
				Patch(methodInfo, "BlockerTracePrefix", "BlockerTracePostfix", "ScopeFinalizer");
			}
			else if (type == typeof(HeroController) && methodInfo.Name == "TakeDamage" && methodInfo.GetParameters().Length == 5)
			{
				Patch(methodInfo, "IncomingHitPrefix", "IncomingHitPostfix", "IncomingHitFinalizer", "IncomingDamageTranspiler");
			}
			else if (type == typeof(HeroController) && methodInfo.Name == "SetState")
			{
				Patch(methodInfo, "HeroStateTracePrefix", null, "ScopeFinalizer");
			}
			else
			{
				NativeHooks nativeHooks = this;
				MethodInfo method = methodInfo;
				string? postfix;
				if (type == typeof(HeroController) && methodInfo.Name == "IsInputBlocked")
				{
					postfix = "WaitingInputPostfix";
				}
				else if (type == typeof(HeroController) && methodInfo.Name == "IsPaused")
				{
					postfix = "InventoryPausedPostfix";
				}
				else if (type == typeof(HeroController) && methodInfo.Name == "CanOpenInventory")
				{
					postfix = "InventoryCanOpenPostfix";
				}
				else
				{
					postfix = (typeof(IEnumerator).IsAssignableFrom(methodInfo.ReturnType) ? "RoutinePostfix" : null);
				}
				nativeHooks.Patch(method, "ScopePrefix", postfix, "ScopeFinalizer");
			}
		}
	}

	private static bool ChargeOwnerPrefix(HeroChargeEffects __instance, MethodBase __originalMethod, out NativeContext.Lease __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return true;
		}
		if (ChargeEffectsOwnership.Known(__instance))
		{
			return ChargeEffectsOwnership.Enter(active, __instance, out __state);
		}
		if (active.RetiredSource(__instance.gameObject))
		{
			return false;
		}
		return ScopePrefix(__instance, __originalMethod, out __state);
	}

	private static bool ScopePrefix(object __instance, MethodBase __originalMethod, out NativeContext.Lease __state)
	{
		__state = default;
		HangWatchdog.Mark(__originalMethod, __instance);
		if (SequenceMirror.Replaying)
		{
			return true;
		}
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return true;
		}
		bool flag = __instance is YesNoBox;
		if (flag)
		{
			string name = __originalMethod.Name;
			bool flag2 = ((name == "SelectYes" || name == "SelectNo") ? true : false);
			flag = flag2;
		}
		if (flag && !MenuWindows.Allows(active, __instance))
		{
			return false;
		}
		bool flag3 = MenuWindows.TryOwner(active, __instance, out PlayerSlot owner);
		if (flag3 && owner == null)
		{
			return false;
		}
		if (!flag3 && __instance is Fsm)
		{
			PartyInteractionRouting interactionRouting = active.InteractionRouting;
			if (interactionRouting != null && interactionRouting.StaleMenu(__instance))
			{
				return false;
			}
		}
		flag = __instance is Fsm machine && !WeakWalkGraph.Permitted(machine);
		if (flag)
		{
			bool flag2;
			switch (__originalMethod.Name)
			{
			case "OnExit":
			case "OnDisable":
			case "OnDestroy":
			case "Stop":
			case "StopAndReset":
				flag2 = true;
				break;
			default:
				flag2 = false;
				break;
			}
			flag = !flag2;
		}
		if (flag)
		{
			return false;
		}
		PlayerSlot playerSlot = ((!(__instance is Fsm fsm)) ? null : (active.FleaGames?.ScopeOwner(fsm) ?? active.Benches?.BenchOwner(fsm) ?? active.Transports?.Menus.Departure.Owner(fsm)));
		bool flag4 = __instance is Fsm fsm2 && SceneHeroBindings.Discover(active, fsm2);
		if (__instance is Fsm fsm3 && ActorFsmOwnership.TryOwner(active, fsm3, out PlayerSlot player) && player == null)
		{
			return false;
		}
		if (playerSlot == null && __instance is Fsm fsm4 && !ActorFsmOwnership.TryOwner(active, fsm4, out PlayerSlot _) && NativeControlOwners.TryOwner(active, fsm4, out PlayerSlot player3) && player3 == null)
		{
			return false;
		}
		PartyTransitions transitions = active.Transitions;
		flag = transitions != null && transitions.Lifetimes.KnownReader(__instance) && active.Transitions.Lifetimes.For(__instance) == null;
		if (flag)
		{
			string name = __originalMethod.Name;
			bool flag2 = ((name == "OnDisable" || name == "OnDestroy") ? true : false);
			flag = !flag2;
		}
		if (flag)
		{
			return false;
		}
		bool flag5 = active.Transitions?.Lifetimes.TerminalReader(__instance) ?? false;
		PlayerSlot playerSlot2 = ((spawning > 0) ? null : (owner ?? playerSlot ?? (flag5 ? active.Transitions.Lifetimes.For(__instance) : active.Resolve(__instance))));
		bool targetSelection = false;
		PlayerSlot playerSlot3 = owner ?? active.Inventory.For(__instance);
		if (playerSlot2 == null)
		{
			playerSlot2 = playerSlot3;
		}
		if (playerSlot2 == null)
		{
			playerSlot2 = active.Transports?.Menus.For(__instance);
		}
		if (playerSlot2 == null)
		{
			playerSlot2 = active.Transitions?.Lifetimes.For(__instance);
		}
		if (playerSlot2 == null)
		{
			playerSlot2 = active.InteractionRouting?.For(__instance);
		}
		if (playerSlot2 == null && __instance is Fsm f && __originalMethod.Name == "Update")
		{
			playerSlot2 = active.Inventory.Listen(f);
			if (playerSlot2 != null)
			{
				playerSlot3 = playerSlot2;
			}
		}
		if (((playerSlot2 == null) & flag4) && active.Context.IsTargetSelection)
		{
			playerSlot2 = active.Primary;
		}
		if (playerSlot2 == null && !flag4 && __instance is Fsm fsm5 && (bool)fsm5.Owner)
		{
			if (active.IsHud(fsm5.Owner))
			{
				playerSlot2 = active.Primary;
			}
			else if (active.Context.Current == null || active.Context.IsTargetSelection)
			{
				playerSlot2 = active.Enemies.For(fsm5.Owner);
				targetSelection = playerSlot2 != null;
			}
		}
		if (playerSlot2 == null)
		{
			return true;
		}
		InteractableBase interactableBase = __instance as InteractableBase;
		flag = (object)interactableBase != null;
		if (flag)
		{
			bool flag2;
			switch (__originalMethod.Name)
			{
			case "SendEvent":
			case "OnStartDialogue":
			case "OnStartingDialogue":
				flag2 = true;
				break;
			default:
				flag2 = false;
				break;
			}
			flag = flag2;
		}
		if (flag)
		{
			active.InteractionRouting?.BindTargets(interactableBase);
		}
		string name2 = __originalMethod.Name;
		flag = !flag5 && playerSlot3 == null;
		if (flag)
		{
			bool flag2;
			switch (name2)
			{
			case "LateFixedUpdate":
			case "OnTriggerStay2D":
			case "Update":
			case "FixedUpdate":
			case "LateUpdate":
			case "OnUpdate":
			case "OnFixedUpdate":
			case "OnLateUpdate":
			case "OnTriggerEnter2D":
			case "OnCollisionEnter2D":
			case "OnCollisionStay2D":
				flag2 = true;
				break;
			default:
				flag2 = false;
				break;
			}
			flag = flag2;
		}
		if (flag)
		{
			if (!playerSlot2.Down && !playerSlot2.Suspended && !playerSlot2.WaitingForExit && playerSlot2.Error.Length <= 0)
			{
				PartyTransports transports = active.Transports;
				if (transports == null || !transports.Has(playerSlot2))
				{
					if (playerSlot2.Index == 0)
					{
						goto IL_060f;
					}
					if (!playerSlot2.Ready || active.RoomReady)
					{
						PartyRoomArrival arrival = active.Arrival;
						if (arrival == null || !arrival.Holds(playerSlot2))
						{
							goto IL_060f;
						}
					}
				}
			}
			goto IL_061e;
		}
		goto IL_0620;
		IL_061e:
		return false;
		IL_0620:
		__state = active.Context.Enter(playerSlot2, targetSelection);
		if (__instance is HeroController)
		{
			active.UpdateQueue(playerSlot2);
		}
		return true;
		IL_060f:
		if (active.Rescue.IsGhost(playerSlot2))
		{
			goto IL_061e;
		}
		goto IL_0620;
	}

	private static void ParticleScaleEnabled(SetParticleScale __instance)
	{
		LocalSession? active = LocalSession.Active;
		if (active != null && active.Bound)
		{
			ParticleScaleLifecycle.Refresh(__instance, enabled: true);
		}
	}

	private static bool ParticleScaleUpdate(SetParticleScale __instance)
	{
		LocalSession? active = LocalSession.Active;
		if (active == null || !active.Bound)
		{
			return true;
		}
		if ((object)__instance == null)
		{
			return false;
		}
		if (!__instance)
		{
			ParticleScaleLifecycle.RemoveDead(__instance);
			return false;
		}
		ParticleScaleLifecycle.Refresh(__instance, enabled: false);
		return true;
	}

	private static bool SlideContactPrefix(SlideSurface __instance, Collider2D collision, MethodBase __originalMethod, out NativeContext.Lease __state)
	{
		__state = default;
		LocalSession localSession = NativeSession();
		if (localSession == null || !localSession.Bound || localSession.Slides == null)
		{
			return true;
		}
		PlayerSlot playerSlot = localSession.Resolve(collision);
		if (playerSlot != null && (!collision || (object)collision.gameObject != playerSlot.Hero.gameObject))
		{
			return false;
		}
		return localSession.Slides.Contact(__instance, playerSlot, localSession.RetiredSource(collision ? collision.gameObject : null), __originalMethod.Name, out __state);
	}

	private static bool SlideOwnerPrefix(SlideSurface __instance, MethodBase __originalMethod, out NativeContext.Lease __state)
	{
		__state = default;
		bool flag;
		switch (__originalMethod.Name)
		{
		case "OnEnable":
		case "OnDisable":
		case "OnDestroy":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		LocalSession localSession = (flag ? LocalSession.Active : NativeSession());
		if (localSession != null && localSession.Bound && localSession.Slides != null)
		{
			return localSession.Slides.Scope(__instance, __originalMethod.Name, out __state);
		}
		return true;
	}

	private static void SlideDestroyedPostfix(SlideSurface __instance)
	{
		LocalSession.Active?.Slides?.Forget(__instance);
	}

	private static bool SlideQueryPrefix(MethodBase __originalMethod, ref bool __result)
	{
		LocalSession localSession = NativeSession();
		if (localSession == null || !localSession.Bound || localSession.Slides == null)
		{
			return true;
		}
		localSession.Slides.Query(__originalMethod.Name, out __result);
		return false;
	}

	private static bool PersonalScreenStatusPrefix()
	{
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = active?.Context.Current;
		if (active != null && active.Bound && playerSlot != null && !active.Context.IsTargetSelection)
		{
			return playerSlot.Index == 0;
		}
		return true;
	}

	// A scene script that took "the hero" before co-op bound (Tut_01's lying-down intro) is not bound to
	// any player, so its closing RegainControl followed whatever context it ran in and could land on a
	// free P2 while P1 stayed on the ground. A scene-script RegainControl aimed at a player who is not
	// held, while exactly one other player is held (and not resting at a bench), goes to that player,
	// and the script is bound to them for the rest of its run.
	private static bool RedirectSceneRegain(LocalSession active, HeroController hero, PlayerSlot receiver, Fsm? machine, MethodBase method, object[] args)
	{
		if (SequenceMirror.Replaying || ShadowScripts.Driving || ShadowScripts.IsShadow(machine) || machine == null || hero.controlReqlinquished || !machine.GameObject || active.Resolve(machine.GameObject) != null || active.InteractionRouting.HasBinding(machine))
		{
			return false;
		}
		PlayerSlot? held = null;
		int count = 0;
		foreach (PlayerSlot slot in active.Slots)
		{
			if (slot != receiver && slot.Requested && active.IsCurrent(slot) && (bool)slot.Hero && slot.Hero.controlReqlinquished && slot.Data != null && !slot.Data.atBench)
			{
				held = slot;
				count++;
			}
		}
		if (count != 1 || held == null)
		{
			return false;
		}
		// Leave players alone who are held by an interaction (dialogue, shop, bench) or by another script.
		string? otherScript = SceneScriptHolds.HolderOf(held);
		if ((bool)InteractManager.BlockingInteractable || GenericMessageCanvas.IsActive || (otherScript != null && otherScript != machine.GameObject.name + "/" + machine.Name))
		{
			active.ReportFlow("control", "scene script " + machine.GameObject.name + "/" + machine.Name + " regained free P" + (receiver.Index + 1) + " while P" + (held.Index + 1) + " is held by " + (otherScript ?? "an interaction") + "; not redirected", held.Index + 1);
			return false;
		}
		active.ReportFlow("control", "scene script " + machine.GameObject.name + "/" + machine.Name + " state=" + machine.ActiveStateName + " returned control to free P" + (receiver.Index + 1) + "; redirected to held P" + (held.Index + 1), held.Index + 1);
		try
		{
			ActorFsmOwnership.BindScene(active, held, machine);
		}
		catch (Exception ex)
		{
			active.ReportFlow("control", "could not bind redirected scene script: " + ex.GetBaseException().Message, held.Index + 1);
		}
		using (active.Context.Enter(held))
		{
			method.Invoke(held.Hero, args);
		}
		return true;
	}

	private static bool ControlTracePrefix(HeroController __instance, MethodBase __originalMethod, object[] __args, out NativeContext.Lease __state)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && active.Trace?.Enabled == true && ((__originalMethod.Name == "RegainControl") ? __instance.controlReqlinquished : (!__instance.controlReqlinquished)))
		{
			active.Trace.ControlBoundary(active, __instance, __originalMethod.Name, "before");
			PlayerSlot playerSlot = active.Resolve(__instance);
			PlayerSlot current = active.Context.Current;
			active.Trace.Record("control", __originalMethod.Name + " source=" + ((current == null) ? "native" : ("P" + (current.Index + 1))) + " selection=" + active.Context.IsTargetSelection + " | " + new StackTrace(1, fNeedFileInfo: false), (playerSlot != null) ? (playerSlot.Index + 1) : 0);
		}
		bool flag = ScopePrefix(__instance, __originalMethod, out __state);
		try
		{
			if (!flag)
			{
				return false;
			}
			SharedWeakness.BeforeNativeControl(__instance);
			if (active == null || !active.Bound)
			{
				return true;
			}
			Fsm executingMachine = FsmOrigins.ExecutingMachine;
			PlayerSlot playerSlot2 = active.Resolve(__instance);
			if (playerSlot2 != null)
			{
				NativeControlOwners.CaptureCurrent(active, playerSlot2, __originalMethod.Name);
				if (__originalMethod.Name == "RegainControl" && RedirectSceneRegain(active, __instance, playerSlot2, executingMachine, __originalMethod, __args))
				{
					return false;
				}
				if (__originalMethod.Name == "RegainControl")
				{
					PartyFleaGames fleaGames = active.FleaGames;
					if (fleaGames != null && !fleaGames.PrepareNativeRelease(executingMachine, playerSlot2))
					{
						return false;
					}
				}
			}
			if (__originalMethod.Name.StartsWith("RelinquishControl", StringComparison.Ordinal))
			{
				SharedWeakness.Boundary(active, __instance, __originalMethod.Name, executingMachine);
			}
			WeakEventRecovery.BeforeControl(active, __instance, __originalMethod.Name, executingMachine);
			return true;
		}
		catch
		{
			__state.Dispose();
			__state = default;
			throw;
		}
	}

	private static bool BlockerTracePrefix(HeroController __instance, object blocker, MethodBase __originalMethod, out NativeContext.Lease __state)
	{
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = active?.Resolve(__instance);
		__state = default;
		FsmStateAction action = FsmOrigins.Action;
		bool flag = ((action is AddHeroInputBlocker || action is RemoveHeroInputBlocker) ? true : false);
		Fsm origin = (flag ? FsmOrigins.ExecutingMachine : null);
		if (active != null && active.InteractionRouting?.RouteInputBlock(__instance, blocker, origin, __originalMethod.Name == "AddInputBlocker") == false)
		{
			return false;
		}
		if (active != null && active.Trace?.Enabled == true && playerSlot != null)
		{
			active.Trace.Record("input-blocker", __originalMethod.Name + " token=" + (blocker?.GetType().FullName ?? "null") + " | " + new StackTrace(1, fNeedFileInfo: false), playerSlot.Index + 1);
		}
		return ScopePrefix(__instance, __originalMethod, out __state);
	}

	private static bool HeroStateTracePrefix(HeroController __instance, ActorStates newState, MethodBase __originalMethod, out NativeContext.Lease __state)
	{
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = active?.Resolve(__instance);
		if (active != null && active.Trace?.Enabled == true && playerSlot != null && newState == ActorStates.no_input && __instance.hero_state != newState)
		{
			active.Trace.Record("no-input-request", "SetState " + __instance.hero_state.ToString() + " -> " + newState.ToString() + " | " + new StackTrace(1, fNeedFileInfo: false), playerSlot.Index + 1);
		}
		return ScopePrefix(__instance, __originalMethod, out __state);
	}

	private static bool FsmEventPrefix(object __instance, MethodBase __originalMethod, object[] __args, out NativeContext.Lease __state)
	{
		__state = default;
		HangWatchdog.Mark(__originalMethod, __instance);
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return true;
		}
		string text = null;
		foreach (object obj in __args)
		{
			if (obj is string text2)
			{
				text = text2;
			}
			else if (obj is FsmEvent fsmEvent)
			{
				text = fsmEvent.Name;
			}
		}
		PartyDeath death = active.Death;
		if (death != null && death.BlockNotification(active.Resolve(__instance), active.Context.Current ?? active.Primary, text))
		{
			return false;
		}
		if (text != null && PersonalEvents.Contains(text))
		{
			PlayerSlot target = active.Resolve(__instance) ?? active.Inventory.For(__instance);
			if (!PersonalNotificationAllowed(active, target))
			{
				return false;
			}
		}
		return ScopePrefix(__instance, __originalMethod, out __state);
	}

	internal static bool PersonalNotificationAllowed(LocalSession session, PlayerSlot? target)
	{
		PlayerSlot playerSlot = (session.Context.IsTargetSelection ? null : session.Context.Current);
		if (playerSlot == null || playerSlot.Index == 0)
		{
			if (target != null)
			{
				return target.Index == 0;
			}
			return true;
		}
		return target == playerSlot;
	}

	private static Exception? ScopeFinalizer(Exception? __exception, NativeContext.Lease __state)
	{
		LocalSession active = LocalSession.Active;
		try
		{
			if (__exception != null)
			{
				active?.Trace?.Record("native-exception", __exception.ToString(), (active.Context.Current?.Index ?? (-1)) + 1);
				PlayerSlot playerSlot = active?.Context.Current;
				if (playerSlot != null && playerSlot.Index != 0 && !active.Context.IsTargetSelection)
				{
					playerSlot.Error = __exception.GetType().Name + ": " + __exception.Message;
				}
			}
		}
		finally
		{
			__state.Dispose();
		}
		return __exception;
	}

	private static void FsmTracePostfix(Fsm __instance)
	{
		LocalSession active = LocalSession.Active;
		if (active?.Trace == null)
		{
			return;
		}
		try
		{
			active.Trace.FsmState(active, __instance);
		}
		catch (Exception)
		{
		}
	}

	private static LocalSession? NativeSession()
	{
		LocalSession active = LocalSession.Active;
		if (active == null || !active.NativeStateCurrent)
		{
			return null;
		}
		return active;
	}

	private static bool CancelCancellablesPrefix()
	{
		LocalSession localSession = NativeSession();
		if (localSession == null || localSession.Context.IsTargetSelection)
		{
			return true;
		}
		localSession.Cancellations.Cancel(localSession.Context.Current ?? localSession.Primary);
		return false;
	}

	private static void PrimaryPrefix(out NativeContext.Lease __state)
	{
		LocalSession localSession = NativeSession();
		__state = localSession?.Context.Enter(localSession.Primary) ?? default(NativeContext.Lease);
	}

	private static void MemoryPrefix(GameManager __instance, out MemoryScope __state)
	{
		LocalSession localSession = NativeSession();
		__state = ((localSession == null || (object)localSession.Manager != __instance) ? default(MemoryScope) : new MemoryScope(localSession, localSession.Context.Enter(localSession.Primary)));
	}

	private static void MemoryPostfix(MemoryScope __state)
	{
		LocalSession session = __state.Session;
		if (session != null && session == LocalSession.Active)
		{
			session.Memories.Observe(__state.Before, session.Primary.Data.HasStoredMemoryState);
		}
	}

	private static Exception? MemoryFinalizer(Exception? __exception, MemoryScope __state)
	{
		return ScopeFinalizer(__exception, __state.Lease);
	}

	private static void BindHealthPrefix(PlayerData __instance, int amount, out BindPayout? __state)
	{
		__state = null;
		LocalSession localSession = NativeSession();
		PlayerSlot playerSlot = localSession?.Context.Current ?? localSession?.Primary;
		if (localSession != null && playerSlot != null && playerSlot.Data == __instance && amount > 0 && playerSlot.Hero.cState.isBinding && localSession.Healing.Donor(playerSlot))
		{
			__state = new BindPayout
			{
				Session = localSession,
				Player = playerSlot,
				Data = playerSlot.Data,
				Handle = playerSlot.Handle,
				Before = playerSlot.Data.health,
				Amount = amount
			};
		}
	}

	private static void BindHealthIntPrefix(PlayerData __instance, string intName, int amount, out BindPayout? __state)
	{
		__state = null;
		if (intName == "health")
		{
			BindHealthPrefix(__instance, amount, out __state);
		}
	}

	private static void BindHealthPostfix(BindPayout? __state)
	{
		if (__state != null && LocalSession.Active == __state.Session && !(__state.Player.Handle != __state.Handle) && __state.Session.IsCurrent(__state.Player) && __state.Player.Data == __state.Data)
		{
			PlayerSlot player = __state.Player;
			player.Data.health = Math.Min(player.Data.health, player.Data.CurrentMaxHealth);
			__state.Session.Healing.Overflow(player, __state.Before, __state.Amount);
		}
	}

	private static void BindFullHealthRead(GetPlayerDataInt __instance)
	{
		LocalSession localSession = NativeSession();
		PlayerSlot playerSlot = localSession?.Context.Current ?? localSession?.Primary;
		if (localSession != null && playerSlot != null && !(__instance.intName?.Value != "health") && __instance.storeValue != null && playerSlot.Data.health >= playerSlot.Data.CurrentMaxHealth && localSession.Healing.Select(playerSlot) != null)
		{
			PlayMakerFSM spellControl = playerSlot.Hero.spellControl;
			if ((bool)spellControl && __instance.Fsm == spellControl.Fsm)
			{
				__instance.storeValue.Value = Math.Max(0, playerSlot.Data.CurrentMaxHealth - 1);
			}
		}
	}

	private static void MemoryHealPostfix()
	{
		NativeSession()?.Memories.QueueFullHeal();
	}

	private static void StoryCrestPrefix(ToolCrest crest, bool markTemp, bool removeTools, out StoryScope __state)
	{
		__state = default;
		LocalSession localSession = NativeSession();
		if (localSession != null)
		{
			NativeContext.Lease lease = (localSession.Context.IsTargetSelection ? localSession.Context.Enter(localSession.Primary) : default(NativeContext.Lease));
			__state = new StoryScope(lease, null);
			PlayerSlot playerSlot = localSession.Context.Current ?? localSession.Primary;
			if (playerSlot.Index <= 0 || !playerSlot.Initializing)
			{
				string requested;
				if ((object)crest == null)
				{
					requested = "";
				}
				else
				{
					requested = (crest ? crest.name : "");
				}
				__state = new StoryScope(lease, localSession.StoryEquipment.Before(playerSlot, requested, markTemp, removeTools));
			}
		}
	}

	private static Exception? StoryCrestFinalizer(Exception? __exception, StoryScope __state)
	{
		try
		{
			if (__exception == null)
			{
				NativeSession()?.StoryEquipment.Completed(__state.Change);
			}
		}
		catch (Exception ex)
		{
			LocalSession active = LocalSession.Active;
			if (active != null)
			{
				active.StoryEquipment.LastError = ex.ToString();
			}
		}
		return ScopeFinalizer(__exception, __state.Lease);
	}

	private static void CrestUnlockedPostfix(ToolCrest __instance)
	{
		LocalSession localSession = NativeSession();
		if (localSession != null)
		{
			CrestVersions.Unlocked(localSession, __instance);
		}
	}

	private static bool BeginTransitionPrefix(GameManager __instance, out NativeContext.Lease __state)
	{
		__state = default;
		if (!TransitionLifetimes.BeginWorld(__instance))
		{
			return false;
		}
		LocalSession active = LocalSession.Active;
		__state = active?.Context.Enter(active.Primary) ?? default(NativeContext.Lease);
		if (active != null && (object)active.Manager == __instance)
		{
			active.Transports?.Menus.Departure.WorldStarted();
		}
		active?.Transitions.CancelAll();
		return true;
	}

	private static bool TransitionPrefix(TransitionPoint __instance, Collider2D heroCollider, out ContactTransitionScope __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return true;
		}
		if (active.Context.IsTargetSelection)
		{
			return false;
		}
		if (!active.Transitions.Gate(__instance, heroCollider))
		{
			return false;
		}
		PlayerSlot playerSlot = active.Resolve(heroCollider);
		if (playerSlot != null)
		{
			__state.Lease = active.Context.Enter(playerSlot);
			__state.Activation = active.Transitions.Lifetimes.Begin(__instance, playerSlot);
		}
		return true;
	}

	private static Exception? ContactTransitionFinalizer(Exception? __exception, ContactTransitionScope __state)
	{
		try
		{
			TransitionLifetimes.Activation activation = __state.Activation;
			if (activation != null)
			{
				__exception = activation.Owner.FinishContact(activation, __exception);
			}
		}
		finally
		{
			__exception = ScopeFinalizer(__exception, __state.Lease);
		}
		return __exception;
	}

	private static bool DoorPrefix(TransitionPoint __instance, out NativeContext.Lease __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return true;
		}
		if (active.Context.IsTargetSelection)
		{
			return false;
		}
		PlayerSlot playerSlot = active.Context.Current ?? active.Primary;
		if (!active.Transitions.Door(__instance, playerSlot))
		{
			return false;
		}
		__state = active.Context.Enter(playerSlot);
		active.Transitions.Lifetimes.Begin(__instance, playerSlot);
		return true;
	}

	private static void UnloadAddPrefix(GameManager __instance, ref Action value)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && (object)__instance == active.Manager && value != null)
		{
			value = active.UnloadCallbacks.Add(active.Context.Current, value, active.Context.IsTargetSelection);
		}
	}

	private static void UnloadRemovePrefix(GameManager __instance, ref Action value)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && (object)__instance == active.Manager && value != null)
		{
			value = active.UnloadCallbacks.Remove(active.Context.Current, value);
		}
	}

	private static bool InteractContactPrefix(InteractableBase __instance, Collider2D col, MethodBase __originalMethod)
	{
		string name = __originalMethod.Name;
		LocalSession active = LocalSession.Active;
		if (active != null && active.Trace?.Enabled == true && !name.StartsWith("Local", StringComparison.Ordinal))
		{
			PlayerSlot playerSlot = active.Resolve(col);
			if (playerSlot != null)
			{
				active.Trace.Record("interaction", __instance.GetType().Name + "/" + __instance.name + " " + name, playerSlot.Index + 1);
			}
		}
		return active?.Interactions.Contact(__instance, col, name.EndsWith("AddInside", StringComparison.Ordinal), name.StartsWith("Local", StringComparison.Ordinal)) ?? true;
	}

	private static bool InteractionInterruptedPrefix(out NativeContext.Lease __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return true;
		}
		PlayerSlot playerSlot = active.InteractionRouting.For(InteractManager.BlockingInteractable);
		if (playerSlot == null)
		{
			return true;
		}
		if ((active.Context.Current ?? active.Primary) != playerSlot)
		{
			return false;
		}
		__state = active.Context.Enter(playerSlot);
		return true;
	}

	private static bool InteractionRequestPrefix(InteractableBase __instance, out InteractionRequestScope __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			__state = new InteractionRequestScope(default);
			return true;
		}
		if (!active.InteractionRouting.Begin(__instance))
		{
			return false;
		}
		object request = active.InteractionRouting.Token(__instance);
		__state = new InteractionRequestScope(default, active, request);
		__state = new InteractionRequestScope(active.Context.Enter(active.InteractionRouting.For(__instance)), active, request);
		return true;
	}

	private static void InteractionQueuedPostfix(InteractableBase __instance, InteractionRequestScope __state)
	{
		if (__state.Accepted)
		{
			InteractionQueued(__instance);
		}
	}

	private static Exception? InteractionRequestFinalizer(Exception? __exception, InteractionRequestScope __state)
	{
		try
		{
			if (__exception != null && LocalSession.Active == __state.Session)
			{
				__state.Session?.InteractionRouting.Failed(__state.Request, __exception);
			}
		}
		finally
		{
			ScopeFinalizer(__exception, __state.Lease);
		}
		return __exception;
	}

	private static void InteractionQueued(InteractableBase source)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && active.InteractionRouting.For(source) == (active.Context.Current ?? active.Primary))
		{
			active.InteractionRouting.Queued(source);
		}
	}

	private static void InteractionCompletePostfix(InteractableBase __instance)
	{
		LocalSession.Active?.InteractionRouting.Complete(__instance);
	}

	private static void InteractionQuestionPrefix()
	{
		LocalSession.Active?.InteractionRouting.BindQuestion();
	}

	private static void InteractDisabledPrefix(InteractableBase __instance, out NativeContext.Lease __state)
	{
		LocalSession active = LocalSession.Active;
		__state = active?.Context.Enter(active.InteractionRouting.For(__instance)) ?? default(NativeContext.Lease);
		active?.Interactions.Disable(__instance);
		if (active != null)
		{
			ReceptacleUnlocks.Disable(active, __instance);
		}
		active?.InteractionRouting.Disabled(__instance);
	}

	private static bool InventoryListenPrefix(FsmStateAction __instance, out NativeContext.Lease __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return true;
		}
		if (!active.Inventory.NativeListener(__instance.Fsm))
		{
			return true;
		}
		if (active.Inventory.SuppressListener || active.Inventory.TrySeatedPrimaryShortcut() || active.Inventory.TryDirectShortcut())
		{
			return false;
		}
		__state = active.Context.Enter(active.Inventory.Listen(__instance.Fsm));
		return true;
	}

	private static bool QuickMapListenPrefix(FsmStateAction __instance, out NativeContext.Lease __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active == null || active.Context.Current != null)
		{
			return true;
		}
		__state = active.Context.Enter(QuickMapRouting.Owner(active));
		return true;
	}

	private static bool NativeUiReadPrefix()
	{
		LocalSession active = LocalSession.Active;
		if (active?.MenuInput == null)
		{
			return true;
		}
		if (active.Inventory.Active && active.Inventory.Owner == null)
		{
			return false;
		}
		PlayerSlot owner = active.Inventory.Owner ?? active.MenuInput.Owner(active.Input.inputActions);
		return active.MenuInput.Allows(owner);
	}

	private static bool InventoryInputScopePrefix(Component __instance, out NativeContext.Lease __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		TravelMenus.Activation activation = active?.Transports?.Menus.Input(__instance);
		bool flag = activation == null && active != null && MenuWindows.TryOwner(active, __instance, out PlayerSlot _);
		if (activation == null && ((active != null && !MenuWindows.Allows(active, __instance)) || (!flag && active != null && active.InteractionRouting?.MenuInputAllowed(__instance) == false)))
		{
			return false;
		}
		if (__instance is UISelectionList instance && !UiListActive.Get(instance))
		{
			return false;
		}
		PlayerSlot playerSlot = activation?.Initiator ?? ((active == null) ? null : MenuWindows.For(active, __instance)?.Player) ?? active?.InteractionRouting?.For(__instance) ?? active?.Inventory.Owner ?? active?.MenuInput?.Owner(active.Input.inputActions);
		if ((activation != null && !activation.InputAllowed) || (active != null && active.Inventory.Active && active.Inventory.Owner == null) || (active?.MenuInput != null && !active.MenuInput.Allows(playerSlot)))
		{
			if (__instance is InventoryPaneInput input)
			{
				active?.MenuInput?.BeforeRead(input, playerSlot, allowed: false);
			}
			return false;
		}
		if (!InventoryScopePrefix(__instance, out __state))
		{
			return false;
		}
		try
		{
			if (!(__instance is InventoryPaneInput input2) || active?.MenuInput == null || active.MenuInput.BeforeRead(input2, playerSlot, allowed: true))
			{
				return true;
			}
			__state.Dispose();
			__state = default;
			return false;
		}
		catch
		{
			__state.Dispose();
			__state = default;
			throw;
		}
	}

	private static bool InventoryInputLifecyclePrefix(InventoryPaneInput __instance, MethodBase __originalMethod, out NativeContext.Lease __state)
	{
		if (!InventoryScopePrefix(__instance, out __state))
		{
			return false;
		}
		try
		{
			LocalSession.Active?.MenuInput?.Reset(__instance, __originalMethod.Name == "OnEnable");
			return true;
		}
		catch
		{
			__state.Dispose();
			__state = default;
			throw;
		}
	}

	private static bool InventoryScopePrefix(Component __instance, out NativeContext.Lease __state)
	{
		LocalSession active = LocalSession.Active;
		__state = default;
		if (active == null)
		{
			return true;
		}
		TravelMenus.Activation activation = active.Transports?.Menus.Input(__instance);
		if (activation != null)
		{
			__state = active.Context.Enter(activation.InputAllowed ? activation.Initiator : active.Primary);
			return true;
		}
		if (MenuWindows.TryOwner(active, __instance, out PlayerSlot owner))
		{
			if (owner == null)
			{
				return false;
			}
			__state = active.Context.Enter(owner);
			return true;
		}
		PartyInteractionRouting interactionRouting = active.InteractionRouting;
		if (interactionRouting != null && interactionRouting.StaleMenu(__instance))
		{
			return false;
		}
		__state = active.Context.Enter(active.InteractionRouting?.For(__instance) ?? active.Inventory.For(__instance));
		return true;
	}

	private static void InventoryClosingPostfix(InventoryPaneList __instance)
	{
		LocalSession.Active?.Inventory.ClosingNotification(__instance);
	}

	private static void InventoryPaneBeganPostfix(InventoryPaneList __instance, InventoryPane pane, InventoryPane? __result)
	{
		if ((bool)__result)
		{
			LocalSession.Active?.Inventory.PaneBegan(__instance, pane, __result, Time.frameCount);
		}
	}

	private static bool InventoryOpenPrefix(GameManager __instance, bool value, out PartyInventory.NativeCall __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active == null || (object)active.Manager != __instance)
		{
			return true;
		}
		if (value && (active.Inventory.SuppressListener || active.Inventory.RejectLateOpen(Time.frameCount)))
		{
			return false;
		}
		active.Inventory.ClaimNativeOpen(value);
		__state = active.Inventory.BeginNativeCall();
		return true;
	}

	private static Exception? InventoryOpenFinalizer(Exception? __exception, PartyInventory.NativeCall __state)
	{
		try
		{
			return ScopeFinalizer(__exception, default);
		}
		finally
		{
			__state.Dispose();
		}
	}

	private static void InventoryOpenPostfix(GameManager __instance, bool value, bool __runOriginal)
	{
		LocalSession active = LocalSession.Active;
		if (__runOriginal && active != null && (object)active.Manager == __instance)
		{
			active.Inventory.Observe(value, Time.frameCount);
		}
	}

	internal static IEnumerable<CodeInstruction> InventoryTimeTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		MethodInfo method = typeof(GameManager).GetMethod("SetTimeScale", new Type[1] { typeof(float) });
		MethodInfo method2 = typeof(NativeHooks).GetMethod("InventoryTime", BindingFlags.Static | BindingFlags.NonPublic);
		List<CodeInstruction> list = new List<CodeInstruction>();
		int num = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			CodeInstruction codeInstruction = new CodeInstruction(instruction);
			if ((codeInstruction.opcode == OpCodes.Call || codeInstruction.opcode == OpCodes.Callvirt) && object.Equals(codeInstruction.operand, method))
			{
				codeInstruction.opcode = OpCodes.Call;
				codeInstruction.operand = method2;
				num++;
			}
			list.Add(codeInstruction);
		}
		if (num != 2)
		{
			throw new NotSupportedException("GameManager.SetPausedState: se esperaban dos llamadas nativas de tiempo; otro mod o versión ha cambiado ese contrato (" + num + ").");
		}
		return list;
	}

	private static void InventoryTime(GameManager manager, float scale)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && (object)active.Manager == manager && active.Inventory.ApplyingNativePause)
		{
			active.Inventory.ApplyPause(scale);
		}
		else
		{
			manager.SetTimeScale(scale);
		}
	}

	private static void InventoryBenchPostfix(ref bool __result)
	{
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = active?.Inventory.Owner;
		if (active != null && playerSlot != null && active.Context.Current == playerSlot && !__result)
		{
			__result = active.Benches.PartyNear();
		}
	}

	private static bool InventoryActionPrefix(HeroActions ia, bool ignoreAttack, bool isContinuous, ref Platform.MenuActions __result)
	{
		NativeMenuInput nativeMenuInput = LocalSession.Active?.MenuInput;
		if (nativeMenuInput == null || !nativeMenuInput.TryAction(ia, ignoreAttack, isContinuous, out var value))
		{
			return true;
		}
		__result = value;
		return false;
	}

	private static IEnumerator NoPause()
	{
		yield break;
	}

	private static bool InventoryPausePrefix(ref IEnumerator __result)
	{
		LocalSession? active = LocalSession.Active;
		if (active == null || !active.Inventory.Active)
		{
			return true;
		}
		__result = NoPause();
		return false;
	}

	private static bool InventoryTimerPrefix()
	{
		LocalSession active = LocalSession.Active;
		if (active != null)
		{
			if (!active.Inventory.Opened)
			{
				return !active.PanelPause.Held;
			}
			return false;
		}
		return true;
	}

	private static void InventoryPausedPostfix(ref bool __result)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && (active.Inventory.Opened || active.PanelPause.Held))
		{
			__result = true;
		}
	}

	private static void InventoryCanOpenPostfix(ref bool __result)
	{
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = active?.Context.Current;
		if (active != null && active.Sequences?.BlocksInventory == true && playerSlot != null && !active.Context.IsTargetSelection && !active.Inventory.Opened)
		{
			__result = false;
		}
		else
		{
			if (__result || active == null || playerSlot == null || active.Context.IsTargetSelection || active.Inventory.Opened || !active.GameplayAllowed)
			{
				return;
			}
			HeroControllerStates cState = playerSlot.Hero.cState;
			if (!active.Manager.RespawningHero && !playerSlot.Data.disableInventory && !cState.dead && !cState.recoiling && !cState.transitioning && !cState.hazardDeath && !cState.hazardRespawning && !cState.isInCutsceneMovement && !playerSlot.Hero.IsInputBlocked() && !GenericMessageCanvas.IsActive)
			{
				InteractableBase blockingInteractable = InteractManager.BlockingInteractable;
				if ((active.Benches.OwnsRestBlocker(blockingInteractable) && (!playerSlot.Data.disablePause || playerSlot.Data.atBench)) || (!blockingInteractable && playerSlot.Index != 0 && active.Benches.CanUse(playerSlot)))
				{
					__result = true;
				}
			}
		}
	}

	private static void WaitingInputPostfix(HeroController __instance, ref bool __result)
	{
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return;
		}
		PlayerSlot playerSlot = active.Resolve(__instance);
		if (!active.PanelOpen && !active.Inventory.Opened)
		{
			if (playerSlot == null)
			{
				return;
			}
			if (!active.PanelInput.Blocked(playerSlot.Index, playerSlot.Actions) && !playerSlot.Down && !playerSlot.Suspended && !playerSlot.WaitingForExit)
			{
				PartyTransports transports = active.Transports;
				if ((transports == null || !transports.Has(playerSlot)) && !active.Rescue.IsGhost(playerSlot))
				{
					PartyFleaGames fleaGames = active.FleaGames;
					if (fleaGames == null || !fleaGames.Eliminated(playerSlot))
					{
						PartyFleaGames fleaGames2 = active.FleaGames;
						if (fleaGames2 == null || !fleaGames2.Preparing(playerSlot))
						{
							return;
						}
					}
				}
			}
		}
		__result = true;
	}

	private static bool LeaderOnly()
	{
		PlayerSlot playerSlot = LocalSession.Active?.Context.Current;
		if (playerSlot != null)
		{
			return playerSlot.Index == 0;
		}
		return true;
	}

	private static bool HarpoonContactPrefix(Component __instance, MethodBase __originalMethod)
	{
		LocalSession active = LocalSession.Active;
		if (active == null || active.Transports.Harpoons.Native)
		{
			return true;
		}
		PlayerSlot playerSlot = (active.Context.IsTargetSelection ? null : (active.Context.Current ?? active.Primary));
		if (playerSlot == null)
		{
			return false;
		}
		active.Transports.Track(__instance);
		return active.Transports.Harpoons.Touch(__instance, playerSlot, __originalMethod.Name == "HeroOnRing");
	}

	private static void HarpoonRoutinePrefix(HarpoonRingSlider __instance, ref Action onEnd)
	{
		LocalSession active = LocalSession.Active;
		if (active != null)
		{
			onEnd = active.Transports.Harpoons.Completion(__instance, onEnd, onEnd?.Method.Name.StartsWith("<StartMoveUp>", StringComparison.Ordinal) ?? false);
		}
	}

	private static void HarpoonDropPostfix(HarpoonRingSlideLock __instance, ref IEnumerator __result)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && !(__result is WorldRoutine))
		{
			active.Transports.Track(__instance);
			__result = new WorldRoutine(active, __result, keepHost: true, active.Transports.Harpoons.SharedRelease(__instance))
			{
				Host = __instance
			};
		}
	}

	private static void HarpoonDropImpact(HarpoonRingSlideLock ring)
	{
		LocalSession.Active?.Transports.Harpoons.Impact(ring);
	}

	internal static IEnumerable<CodeInstruction> HarpoonDropTranspiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
	{
		CodeInstruction[] code = instructions.ToArray();
		int changes = 0;
		FieldInfo host = FieldAccess.Field(__originalMethod.DeclaringType, "<>4__this");
		for (int i = 0; i < code.Length; i++)
		{
			if (i + 4 < code.Length && code[i].opcode == OpCodes.Call && code[i].operand is MethodInfo methodInfo && methodInfo.DeclaringType == typeof(HeroController) && methodInfo.Name == "get_instance" && code[i + 1].opcode == OpCodes.Callvirt && code[i + 1].operand is MethodInfo { Name: "get_gameObject" } && code[i + 2].opcode == OpCodes.Ldstr && object.Equals(code[i + 2].operand, "RING DROP IMPACT") && code[i + 3].opcode == OpCodes.Ldc_I4_0 && code[i + 4].opcode == OpCodes.Call && code[i + 4].operand is MethodInfo methodInfo3 && methodInfo3.DeclaringType == typeof(FSMUtility) && methodInfo3.Name == "SendEventToGameObject")
			{
				yield return new CodeInstruction(code[i])
				{
					opcode = OpCodes.Ldarg_0,
					operand = null
				};
				yield return new CodeInstruction(code[i + 1])
				{
					opcode = OpCodes.Ldfld,
					operand = host
				};
				yield return new CodeInstruction(code[i + 2])
				{
					opcode = OpCodes.Call,
					operand = Callback("HarpoonDropImpact")
				};
				yield return new CodeInstruction(code[i + 3])
				{
					opcode = OpCodes.Nop,
					operand = null
				};
				yield return new CodeInstruction(code[i + 4])
				{
					opcode = OpCodes.Nop,
					operand = null
				};
				i += 4;
				changes++;
			}
			else
			{
				yield return new CodeInstruction(code[i]);
			}
		}
		if (changes != 1 || host.FieldType != typeof(HarpoonRingSlideLock))
		{
			throw new InvalidOperationException("HarpoonRingSlideLock changed its personal impact contract (" + changes + ").");
		}
	}

	private static void WeaverChargePrefix(WeaverLift __instance)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && !active.Context.IsTargetSelection)
		{
			active.Transports.Track(__instance);
			active.Transports.Charge(__instance, active.Context.Current ?? active.Primary);
		}
	}

	private static bool WeaverTeleportPrefix(WeaverLift __instance, out NativeContext.Lease __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return true;
		}
		PlayerSlot playerSlot = active.Transports.Pilot(__instance);
		if (playerSlot == null || active.Transports.Busy || !active.GameplayAllowed || active.Inventory.Active || active.Death.Active)
		{
			__instance.CancelTransport();
			return false;
		}
		if (!active.Transports.CanDepart())
		{
			active.Status = "Termina las interacciones del grupo antes de usar el ascensor.";
			__instance.CancelTransport();
			return false;
		}
		__state = active.Context.Enter(playerSlot);
		return true;
	}

	private static void WeaverRoutinePostfix(WeaverLift __instance, WeaverLift target, NestedFadeGroupBase shaftGlows, ref IEnumerator __result)
	{
		LocalSession active = LocalSession.Active;
		if (active != null)
		{
			active.Transports.Track(__instance);
			active.Transports.Track(target);
			__result = active.Transports.Wrap(__instance, target, __result, shaftGlows);
		}
	}

	private static void WeaverChargePostfix(WeaverLift __instance, ref IEnumerator __result)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && !(__result is WorldRoutine))
		{
			__result = new WorldRoutine(active, __result, keepHost: true)
			{
				Host = __instance
			};
		}
	}

	private static bool TravelMenuEnterPrefix(FsmStateAction __instance, out TravelMenuScope __state)
	{
		__state = default;
		LocalSession localSession = NativeSession();
		bool rejected = false;
		PlayerSlot initiator = localSession?.Transports.Menus.OpeningSource(__instance, out rejected);
		PrimaryPrefix(out var __state2);
		try
		{
			if (rejected)
			{
				__state = new TravelMenuScope(__state2, null, registeringMenu);
				__instance.Finish();
				return false;
			}
			TravelMenus.Activation entry = localSession?.Transports.Menus.Begin(__instance, initiator);
			__state = new TravelMenuScope(__state2, entry, registeringMenu);
			registeringMenu = entry;
			return true;
		}
		catch
		{
			__state2.Dispose();
			throw;
		}
	}

	private static Exception? TravelMenuEnterFinalizer(Exception? __exception, TravelMenuScope __state)
	{
		try
		{
			try
			{
				if (__exception != null || __state.Entry?.Map == null)
				{
					__state.Entry?.Dispose();
				}
				else
				{
					__state.Entry.Opened();
				}
			}
			catch (Exception ex)
			{
				try
				{
					__state.Entry?.Dispose();
				}
				catch (Exception ex2)
				{
					ex = new AggregateException("Travel menu cleanup failed.", ex, ex2);
				}
				__exception = ((__exception == null) ? ex : new AggregateException("Travel menu cleanup failed.", __exception, ex));
			}
			return ScopeFinalizer(__exception, __state.Lease);
		}
		finally
		{
			try
			{
				__state.Lease.Dispose();
			}
			finally
			{
				registeringMenu = __state.Previous;
			}
		}
	}

	private static void TravelMenuStateExitPrefix(FsmState __instance)
	{
		LocalSession.Active?.Transports?.Menus.EndState(__instance);
	}

	private static void TravelLocationSubscribe<T>(FastTravelMapBase<T> map, Action<T> callback)
	{
		TravelMenus.Activation activation = registeringMenu;
		if (activation != null && activation.Owns(callback.Target))
		{
			activation.SubscribeLocation(map, callback);
		}
		else
		{
			map.LocationConfirmed += callback;
		}
	}

	private static void TravelCloseSubscribe<T>(FastTravelMapBase<T> map, Action callback)
	{
		TravelMenus.Activation activation = registeringMenu;
		if (activation != null && activation.Owns(callback.Target))
		{
			activation.SubscribeClose(map, callback);
		}
		else
		{
			map.PaneClosed += callback;
		}
	}

	private static IEnumerable<CodeInstruction> TravelMenuSubscriptionsTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		int locations = 0;
		int closes = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			CodeInstruction codeInstruction = new CodeInstruction(instruction);
			if ((codeInstruction.opcode == OpCodes.Call || codeInstruction.opcode == OpCodes.Callvirt) && codeInstruction.operand is MethodInfo { DeclaringType: { IsGenericType: not false } declaringType } methodInfo && declaringType.GetGenericTypeDefinition() == typeof(FastTravelMapBase<>))
			{
				string text = null;
				if (methodInfo.Name == "add_LocationConfirmed")
				{
					text = "TravelLocationSubscribe";
					locations++;
				}
				if (methodInfo.Name == "add_PaneClosed")
				{
					text = "TravelCloseSubscribe";
					closes++;
				}
				if (text != null)
				{
					codeInstruction.opcode = OpCodes.Call;
					codeInstruction.operand = Callback(text).MakeGenericMethod(declaringType.GetGenericArguments());
				}
			}
			yield return codeInstruction;
		}
		if (locations != 1 || closes != 1)
		{
			throw new InvalidOperationException("Travel map changed its subscription contract: " + locations + " location, " + closes + " close.");
		}
	}

	private static void WorldSubscribe(HeroController hero, HeroController.HeroInPosition callback)
	{
		LocalSession localSession = NativeSession();
		object target = callback.Target;
		bool flag = ((target is ManualLift || target is SpawnStagMenu) ? true : false);
		MonoBehaviour monoBehaviour = (flag ? (callback.Target as MonoBehaviour) : null);
		if ((object)monoBehaviour == null && callback.Target != null)
		{
			FieldInfo[] fields = callback.Target.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			foreach (FieldInfo fieldInfo in fields)
			{
				if ((typeof(ManualLift).IsAssignableFrom(fieldInfo.FieldType) || typeof(SpawnStagMenu).IsAssignableFrom(fieldInfo.FieldType)) && fieldInfo.GetValue(callback.Target) is MonoBehaviour monoBehaviour2)
				{
					monoBehaviour = monoBehaviour2;
					break;
				}
			}
		}
		if (localSession != null && (object)monoBehaviour != null)
		{
			localSession.Transports.Subscribe(monoBehaviour, hero, callback);
		}
		else
		{
			hero.heroInPosition += callback;
		}
	}

	private static void ArrivalDestroyedPrefix(SpawnStagMenu __instance, out NativeContext.Lease __state)
	{
		PrimaryPrefix(out __state);
		try
		{
			LocalSession.Active?.Transports.Unsubscribe(__instance);
		}
		catch
		{
			__state.Dispose();
			throw;
		}
	}

	private static void WorldUnsubscribe(HeroController hero, HeroController.HeroInPosition callback)
	{
		LocalSession active = LocalSession.Active;
		if (active != null)
		{
			active.Transports.RemoveSubscription(hero, callback);
		}
		else
		{
			hero.heroInPosition -= callback;
		}
	}

	private static void TravelCutsceneDisabledPrefix(FastTravelCutscene __instance)
	{
		try
		{
			NamedTravelStarts.Disable(__instance);
		}
		finally
		{
			TravelCutsceneInputs.Release(__instance);
		}
	}

	private static void TravelCutsceneCreatedPostfix(FastTravelCutscene __instance, IEnumerator __result)
	{
		if (__result?.GetType() == TravelStartIterator && NamedTravelStarts.Capturing(__instance))
		{
			NamedTravelStarts.Capture(TravelCutsceneRun(__result));
		}
	}

	private static void TravelCutsceneStepPrefix(IEnumerator __instance, out TravelCutsceneInputs.Step __state)
	{
		__state = default;
		TravelCutsceneInputs.Run run = TravelCutsceneRun(__instance);
		if (run.Host is StagTravel host)
		{
			LocalSession.Active?.Transports?.Menus.Departure.CutsceneStarted(host);
		}
		__state = run.Enter();
	}

	private static TravelCutsceneInputs.Run TravelCutsceneRun(IEnumerator routine)
	{
		if (!TravelCutsceneRuns.TryGetValue(routine, out TravelCutsceneInputs.Run value))
		{
			value = new TravelCutsceneInputs.Run((FastTravelCutscene)TravelStartHost.GetValue(routine));
			TravelCutsceneRuns.Add(routine, value);
		}
		return value;
	}

	private static void TravelCutsceneStepPostfix(IEnumerator __instance, bool __result)
	{
		if (!__result && TravelCutsceneRuns.TryGetValue(__instance, out TravelCutsceneInputs.Run value))
		{
			value.Complete();
		}
	}

	private static Exception? TravelCutsceneStepFinalizer(Exception? __exception, TravelCutsceneInputs.Step __state)
	{
		return __state.Finish(__exception);
	}

	private static void TravelCutsceneAdd(HeroController hero, object token)
	{
		TravelCutsceneInputs.Add(hero, token);
	}

	private static void TravelCutsceneRemove(HeroController hero, object token)
	{
		TravelCutsceneInputs.NativeRemove(hero, token);
	}

	private static IEnumerable<CodeInstruction> TravelCutsceneAddTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		return ReplaceCutsceneBlocker(instructions, "AddInputBlocker", "TravelCutsceneAdd");
	}

	private static IEnumerable<CodeInstruction> TravelCutsceneRemoveTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		return ReplaceCutsceneBlocker(instructions, "RemoveInputBlocker", "TravelCutsceneRemove");
	}

	private static IEnumerable<CodeInstruction> ReplaceCutsceneBlocker(IEnumerable<CodeInstruction> instructions, string native, string callback)
	{
		int count = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			CodeInstruction codeInstruction = new CodeInstruction(instruction);
			if ((codeInstruction.opcode == OpCodes.Call || codeInstruction.opcode == OpCodes.Callvirt) && codeInstruction.operand is MethodInfo methodInfo && methodInfo.DeclaringType == typeof(HeroController) && methodInfo.Name == native && methodInfo.ReturnType == typeof(void))
			{
				ParameterInfo[] parameters = methodInfo.GetParameters();
				if (parameters.Length == 1 && parameters[0].ParameterType == typeof(object))
				{
					codeInstruction.opcode = OpCodes.Call;
					codeInstruction.operand = Callback(callback);
					count++;
				}
			}
			yield return codeInstruction;
		}
		if (count != 1)
		{
			throw new InvalidOperationException("Travel cinematic changed its input blocker contract: " + native + " (" + count + ").");
		}
	}

	private static IEnumerable<CodeInstruction> WorldSubscriptionTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		return ReplaceSubscription(instructions, "add_heroInPosition", "WorldSubscribe");
	}

	private static IEnumerable<CodeInstruction> WorldUnsubscriptionTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		return ReplaceSubscription(instructions, "remove_heroInPosition", "WorldUnsubscribe");
	}

	private static IEnumerable<CodeInstruction> ReplaceSubscription(IEnumerable<CodeInstruction> instructions, string native, string callback)
	{
		int count = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			CodeInstruction codeInstruction = new CodeInstruction(instruction);
			if ((codeInstruction.opcode == OpCodes.Call || codeInstruction.opcode == OpCodes.Callvirt) && codeInstruction.operand is MethodInfo methodInfo && methodInfo.DeclaringType == typeof(HeroController) && methodInfo.Name == native)
			{
				codeInstruction.opcode = OpCodes.Call;
				codeInstruction.operand = Callback(callback);
				count++;
			}
			yield return codeInstruction;
		}
		if (count != 1)
		{
			throw new InvalidOperationException("World mechanism changed its hero-position subscription contract: " + native + " (" + count + ").");
		}
	}

	private static bool InitializingGuard()
	{
		PlayerSlot playerSlot = LocalSession.Active?.Context.Current;
		if (playerSlot != null && playerSlot.Index != 0)
		{
			return !playerSlot.Initializing;
		}
		return true;
	}

	private static bool DeliverySetupPrefix(HeroController __instance)
	{
		LocalSession localSession = NativeSession();
		if (localSession == null)
		{
			return true;
		}
		PlayerSlot playerSlot = localSession.Resolve(__instance);
		if (playerSlot != null && playerSlot.Index > 0 && playerSlot.Initializing)
		{
			return false;
		}
		try
		{
			if (!localSession.Deliveries.Enabled)
			{
				return true;
			}
			localSession.Deliveries.Setup(playerSlot);
		}
		catch (Exception ex)
		{
			localSession.Deliveries.LastError = ex.ToString();
		}
		return false;
	}

	private static bool DeliveryTickPrefix()
	{
		LocalSession? localSession = NativeSession();
		if (localSession == null)
		{
			return true;
		}
		return !localSession.Deliveries.Enabled;
	}

	private static bool DeliveryTimersPrefix(ref IEnumerable<HeroController.DeliveryTimer> __result)
	{
		LocalSession localSession = NativeSession();
		if (localSession == null || !localSession.Deliveries.Enabled)
		{
			return true;
		}
		__result = localSession.Deliveries.Timers;
		return false;
	}

	private static void DeliveryCollectedPrefix(DeliveryQuestItem __instance)
	{
		LocalSession localSession = NativeSession();
		if (localSession == null)
		{
			return;
		}
		try
		{
			localSession.Deliveries.Collected(__instance, localSession.Context.IsTargetSelection ? localSession.Primary : (localSession.Context.Current ?? localSession.Primary));
		}
		catch (Exception ex)
		{
			localSession.Deliveries.LastError = ex.ToString();
		}
	}

	private static void DeliveryTakenPostfix(DeliveryQuestItem __instance)
	{
		LocalSession localSession = NativeSession();
		if (localSession == null)
		{
			return;
		}
		try
		{
			localSession.Deliveries.Taken(__instance);
		}
		catch (Exception ex)
		{
			localSession.Deliveries.LastError = ex.ToString();
		}
	}

	private static bool DeliveryHitPrefix(int hits)
	{
		LocalSession localSession = NativeSession();
		if (localSession == null || !localSession.Deliveries.Enabled)
		{
			return true;
		}
		try
		{
			localSession.Deliveries.Hit(localSession.Context.IsTargetSelection ? localSession.Primary : (localSession.Context.Current ?? localSession.Primary), hits);
		}
		catch (Exception ex)
		{
			localSession.Deliveries.LastError = ex.ToString();
		}
		return false;
	}

	private static void SaveDataPrefix(ref PlayerData playerData, out NativeContext.Lease __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return;
		}
		PlayerSlot current = active.Context.Current;
		if (current != null && current.Index != 0)
		{
			PlayerDataPartition.CopyWorld(current.Data, active.Primary.Data);
		}
		PlayerSlot[] slots = active.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot.Data == null || playerData != playerSlot.Data)
			{
				continue;
			}
			__state = active.Context.Enter(active.Primary);
			playerData = active.Primary.Data;
			LocalProfiles profiles = active.Profiles;
			if (profiles != null && profiles.CampaignSelected)
			{
				PlayerSlot[] slots2 = active.Slots;
				foreach (PlayerSlot playerSlot2 in slots2)
				{
					if (playerSlot2.Index != 0 && playerSlot2.Requested && playerSlot2.ProfileLoaded)
					{
						active.Save(playerSlot2);
					}
				}
			}
			if (active.Recovery.Active(active.Primary) && playerData.health <= 0 && !active.Death.Active)
			{
				playerData = PlayerDataPartition.RecoverySaveCopy(playerData, playerData.CurrentMaxHealth);
			}
			break;
		}
	}

	private static void StartedPostfix(HeroController __instance)
	{
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = active?.Resolve(__instance);
		if (playerSlot != null)
		{
			active.Started(playerSlot);
		}
	}

	private static bool DeathPrefix(HeroController __instance, MethodBase __originalMethod, object[] __args, ref IEnumerator __result, out DeathScope __state)
	{
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = active?.Resolve(__instance);
		NativeContext.Lease lease = ((playerSlot == null) ? default(NativeContext.Lease) : active.Context.Enter(playerSlot));
		__state = new DeathScope(lease, native: true);
		if (active == null)
		{
			return true;
		}
		if (playerSlot == null)
		{
			if (!active.RetiredSource(__instance.gameObject))
			{
				return true;
			}
			__state = new DeathScope(lease, native: false);
			__result = PartyDeath.Empty();
			return false;
		}
		active.Transitions.Cancel(playerSlot);
		bool flag = __originalMethod.Name == "DieFromHazard";
		int num;
		if (!flag && __args.Length > 1)
		{
			object obj = __args[1];
			num = ((obj is bool && (bool)obj) ? 1 : 0);
		}
		else
		{
			num = 0;
		}
		bool flag2 = (byte)num != 0;
		if (!active.Death.Enabled && !active.Death.Active && playerSlot.Index == 0)
		{
			return true;
		}
		if (flag2 && !active.Death.Active)
		{
			if (playerSlot.Index != 0)
			{
				active.Death.StartStoryFromGuest();
				__state = new DeathScope(lease, native: false);
				__result = PartyDeath.Empty();
				return false;
			}
			active.Death.Story();
		}
		if (!flag && active.Death.Active && active.Death.AdmitHero(playerSlot))
		{
			return true;
		}
		__state = new DeathScope(lease, native: false);
		if (!active.Death.Active)
		{
			active.Recovery.Begin(playerSlot, flag);
		}
		__result = PartyDeath.Empty();
		return false;
	}

	private static void DeathPostfix(ref IEnumerator __result, DeathScope __state)
	{
		LocalSession active = LocalSession.Active;
		if (__state.Native && active != null && active.Death.Active)
		{
			__result = active.Death.Guard(__result, manager: false);
		}
		else
		{
			RoutinePostfix(ref __result);
		}
	}

	private static Exception? DeathFinalizer(Exception? __exception, DeathScope __state)
	{
		return ScopeFinalizer(__exception, __state.Lease);
	}

	private static bool ManagerDeathPrefix(MethodBase __originalMethod, ref IEnumerator __result, out DeathScope __state)
	{
		LocalSession active = LocalSession.Active;
		__state = default;
		if (active == null)
		{
			return true;
		}
		PlayerSlot playerSlot = (active.Context.IsTargetSelection ? active.Primary : (active.Context.Current ?? active.Primary));
		NativeContext.Lease lease = active.Context.Enter(playerSlot);
		__state = new DeathScope(lease, native: true);
		if (!active.Death.Enabled && !active.Death.Active)
		{
			return true;
		}
		if (__originalMethod.Name == "PlayerDead" && active.Death.AdmitManager())
		{
			return true;
		}
		__state = new DeathScope(lease, native: false);
		if (!active.Death.Active && (__originalMethod.Name == "PlayerDeadFromHazard" || playerSlot.Data.health <= 0))
		{
			active.Recovery.Begin(playerSlot, __originalMethod.Name == "PlayerDeadFromHazard");
		}
		__result = PartyDeath.Empty();
		return false;
	}

	private static void ManagerDeathPostfix(ref IEnumerator __result, DeathScope __state)
	{
		LocalSession active = LocalSession.Active;
		if (__state.Native && active != null && active.Death.Active)
		{
			__result = active.Death.Guard(__result, manager: true);
		}
	}

	private static bool ManagerHazardPrefix()
	{
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Death.Enabled)
		{
			return true;
		}
		if (!active.Death.Active)
		{
			active.Recovery.Begin(active.Context.IsTargetSelection ? active.Primary : (active.Context.Current ?? active.Primary), hazard: true);
		}
		return false;
	}

	private static void RoutinePostfix(ref IEnumerator __result)
	{
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = active?.Context.Current;
		if (active == null || playerSlot == null)
		{
			return;
		}
		if (playerSlot.Index == 0)
		{
			PartyDeath death = active.Death;
			if (death == null || !death.Enabled)
			{
				return;
			}
		}
		if (!active.Context.IsTargetSelection && __result != null && !(__result is OwnedRoutine) && !(__result is WorldRoutine) && !(__result is ITransportRoutine) && !(__result is INativeDeathRoutine))
		{
			__result = new OwnedRoutine(active, playerSlot, __result);
		}
	}

	private static void FreezePrefix(ref Action? onFinish)
	{
		LocalSession active = LocalSession.Active;
		if (active != null)
		{
			onFinish = WorldRoutine.BindCompletion(active, active.Context.IsTargetSelection ? null : active.Context.Current, onFinish);
		}
	}

	private static void FreezePostfix(ref IEnumerator __result)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && __result != null && !(__result is WorldRoutine))
		{
			__result = new WorldRoutine(active, __result);
		}
	}

	private static bool StartRoutinePrefix(MonoBehaviour __instance, ref IEnumerator routine, ref Coroutine __result)
	{
		if (routine?.GetType() == TravelStartIterator)
		{
			TravelCutsceneRun(routine).Schedule(__instance);
			return true;
		}
		if (routine?.GetType() == AbyssIterator)
		{
			return true;
		}
		LocalSession s = LocalSession.Active;
		if (s == null)
		{
			return true;
		}
		if (s.Bound && __instance is HeroController heroController)
		{
			PlayerSlot playerSlot = s.Resolve(heroController);
			if (playerSlot != null && playerSlot.Index > 0 && !heroController.gameObject.activeInHierarchy)
			{
				if (routine is OwnedRoutine ownedRoutine)
				{
					ownedRoutine.Dispose();
				}
				__result = null;
				return false;
			}
		}
		if ((__instance is CameraController || __instance is BattleScene) && (!s.Bound || !s.NativeStateCurrent))
		{
			return true;
		}
		if (routine != null && ReceptacleUnlocks.OnManager(s, routine) && (object)__instance != s.Manager)
		{
			__result = ReceptacleUnlocks.Schedule(s, routine);
			return false;
		}
		if (routine is ITransportRoutine || routine is INativeDeathRoutine)
		{
			return true;
		}
		if (routine != null)
		{
			IEnumerator key = routine;
			if (UiMessages.TryWrap(s, __instance, ref routine))
			{
				if (routine is OwnedRoutine value && !RoutineMap.TryGetValue(key, out OwnedRoutine _))
				{
					RoutineMap.Add(key, value);
				}
				return true;
			}
		}
		if (routine is WorldRoutine worldRoutine)
		{
			if (!worldRoutine.KeepHost && (object)__instance != s.Manager)
			{
				__result = s.Manager.StartCoroutine(routine);
				return false;
			}
			return true;
		}
		if (routine?.GetType() == CameraPositionIterator && __instance is CameraController cameraController && CameraPositionHost.GetValue(routine) == cameraController && s.CameraPositions != null)
		{
			routine = s.CameraPositions.Wrap(cameraController, routine);
			return true;
		}
		if (routine != null && SharedWorldHost(__instance.GetType()))
		{
			routine = SharedRoutineMap.GetValue(routine, (IEnumerator r) => new WorldRoutine(s, r, keepHost: true)
			{
				Host = __instance
			});
			return true;
		}
		if (routine is OwnedRoutine ownedRoutine2)
		{
			MenuWindows.Run run = MenuWindows.For(s, __instance);
			if (run != null)
			{
				ownedRoutine2.BindWindow(run);
			}
			return true;
		}
		PlayerSlot p = s.Context.Current;
		if (p == null || s.Context.IsTargetSelection || routine == null)
		{
			return true;
		}
		MenuWindows.Run run2 = MenuWindows.For(s, __instance);
		bool flag = run2 == null && s.Inventory.For(__instance) == p;
		if (p.Index == 0 && run2 == null && !flag)
		{
			PartyDeath death = s.Death;
			if (death == null || !death.Enabled || s.Resolve(__instance) != p)
			{
				return true;
			}
		}
		bool menu = (run2 != null) | flag;
		routine = RoutineMap.GetValue(routine, (IEnumerator r) => new OwnedRoutine(s, p, r, menu));
		if (run2 != null && routine is OwnedRoutine ownedRoutine3)
		{
			ownedRoutine3.BindWindow(run2);
		}
		return true;
	}

	private static void StartRoutinePostfix(MonoBehaviour __instance, IEnumerator routine, Coroutine __result)
	{
		if (__result != null && routine != null && TravelCutsceneRuns.TryGetValue(routine, out TravelCutsceneInputs.Run value))
		{
			TravelCutsceneHandles.Remove(__result);
			TravelCutsceneHandles.Add(__result, value);
			return;
		}
		LocalSession active = LocalSession.Active;
		if (active == null || __result == null)
		{
			return;
		}
		CameraPositioning.Bind(routine, __result);
		if (routine is ITransportRoutine value2)
		{
			TransportRoutineHandles.Remove(__result);
			TransportRoutineHandles.Add(__result, value2);
		}
		else if (routine is OwnedRoutine value3)
		{
			OwnedRoutineHandles.Remove(__result);
			OwnedRoutineHandles.Add(__result, value3);
		}
		else
		{
			if (!(routine is WorldRoutine worldRoutine) || (!worldRoutine.KeepHost && (object)__instance != active.Manager))
			{
				return;
			}
			worldRoutine.Host = __instance;
			WorldRoutineHandles.Remove(__result);
			WorldRoutineHandles.Add(__result, worldRoutine);
			if (worldRoutine.KeepHost)
			{
				active.Transports.Track(__instance);
				if (!__instance.gameObject.activeInHierarchy)
				{
					worldRoutine.Dispose();
				}
			}
		}
	}

	private static Exception? StartRoutineFinalizer(Exception? __exception, IEnumerator routine)
	{
		if (__exception != null && routine != null && TravelCutsceneRuns.TryGetValue(routine, out TravelCutsceneInputs.Run value))
		{
			try
			{
				value.Cancel();
				return __exception;
			}
			catch (Exception ex)
			{
				return new AggregateException("Travel cinematic start cleanup failed.", __exception, ex);
			}
		}
		if (__exception != null && (routine is WorldRoutine || routine is OwnedRoutine || routine is ITransportRoutine))
		{
			try
			{
				(routine as IDisposable)?.Dispose();
			}
			catch (Exception cleanup)
			{
				return RoutineErrors.Join("Coroutine start and cleanup failed.", __exception, cleanup);
			}
		}
		return __exception;
	}

	private static void StopRoutinePrefix(MonoBehaviour __instance, ref IEnumerator routine, out RoutineStop __state)
	{
		__state = default;
		if (routine != null)
		{
			TravelCutsceneInputs.Run cutscene = ((TravelCutsceneRuns.TryGetValue(routine, out TravelCutsceneInputs.Run value) && !value.Named && value.CanCancel(__instance)) ? value : null);
			IDisposable routine2 = null;
			OwnedRoutine value2;
			WorldRoutine value3;
			if (routine is INativeDeathRoutine || routine is ITransportRoutine || routine is OwnedRoutine || routine is WorldRoutine)
			{
				routine2 = (IDisposable)routine;
			}
			else if (RoutineMap.TryGetValue(routine, out value2))
			{
				routine = value2;
				routine2 = value2;
			}
			else if (SharedRoutineMap.TryGetValue(routine, out value3))
			{
				routine = value3;
				routine2 = value3;
			}
			__state = new RoutineStop(routine2, cutscene);
		}
	}

	private static void StopRoutineHandlePrefix(MonoBehaviour __instance, Coroutine routine, out RoutineStop __state)
	{
		__state = default;
		if (routine != null)
		{
			TravelCutsceneInputs.Run cutscene = ((TravelCutsceneHandles.TryGetValue(routine, out TravelCutsceneInputs.Run value) && value.CanCancel(__instance)) ? value : null);
			IDisposable routine2 = null;
			OwnedRoutine value3;
			WorldRoutine value4;
			if (TransportRoutineHandles.TryGetValue(routine, out IDisposable value2))
			{
				routine2 = value2;
			}
			else if (OwnedRoutineHandles.TryGetValue(routine, out value3))
			{
				routine2 = value3;
			}
			else if (WorldRoutineHandles.TryGetValue(routine, out value4))
			{
				routine2 = value4;
			}
			__state = new RoutineStop(routine2, cutscene, routine);
		}
	}

	private static void StopRoutinePostfix(RoutineStop __state, bool __runOriginal)
	{
		if (!__runOriginal)
		{
			return;
		}
		IDisposable routine = __state.Routine;
		Coroutine handle = __state.Handle;
		if (handle != null)
		{
			if (TransportRoutineHandles.TryGetValue(handle, out IDisposable value) && value == routine)
			{
				TransportRoutineHandles.Remove(handle);
			}
			if (OwnedRoutineHandles.TryGetValue(handle, out OwnedRoutine value2) && value2 == routine)
			{
				OwnedRoutineHandles.Remove(handle);
			}
			if (WorldRoutineHandles.TryGetValue(handle, out WorldRoutine value3) && value3 == routine)
			{
				WorldRoutineHandles.Remove(handle);
			}
		}
		RoutineErrors routineErrors = default;
		try
		{
			routine?.Dispose();
		}
		catch (Exception error)
		{
			routineErrors.Add(error);
		}
		try
		{
			__state.Cutscene?.Cancel();
		}
		catch (Exception error2)
		{
			routineErrors.Add(error2);
		}
		routineErrors.Throw("Coroutine stop cleanup failed.");
	}

	private static void StopCutsceneRoutinePostfix(TravelCutsceneInputs.Run? __state)
	{
		__state?.Cancel();
	}

	private static void StartNamedCutscenePrefix(MonoBehaviour __instance, string methodName, object value, out NamedTravelStarts.Scope __state)
	{
		__state = default;
		__state = NamedTravelStarts.Begin(__instance, methodName, value);
	}

	private static void StartNamedCutscenePostfix(Coroutine __result, NamedTravelStarts.Scope __state)
	{
		if (__result != null)
		{
			TravelCutsceneInputs.Run run = __state.Run;
			if (run != null)
			{
				TravelCutsceneHandles.Remove(__result);
				TravelCutsceneHandles.Add(__result, run);
			}
		}
	}

	private static Exception? StartNamedCutsceneFinalizer(Exception? __exception, NamedTravelStarts.Scope __state)
	{
		return __state.Finish(__exception);
	}

	private static void StopNamedCutscenePrefix(MonoBehaviour __instance, string methodName, out TravelCutsceneInputs.Run? __state)
	{
		__state = NamedTravelStarts.Stopping(__instance, methodName);
	}

	private static void StopWorldHostPrefix(MonoBehaviour __instance, out Exception? __state)
	{
		__state = null;
		RoutineErrors routineErrors = default;
		LocalSession active = LocalSession.Active;
		if (active != null)
		{
			try
			{
				if (__instance is UIMsgProxy source)
				{
					UiMessages.Disabled(source);
				}
			}
			catch (Exception error)
			{
				routineErrors.Add(error);
			}
			try
			{
				if (__instance is TransitionPoint gate)
				{
					TransitionLifetimes.Stop(gate);
				}
			}
			catch (Exception error2)
			{
				routineErrors.Add(error2);
			}
			try
			{
				if (__instance is AbyssWater host)
				{
					active.AbyssWater?.Disable(host);
				}
			}
			catch (Exception error3)
			{
				routineErrors.Add(error3);
			}
			try
			{
				active.Transports?.Disable(__instance);
			}
			catch (Exception error4)
			{
				routineErrors.Add(error4);
			}
			WorldRoutine[] array = active.WorldRoutines.ToArray();
			foreach (WorldRoutine worldRoutine in array)
			{
				if (worldRoutine.Host == __instance)
				{
					try
					{
						worldRoutine.Dispose();
					}
					catch (Exception error5)
					{
						routineErrors.Add(error5);
					}
				}
			}
		}
		try
		{
			if (__instance is FastTravelCutscene host2)
			{
				NamedTravelStarts.Disable(host2);
			}
		}
		catch (Exception error6)
		{
			routineErrors.Add(error6);
		}
		__state = routineErrors.Result("Coroutine host cleanup failed.");
	}

	private static Exception? StopWorldHostFinalizer(Exception? __exception, Exception? __state)
	{
		if (__state != null)
		{
			return RoutineErrors.Join("Coroutine host stop and cleanup failed.", __exception, __state);
		}
		return __exception;
	}

	internal static bool SharedWorldHost(Type type)
	{
		if (!typeof(CinematicPlayer).IsAssignableFrom(type) && !typeof(OpeningSequence).IsAssignableFrom(type) && !typeof(BattleScene).IsAssignableFrom(type) && !typeof(CameraController).IsAssignableFrom(type) && !typeof(HarpoonRingSlider).IsAssignableFrom(type) && !typeof(HarpoonRingSlideLock).IsAssignableFrom(type) && !typeof(TriggerEnterEvent).IsAssignableFrom(type) && !typeof(BounceShroom).IsAssignableFrom(type) && !typeof(PressurePlateBase).IsAssignableFrom(type) && !typeof(SimpleButton).IsAssignableFrom(type) && !typeof(TrapPressurePlate).IsAssignableFrom(type) && !typeof(ManualLift).IsAssignableFrom(type) && !typeof(LiftControl).IsAssignableFrom(type) && !typeof(LiftPlatform).IsAssignableFrom(type) && !typeof(HitSlidePlatform).IsAssignableFrom(type))
		{
			return typeof(BellBench).IsAssignableFrom(type);
		}
		return true;
	}

	private static void LiftRoutinePostfix(LiftControl __instance, ref IEnumerator __result)
	{
		LocalSession localSession = NativeSession();
		if (localSession != null && !(__result is WorldRoutine))
		{
			__result = localSession.LiftCameras.Wrap(__instance, __result);
		}
	}

	private static Exception? CameraModeFinalizer(CameraController __instance, Exception? __exception)
	{
		LocalSession? localSession = NativeSession();
		localSession?.LiftCameras?.Observe(__instance);
		localSession?.CameraPositions?.Observe(__instance);
		return __exception;
	}

	private static void LiftCameraMode(CameraController camera, CameraController.CameraMode mode, LiftControl lift)
	{
		LocalSession localSession = NativeSession();
		if (localSession == null)
		{
			camera.SetMode(mode);
		}
		else
		{
			localSession.LiftCameras.SetMode(lift, camera, (int)mode);
		}
	}

	private static void WeaverCameraMode(CameraController camera, CameraController.CameraMode mode, WeaverLift lift, bool entering)
	{
		LocalSession localSession = NativeSession();
		if (localSession == null)
		{
			camera.SetMode(mode);
		}
		else
		{
			localSession.LiftCameras.WeaverMode(lift, camera, (int)mode, entering);
		}
	}

	internal static IEnumerable<CodeInstruction> LiftCameraTranspiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
	{
		return CameraModeTranspiler(instructions, __originalMethod, typeof(LiftControl), "LiftCameraMode", phase: false);
	}

	internal static IEnumerable<CodeInstruction> WeaverCameraTranspiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
	{
		return CameraModeTranspiler(instructions, __originalMethod, typeof(WeaverLift), "WeaverCameraMode", phase: true);
	}

	private static IEnumerable<CodeInstruction> CameraModeTranspiler(IEnumerable<CodeInstruction> instructions, MethodBase original, Type owner, string callback, bool phase)
	{
		MethodInfo method = typeof(CameraController).GetMethod("SetMode", new Type[1] { typeof(CameraController.CameraMode) });
		MethodInfo method2 = typeof(NativeHooks).GetMethod(callback, BindingFlags.Static | BindingFlags.NonPublic);
		FieldInfo fieldInfo = FieldAccess.Field(original.DeclaringType, "<>4__this");
		if (fieldInfo.FieldType != owner)
		{
			throw new InvalidOperationException("Lift iterator owner changed.");
		}
		List<CodeInstruction> list = new List<CodeInstruction>();
		int num = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (instruction.Calls(method))
			{
				CodeInstruction codeInstruction = new CodeInstruction(instruction)
				{
					opcode = OpCodes.Ldarg_0,
					operand = null
				};
				codeInstruction.blocks.Clear();
				CodeInstruction codeInstruction2 = new CodeInstruction(OpCodes.Call, method2);
				foreach (ExceptionBlock block in instruction.blocks)
				{
					if (block.blockType == ExceptionBlockType.EndExceptionBlock)
					{
						codeInstruction2.blocks.Add(block);
					}
					else
					{
						codeInstruction.blocks.Add(block);
					}
				}
				list.Add(codeInstruction);
				list.Add(new CodeInstruction(OpCodes.Ldfld, fieldInfo));
				if (phase)
				{
					list.Add(new CodeInstruction((num == 0) ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0));
				}
				list.Add(codeInstruction2);
				num++;
			}
			else
			{
				list.Add(instruction);
			}
		}
		if (num != 2)
		{
			throw new InvalidOperationException("Lift camera call contract changed: " + num);
		}
		return list;
	}

	private static bool VibrationMixerPrefix(ref VibrationMixer? __result)
	{
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return true;
		}
		VibrationMixer vibrationMixer = active.Haptics.SelectMixer(active.Context.Current, active.Context.IsTargetSelection, active.Haptics.Active);
		if (vibrationMixer == null)
		{
			return true;
		}
		__result = vibrationMixer;
		return false;
	}

	private static bool VibrationUpdatePrefix(PlatformVibrationHelper __instance)
	{
		LocalSession? active = LocalSession.Active;
		if (active == null)
		{
			return true;
		}
		return !active.Haptics.TryUpdate(__instance);
	}

	private static void AnimatorOwnerPrefix(Animator animator, out NativeContext.Lease __state)
	{
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = active?.Resolve(animator);
		__state = ((playerSlot == null) ? default(NativeContext.Lease) : active.Context.Enter(playerSlot));
	}

	private static void StopVibrationPostfix()
	{
		LocalSession active = LocalSession.Active;
		if (active != null && (active.Context.Current == null || active.Context.IsTargetSelection || VibrationManager.VibrationSetting == VibrationManager.VibrationSettings.Off))
		{
			active.Haptics.StopEmissions();
		}
	}

	private static void StopVibrationTagPostfix(string tag)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && (active.Context.Current == null || active.Context.IsTargetSelection))
		{
			active.Haptics.StopEmissions(tag);
		}
	}

	private static void SpawnPrefix(out PooledSpawnSource __state)
	{
		spawning++;
		__state = PooledSpawnSource.Capture(LocalSession.Active);
	}

	private static void SpawnPostfix(GameObject prefab, GameObject __result, PooledSpawnSource __state)
	{
		if ((bool)__result)
		{
			PartyAbyssWater.Spawned(prefab, __result);
		}
		if (__state.Current)
		{
			LocalSession session = __state.Session;
			PlayerSlot player = __state.Player;
			if ((bool)__result && !__result.GetComponent<CurrencyObjectBase>() && !__result.GetComponent<HealthManager>() && (!__result.GetComponent<DamageHero>() || (bool)__result.GetComponent<DamageEnemies>()))
			{
				session.BindPooled(__result, player, ClothBodyPrefabs.Matches(player.Hero, prefab));
			}
		}
	}

	private static Exception? SpawnFinalizer(Exception? __exception)
	{
		spawning = Math.Max(0, spawning - 1);
		return __exception;
	}

	private static void RecyclePrefix(GameObject obj)
	{
		LocalSession.Active?.ForgetPooled(obj);
	}

	private static void GameObjectPostfix(ref GameObject? __result)
	{
		if (ShadowScripts.Driving)
		{
			__result = ShadowScripts.MapReference(__result) as GameObject;
			return;
		}
		if (SequenceMirror.Replaying)
		{
			__result = SequenceMirror.MapReplayReference(__result) as GameObject;
			return;
		}
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = active?.Context.Current;
		if (active != null && playerSlot != null && playerSlot.Index != 0 && (bool)__result)
		{
			__result = ActorReferences.Remap(active, playerSlot, __result) as GameObject;
		}
		else if (active != null && (bool)__result && active.Count > 1)
		{
			__result = (GameObject)PrimarySceneReference(active, __result);
		}
	}

	private static void ObjectPostfix(ref UnityEngine.Object __result)
	{
		if (ShadowScripts.Driving)
		{
			__result = ShadowScripts.MapReference(__result)!;
			return;
		}
		if (SequenceMirror.Replaying)
		{
			__result = SequenceMirror.MapReplayReference(__result);
			return;
		}
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = active?.Context.Current;
		if (active != null && playerSlot != null && playerSlot.Index != 0 && (bool)__result)
		{
			__result = ActorReferences.Remap(active, playerSlot, __result);
		}
		else if (active != null && (bool)__result && active.Count > 1)
		{
			__result = PrimarySceneReference(active, __result);
		}
	}

	private static float lastReverseRemapLog = -100f;

	// A scene script bound to P1 (e.g. Tut_01's intro, adopted when P2 joined) can end up holding a
	// reference to P2's Hornet in one of its variables; it then animated, bound and regained P2 while P1
	// stayed frozen in the lying sprite. While such a script runs, references into a guest Hornet are
	// read as P1's equivalent object.
	private static UnityEngine.Object PrimarySceneReference(LocalSession active, UnityEngine.Object value)
	{
		if (!active.Bound || value is not GameObject && value is not Component)
		{
			return value;
		}
		Fsm? machine = FsmOrigins.ExecutingMachine;
		if (machine == null || !ActorFsmOwnership.SceneOwnedBy(active, machine, active.Primary))
		{
			return value;
		}
		UnityEngine.Object obj = ActorReferences.ToPrimary(active, value, out PlayerSlot? from);
		if (from != null && obj != value && Time.unscaledTime - lastReverseRemapLog > 5f)
		{
			lastReverseRemapLog = Time.unscaledTime;
			active.ReportFlow("scene-hero", "P1 scene script " + machine.GameObject?.name + "/" + machine.Name + " state=" + machine.ActiveStateName + " referenced P" + (from.Index + 1) + "'s " + value.name + "; read as P1's", 1);
		}
		return obj;
	}

	private static bool FindPrefix(FindGameObject __instance)
	{
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return true;
		}
		if (__instance.withTag.Value == "Player" || __instance.objectName.Value == active.Primary.Hero.gameObject.name)
		{
			__instance.store.Value = active.Primary.Hero.gameObject;
			return false;
		}
		return true;
	}

	private static bool ReceivePrefix(EventRegister __instance, out NativeContext.Lease __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return true;
		}
		PlayerSlot playerSlot = active.Resolve(__instance) ?? active.Inventory.For(__instance);
		bool flag = playerSlot == null && active.Slides != null;
		if (flag)
		{
			string subscribedEvent = __instance.SubscribedEvent;
			bool flag2 = ((subscribedEvent == "FSM CANCEL" || subscribedEvent == "HERO DAMAGED") ? true : false);
			flag = flag2;
		}
		if (flag)
		{
			SlideSurface component = __instance.GetComponent<SlideSurface>();
			if ((bool)component)
			{
				playerSlot = active.Slides.NotificationOwner(component);
			}
		}
		PlayerSlot current = active.Context.Current;
		PartyDeath death = active.Death;
		if (death != null && death.BlockNotification(playerSlot, current ?? active.Primary, __instance.SubscribedEvent))
		{
			return false;
		}
		if (PersonalEvents.Contains(__instance.SubscribedEvent) && !PersonalNotificationAllowed(active, playerSlot))
		{
			return false;
		}
		if (playerSlot != null)
		{
			__state = active.Context.Enter(playerSlot);
		}
		else if (active.IsHud(__instance))
		{
			__state = active.Context.Enter(active.Primary);
		}
		return true;
	}

	private static bool HitPrefix(HitInstance hitInstance, out NativeContext.Lease __state)
	{
		LocalSession active = LocalSession.Active;
		__state = default;
		if (active == null)
		{
			return true;
		}
		PlayerSlot playerSlot = active.Resolve(hitInstance.Source);
		if (playerSlot == null && active.RetiredSource(hitInstance.Source))
		{
			return false;
		}
		__state = ((playerSlot == null) ? default(NativeContext.Lease) : active.Context.Enter(playerSlot));
		return true;
	}

	private static bool HitSourcePrefix(HitInstance damageInstance, out NativeContext.Lease __state)
	{
		LocalSession active = LocalSession.Active;
		__state = default;
		if (active == null)
		{
			return true;
		}
		PlayerSlot playerSlot = active.Resolve(damageInstance.Source);
		if (playerSlot == null && active.RetiredSource(damageInstance.Source))
		{
			return false;
		}
		__state = ((playerSlot == null) ? default(NativeContext.Lease) : active.Context.Enter(playerSlot));
		return true;
	}

	private static bool PickupContactPrefix(Collider2D collision, out NativeContext.Lease __state)
	{
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = active?.Resolve(collision);
		__state = default;
		if (playerSlot == null)
		{
			if (active != null)
			{
				return !active.RetiredSource(collision ? collision.gameObject : null);
			}
			return true;
		}
		if (!playerSlot.Alive || playerSlot.Suspended || playerSlot.WaitingForExit || active.Rescue.IsGhost(playerSlot))
		{
			return false;
		}
		__state = active.Context.Enter(playerSlot);
		return true;
	}

	private static bool AutomaticPickupPrefix(CollectableItemPickup __instance, out NativeContext.Lease __state)
	{
		LocalSession active = LocalSession.Active;
		__state = default;
		if (active == null || active.Count < 2)
		{
			return true;
		}
		PlayerSlot playerSlot = active.Interactions.PickupOwner(__instance);
		if (playerSlot == null)
		{
			return false;
		}
		__state = active.Context.Enter(playerSlot);
		return true;
	}

	private static void PickupUpdatePrefix(CollectableItemPickup __instance)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && active.Count > 1)
		{
			active.Interactions.UpdatePickup(__instance);
		}
	}

	private static void PickupDisabledPrefix(CollectableItemPickup __instance)
	{
		LocalSession.Active?.Interactions.DisablePickup(__instance);
	}

	private static void AlertPrefix(AlertRange __instance, out NativeContext.Lease __state)
	{
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = active?.Enemies.For(__instance);
		__state = ((playerSlot == null) ? default(NativeContext.Lease) : active.Context.Enter(playerSlot, targetSelection: true));
		if (playerSlot != null)
		{
			AlertHero.Set(__instance, playerSlot.Hero);
			AlertHasHero.Set(__instance, value: true);
		}
	}

	private static void AlertPostfix(AlertRange __instance)
	{
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = active?.Context.Current;
		if (playerSlot != null && active.Context.IsTargetSelection && (object)AlertHero.Get(__instance) == playerSlot.Hero)
		{
			active.Enemies.Refreshed(__instance, playerSlot);
		}
	}

	private static void AlertQueryPrefix(AlertRange __instance)
	{
		LocalSession active = LocalSession.Active;
		PlayerSlot p = active?.Enemies.For(__instance);
		if (p != null && active.Enemies.NeedsRefresh(__instance, p))
		{
			active.Enemies.Refresh(__instance, p, () =>
			{
				AlertHero.Set(__instance, p.Hero);
				AlertHasHero.Set(__instance, value: true);
				NativeAlertSight(__instance);
			});
		}
	}

	private static void EnemyPrefix(Component __instance, MethodBase __originalMethod, out EnemyTargetScope __state)
	{
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = active?.Enemies.For(__instance, __originalMethod.Name == "UpdateWaitingForConditions");
		__state = ((playerSlot == null) ? default(EnemyTargetScope) : new EnemyTargetScope(active, __instance, playerSlot));
		if (playerSlot == null || !(__instance is Walker instance) || __originalMethod.Name != "UpdateWalking")
		{
			return;
		}
		try
		{
			LineOfSightDetector detector = WalkerSight.Get(instance);
			if ((bool)detector && active.Enemies.NeedsRefresh(detector, playerSlot))
			{
				active.Enemies.Refresh(detector, playerSlot, () =>
				{
					NativeSight(detector);
				});
			}
		}
		catch
		{
			__state.Dispose();
			__state = default;
			throw;
		}
	}

	private static void EnemyIteratorPrefix(object __instance, MethodBase __originalMethod, out EnemyTargetScope __state)
	{
		EnemyPrefix((WalkerV2)WalkerIteratorHost.GetValue(__instance), __originalMethod, out __state);
	}

	private static Exception? EnemyFinalizer(Exception? __exception, EnemyTargetScope __state)
	{
		try
		{
			LocalSession active = LocalSession.Active;
			if (__exception != null)
			{
				active?.Trace?.Record("enemy-exception", __exception.ToString());
			}
			else if (__state.Host is LineOfSightDetector)
			{
				PlayerSlot player = __state.Player;
				if (player != null && player.Handle == __state.Handle)
				{
					active?.Enemies.Refreshed(__state.Host, player);
				}
			}
		}
		finally
		{
			__state.Dispose();
		}
		return __exception;
	}

	private static bool PerformanceDestroyPrefix(HeroPerformanceRegion __instance)
	{
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return true;
		}
		PlayerSlot? playerSlot = active.Resolve(__instance);
		bool flag = playerSlot != null && playerSlot.Index > 0;
		if (!active.Performances.Destroy(__instance))
		{
			return !flag;
		}
		return false;
	}

	private static bool PerformancePlayingPrefix(ref bool __result)
	{
		PartyPerformances partyPerformances = LocalSession.Active?.Performances;
		if (partyPerformances == null || partyPerformances.IsPersonal)
		{
			return true;
		}
		__result = partyPerformances.Any;
		return false;
	}

	private static bool PerformanceAffectedPrefix(Transform transform, bool ignoreRange, ref HeroPerformanceRegion.AffectedState __result)
	{
		PartyPerformances partyPerformances = LocalSession.Active?.Performances;
		if (partyPerformances == null)
		{
			return true;
		}
		__result = partyPerformances.Affected(transform, ignoreRange);
		return false;
	}

	private static bool PerformanceRadiusPrefix(Transform transform, float radius, ref HeroPerformanceRegion.AffectedState __result)
	{
		PartyPerformances partyPerformances = LocalSession.Active?.Performances;
		if (partyPerformances == null)
		{
			return true;
		}
		__result = partyPerformances.AffectedRadius(transform, radius);
		return false;
	}

	private static bool PerformanceRangePrefix(Vector2 position, float radius, ref bool __result)
	{
		PartyPerformances partyPerformances = LocalSession.Active?.Performances;
		if (partyPerformances == null)
		{
			return true;
		}
		__result = partyPerformances.InRange(position, radius);
		return false;
	}

	private static Action? PerformanceStarted()
	{
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return PartyPerformances.NativeNotification(started: true);
		}
		return active.Performances.Notification(started: true);
	}

	private static Action? PerformanceStopped()
	{
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return PartyPerformances.NativeNotification(started: false);
		}
		return active.Performances.Notification(started: false);
	}

	private static void AppearanceSpritePostfix(tk2dBaseSprite __instance)
	{
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = active?.Resolve(__instance);
		if (active == null || playerSlot == null)
		{
			return;
		}
		try
		{
			active.Appearance.FrameChanged(playerSlot, __instance);
		}
		catch (Exception ex)
		{
			active.Appearance.LastError = ex.GetBaseException().Message;
		}
	}

	private static void AppearanceAnimationPostfix(tk2dSpriteAnimator __instance)
	{
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return;
		}
		try
		{
			PlayerSlot playerSlot = active.Resolve(__instance);
			if (playerSlot != null)
			{
				tk2dBaseSprite component = __instance.GetComponent<tk2dBaseSprite>();
				if ((bool)component)
				{
					active.Appearance.AnimationStarted(playerSlot, component, __instance.CurrentClip);
				}
			}
		}
		catch (Exception ex)
		{
			active.Appearance.LastError = "Tela al iniciar animación: " + ex.GetBaseException().Message;
		}
	}

	internal static IEnumerable<CodeInstruction> PerformanceNotificationTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		int starts = 0;
		int stops = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			CodeInstruction codeInstruction = new CodeInstruction(instruction);
			if (codeInstruction.opcode == OpCodes.Ldsfld && codeInstruction.operand is FieldInfo fieldInfo && fieldInfo.DeclaringType == typeof(HeroPerformanceRegion) && fieldInfo.FieldType == typeof(Action))
			{
				if (fieldInfo.Name == "StartedPerforming")
				{
					codeInstruction.opcode = OpCodes.Call;
					codeInstruction.operand = Callback("PerformanceStarted");
					starts++;
				}
				else if (fieldInfo.Name == "StoppedPerforming")
				{
					codeInstruction.opcode = OpCodes.Call;
					codeInstruction.operand = Callback("PerformanceStopped");
					stops++;
				}
			}
			yield return codeInstruction;
		}
		if (starts != 1 || stops != 1)
		{
			throw new InvalidOperationException("HeroPerformanceRegion changed its shared notification contract (" + starts + ", " + stops + ").");
		}
	}

	private static bool FriendlyFirePrefix(HeroBox __instance, GameObject damagingObject)
	{
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return true;
		}
		PlayerSlot playerSlot = active.Resolve(__instance);
		PlayerSlot playerSlot2 = active.Resolve(damagingObject);
		if (playerSlot != null && playerSlot2 != null)
		{
			return playerSlot == playerSlot2;
		}
		return true;
	}

	private static bool EquippedPrefix(bool force)
	{
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = active?.Context.Current;
		if (active == null || playerSlot == null || playerSlot.Index == 0 || active.Context.IsTargetSelection)
		{
			return true;
		}
		if (!force && !QueueEquips.Get(active.ToolManager))
		{
			return false;
		}
		ToolItemManager.RefreshEquippedState();
		playerSlot.Hero.RefreshSilk();
		EventRegister.SendEvent("TOOL EQUIPS CHANGED");
		Action action = EquippedCallbacks.Get();
		if (action != null)
		{
			Delegate[] invocationList = action.GetInvocationList();
			foreach (Delegate obj in invocationList)
			{
				PlayerSlot playerSlot2 = active.ResolveDelegateOwner(obj.Target);
				Assembly assembly = obj.Method.DeclaringType?.Assembly;
				if (playerSlot2 == playerSlot || (playerSlot2 == null && assembly != typeof(HeroController).Assembly && assembly != typeof(Graphic).Assembly))
				{
					((Action)obj)();
				}
			}
		}
		EventRegister.SendEvent("POST TOOL EQUIPS CHANGED");
		QueueEquips.Set(active.ToolManager, value: false);
		return false;
	}

	private static bool SpoolPrefix(MethodBase __originalMethod)
	{
		PlayerSlot playerSlot = LocalSession.Active?.Context.Current;
		if (playerSlot == null || playerSlot.Index == 0)
		{
			return true;
		}
		if (__originalMethod.Name == "RefreshSilk")
		{
			EventRegister.SendEvent("SILK REFRESHED");
		}
		return false;
	}

	private static bool SpoolUsingPrefix(ref bool __result)
	{
		PlayerSlot playerSlot = LocalSession.Active?.Context.Current;
		if (playerSlot == null || playerSlot.Index == 0)
		{
			return true;
		}
		__result = true;
		return false;
	}

	private static bool InvulPrefix(ref bool __result)
	{
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return true;
		}
		__result = HasProtection(active, active.Context.Current ?? active.Primary);
		return false;
	}

	internal static bool HasProtection(LocalSession s, PlayerSlot p)
	{
		return HasProtectionSource(s, p, (object)environmentalHit != p.Hero);
	}

	private static bool HasProtectionSource(LocalSession s, PlayerSlot p, bool grace)
	{
		foreach (UnityEngine.Object item in UnityInvul.Get())
		{
			if ((bool)item)
			{
				PlayerSlot playerSlot = s.Resolve(item);
				if (playerSlot == null || playerSlot == p)
				{
					return true;
				}
			}
		}
		foreach (object item2 in ManagedInvul.Get())
		{
			if (item2 is PartyProtection.Token token)
			{
				if ((grace || !token.Grace) && token.Covers(s, p))
				{
					return true;
				}
			}
			else if (item2 != null)
			{
				PlayerSlot playerSlot2 = s.Resolve(item2);
				if (playerSlot2 == null || playerSlot2 == p)
				{
					return true;
				}
			}
		}
		return false;
	}

	private static bool WorldColliderPrefix(object __instance, MethodBase __originalMethod, object[] __args, out NativeContext.Lease __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return true;
		}
		PlayerSlot playerSlot = ContactOwner(active, __args, out var retired);
		if (playerSlot == null)
		{
			return !retired;
		}
		if (__instance is RestBench bench && __args[0] is Collider2D collider)
		{
			active.Benches.Contact(bench, playerSlot, collider, __originalMethod.Name == "OnTriggerEnter2D");
		}
		bool flag = ContactAllowed(active, playerSlot);
		bool flag2 = active.Trace?.Enabled ?? false;
		if (flag2)
		{
			bool flag3;
			switch (__originalMethod.Name)
			{
			case "OnTriggerEnter2D":
			case "OnTriggerExit2D":
			case "OnCollisionEnter2D":
			case "OnCollisionExit2D":
				flag3 = true;
				break;
			default:
				flag3 = false;
				break;
			}
			flag2 = flag3;
		}
		if (flag2)
		{
			active.Trace.Record("contact", __instance.GetType().Name + "/" + ((__instance is Component component && (bool)component) ? component.name : "") + " " + __originalMethod.Name + " allowed=" + flag, playerSlot.Index + 1);
		}
		if (!flag)
		{
			return false;
		}
		__state = active.Context.Enter(playerSlot);
		return true;
	}

	internal static bool ContactAllowed(LocalSession s, PlayerSlot p)
	{
		if (p.Ready && !p.Down && !p.Suspended && !p.WaitingForExit)
		{
			PartyTransports transports = s.Transports;
			if ((transports == null || !transports.Has(p)) && p.Error.Length == 0 && p.Data.health > 0 && !p.Hero.cState.dead && !p.Hero.cState.hazardDeath)
			{
				if (p.Index == 0)
				{
					goto IL_00ab;
				}
				if (s.RoomReady)
				{
					PartyRoomArrival arrival = s.Arrival;
					if (arrival == null || !arrival.Holds(p))
					{
						goto IL_00ab;
					}
				}
			}
		}
		return false;
		IL_00ab:
		return !s.Rescue.IsGhost(p);
	}

	private static PlayerSlot? ContactOwner(LocalSession s, object[] args, out bool retired)
	{
		retired = false;
		int num = 0;
		while (num < args.Length)
		{
			object obj = args[num];
			Component component;
			GameObject gameObject2;
			if (!(obj is Collider2D collider2D))
			{
				if (!(obj is Collision2D collision2D))
				{
					if (!(obj is HitInstance hitInstance))
					{
						if (!(obj is GameObject gameObject))
						{
							component = obj as Component;
							if ((object)component != null)
							{
								goto IL_00a9;
							}
							goto IL_00bd;
						}
						gameObject2 = gameObject;
					}
					else
					{
						gameObject2 = hitInstance.Source;
					}
				}
				else
				{
					if (!collision2D.collider)
					{
						goto IL_00bd;
					}
					gameObject2 = collision2D.collider.gameObject;
				}
			}
			else
			{
				if (!collider2D)
				{
					component = (Component)obj;
					goto IL_00a9;
				}
				gameObject2 = collider2D.gameObject;
			}
			goto IL_00c0;
			IL_00c0:
			GameObject gameObject3 = gameObject2;
			if ((bool)gameObject3)
			{
				PlayerSlot playerSlot = s.Resolve(gameObject3);
				if (playerSlot != null)
				{
					return playerSlot;
				}
				if (s.RetiredSource(gameObject3))
				{
					retired = true;
					return null;
				}
			}
			num++;
			continue;
			IL_00a9:
			if (!component)
			{
				goto IL_00bd;
			}
			gameObject2 = component.gameObject;
			goto IL_00c0;
			IL_00bd:
			gameObject2 = null;
			goto IL_00c0;
		}
		return null;
	}

	private static bool AttackArgumentPrefix(object[] __args, out NativeContext.Lease __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return true;
		}
		PlayerSlot playerSlot = ContactOwner(active, __args, out var retired);
		if (playerSlot == null)
		{
			return !retired;
		}
		if (!ContactAllowed(active, playerSlot))
		{
			return false;
		}
		__state = active.Context.Enter(playerSlot);
		return true;
	}

	private static bool TinkSourcePrefix(TinkEffect __instance, GameObject obj, bool isNailAttack, ref Vector2 tinkPosition, ref bool __result, out NativeContext.Lease __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return true;
		}
		if (isNailAttack)
		{
			PartyNailClashes nailClashes = active.NailClashes;
			if (nailClashes != null && nailClashes.Block(obj, __instance))
			{
				tinkPosition = default;
				__result = false;
				return false;
			}
		}
		PlayerSlot playerSlot = active.Resolve(obj);
		if (playerSlot == null && !active.RetiredSource(obj))
		{
			return true;
		}
		if (playerSlot == null || !ContactAllowed(active, playerSlot))
		{
			tinkPosition = default;
			__result = false;
			return false;
		}
		__state = active.Context.Enter(playerSlot);
		return true;
	}

	private static bool AlliedRecoilPrefix(NailSlashRecoil __instance, DamageEnemies.HitResponse response, MethodBase __originalMethod, out NativeContext.Lease __state)
	{
		__state = default;
		LocalSession? active = LocalSession.Active;
		if (active != null && active.NailClashes?.Block(__instance, response.Target) == true)
		{
			return false;
		}
		return ScopePrefix(__instance, __originalMethod, out __state);
	}

	private static bool ShroomContactPrefix(CollisionEnterEvent __instance, MethodBase __originalMethod, object[] __args, out NativeContext.Lease __state)
	{
		__state = default;
		LocalSession active = LocalSession.Active;
		if (active == null || !__instance.GetComponentInParent<BounceShroom>())
		{
			return true;
		}
		for (int i = 0; i < __args.Length; i++)
		{
			if (__args[i] is Collision2D collision2D && (bool)collision2D.collider)
			{
				PlayerSlot playerSlot = active.Resolve(collision2D.collider);
				if (playerSlot != null && (collision2D.collider.gameObject.layer != 9 || collision2D.collider.GetComponentInParent<HeroController>() != playerSlot.Hero))
				{
					return false;
				}
			}
		}
		return WorldColliderPrefix(__instance, __originalMethod, __args, out __state);
	}

	private static bool BounceHitPrefix(object __instance, HitInstance damageInstance, ref IHitResponder.HitResponse __result, out NativeContext.Lease __state)
	{
		LocalSession active = LocalSession.Active;
		__state = default;
		if (active == null)
		{
			return true;
		}
		if (active.Bounces.EnterHit(__instance, damageInstance, remember: true, out __state))
		{
			return true;
		}
		__result = IHitResponder.Response.None;
		return false;
	}

	private static bool BounceRespondPrefix(object __instance, HitInstance damageInstance, ref bool __result, out NativeContext.Lease __state)
	{
		LocalSession active = LocalSession.Active;
		__state = default;
		if (active == null)
		{
			return true;
		}
		if (active.Bounces.EnterHit(__instance, damageInstance, remember: false, out __state))
		{
			return true;
		}
		__result = false;
		return false;
	}

	private static bool BounceOwnerPrefix(object __instance, MethodBase __originalMethod, out NativeContext.Lease __state)
	{
		LocalSession active = LocalSession.Active;
		__state = default;
		return active?.Bounces.Scope(__instance, __originalMethod.Name == "OnDestroy", out __state) ?? true;
	}

	private static void BounceDestroyedPostfix(object __instance)
	{
		LocalSession.Active?.Bounces.Forget(__instance);
	}

	private static bool BounceLatePrefix(BouncePod __instance)
	{
		return LocalSession.Active?.Bounces.Tick(__instance) ?? true;
	}

	private static bool PlatformRefreshPrefix(HeroPlatformStick __instance, MethodBase __originalMethod)
	{
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound)
		{
			return true;
		}
		active.Platforms.Changed(__instance);
		return __originalMethod.Name != "Refresh";
	}

	private static void PlatformDisablePrefix(HeroPlatformStick __instance)
	{
		LocalSession.Active?.Platforms.Disable(__instance);
	}

	private static bool PlatformContactPrefix(HeroPlatformStick __instance, Collision2D collision, MethodBase __originalMethod)
	{
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound)
		{
			return true;
		}
		Collider2D collider = collision.collider;
		if (!collider)
		{
			return false;
		}
		PlayerSlot playerSlot = active.Resolve(collider);
		if (playerSlot == null)
		{
			return !active.RetiredSource(collider.gameObject);
		}
		if (collider.gameObject.layer != 9 || collider.GetComponentInParent<HeroController>() != playerSlot.Hero)
		{
			return false;
		}
		bool flag = __originalMethod.Name == "OnCollisionExit2D";
		active.Platforms.Contact(__instance, playerSlot, collider, flag, !flag && collision.GetSafeContact().Normal.y < 0f);
		return false;
	}

	private static void PlatformSplitPostfix(HeroPlatformCollisionSplit __instance)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && active.Bound)
		{
			active.Platforms.RegisterSplit(__instance);
			active.Platforms.SyncSplits();
		}
	}

	private static bool PlatformSplitContactPrefix(HeroPlatformCollisionSplit __instance, Collider2D collider)
	{
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound || !collider)
		{
			return true;
		}
		PlayerSlot playerSlot = active.Resolve(collider);
		if (playerSlot == null)
		{
			return !active.RetiredSource(collider.gameObject);
		}
		if (collider.gameObject.layer != 9 || collider.GetComponentInParent<HeroController>() != playerSlot.Hero)
		{
			return true;
		}
		active.Platforms.RegisterSplit(__instance);
		active.Platforms.SyncSplits();
		return false;
	}

	private static bool TriggerContactPrefix(TriggerEnterEvent __instance, Collider2D other, MethodBase __originalMethod, out PlateCollisionLease __state)
	{
		ContactOrigin.Lease origin = ContactOrigin.Enter(other);
		NativeContext.Lease context = default;
		__state = new PlateCollisionLease(context, origin);
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound || !other)
		{
			return true;
		}
		PlayerSlot playerSlot = active.Resolve(other);
		if (playerSlot == null)
		{
			return !active.RetiredSource(other.gameObject);
		}
		if (__originalMethod.Name != "OnTriggerExit2D" && (!playerSlot.Requested || !playerSlot.Ready || playerSlot.Down || playerSlot.Suspended || playerSlot.WaitingForExit || playerSlot.Error.Length > 0 || playerSlot.Data.health <= 0))
		{
			return false;
		}
		try
		{
			active.Triggers.Observe(__instance, other);
			context = active.Context.Enter(playerSlot);
			__state = new PlateCollisionLease(context, origin);
			return true;
		}
		catch
		{
			context.Dispose();
			origin.Dispose();
			throw;
		}
	}

	private static Exception? TriggerContactFinalizer(Exception? __exception, PlateCollisionLease __state)
	{
		try
		{
			return ScopeFinalizer(__exception, default);
		}
		finally
		{
			__state.Dispose();
		}
	}

	private static bool TriggerDelayPrefix(TriggerEnterEvent __instance, ref bool __result)
	{
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound)
		{
			return true;
		}
		return !active.Triggers.Delay(__instance, out __result);
	}

	private static bool TriggerListPrefix(List<Collider2D> list, Action<Collider2D> action)
	{
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound || !(action.Target is TriggerEnterEvent target))
		{
			return true;
		}
		return !active.Triggers.Process(target, list, (object contact) =>
		{
			action((Collider2D)contact);
		});
	}

	private static void TriggerDisabledPrefix(TriggerEnterEvent __instance)
	{
		LocalSession.Active?.Triggers?.Forget(__instance);
	}

	private static bool PlateCollisionPrefix(object __instance, MethodBase __originalMethod, object[] __args, Collision2D collision, out PlateCollisionLease __state)
	{
		ContactOrigin.Lease origin = ContactOrigin.Enter(collision.collider);
		NativeContext.Lease __state2 = default;
		try
		{
			bool result = WorldColliderPrefix(__instance, __originalMethod, __args, out __state2);
			__state = new PlateCollisionLease(__state2, origin);
			return result;
		}
		catch
		{
			__state2.Dispose();
			origin.Dispose();
			throw;
		}
	}

	private static Exception? PlateCollisionFinalizer(Exception? __exception, PlateCollisionLease __state)
	{
		try
		{
			return ScopeFinalizer(__exception, default);
		}
		finally
		{
			__state.Dispose();
		}
	}

	private static bool PlateTouchPrefix(PressurePlateBase __instance, GameObject touchingPlayer, MethodBase __originalMethod)
	{
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound)
		{
			return true;
		}
		bool flag = __originalMethod.Name == "OnTouchEnd";
		if (!flag && active.Switches.ConsumePress(__instance))
		{
			return true;
		}
		object contact = ((ContactOrigin.Current is Collider2D collider2D && (bool)collider2D && collider2D.gameObject == touchingPlayer) ? ((UnityEngine.Object)collider2D) : ((UnityEngine.Object)touchingPlayer));
		active.Switches.Touch(__instance, touchingPlayer, contact, flag);
		return false;
	}

	private static bool ButtonTouchPrefix(SimpleButton __instance, Collider2D other, MethodBase __originalMethod)
	{
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound)
		{
			return true;
		}
		if ((bool)other)
		{
			active.Switches.Touch(__instance, other.gameObject, other, __originalMethod.Name == "OnTriggerExited");
		}
		return false;
	}

	private static void BounceQueueClear(List<(BouncePod, HitInstance)> list)
	{
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			list.Clear();
		}
		else
		{
			active.Bounces.ClearProcessed(list);
		}
	}

	internal static IEnumerable<CodeInstruction> BounceQueueTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		MethodInfo method = typeof(List<(BouncePod, HitInstance)>).GetMethod("Clear", Type.EmptyTypes);
		MethodInfo operand = Callback("BounceQueueClear");
		List<CodeInstruction> list = new List<CodeInstruction>();
		int num = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (instruction.Calls(method))
			{
				list.Add(new CodeInstruction(instruction)
				{
					opcode = OpCodes.Call,
					operand = operand
				});
				num++;
			}
			else
			{
				list.Add(instruction);
			}
		}
		if (num != 2)
		{
			throw new InvalidOperationException("BouncePod.LateUpdate queue contract changed.");
		}
		return list;
	}

	private static void CameraInstantPrefix(CameraController __instance, out CameraInstantScope __state)
	{
		__state = default;
		LocalSession localSession = NativeSession();
		if (localSession == null || !localSession.Bound || localSession.CameraPositions == null)
		{
			return;
		}
		CameraPositioningPrefix(__instance);
		NativeContext.Lease context = localSession.Context.Enter(localSession.Primary);
		try
		{
			__state = new CameraInstantScope(context, localSession.CameraPositions.Instant(__instance));
		}
		catch
		{
			context.Dispose();
			throw;
		}
	}

	private static Exception? CameraInstantFinalizer(Exception? __exception, CameraInstantScope __state)
	{
		RoutineErrors routineErrors = default;
		if (__exception != null)
		{
			routineErrors.Add(__exception);
		}
		try
		{
			__state.Request?.Finish(__exception);
		}
		catch (Exception error)
		{
			routineErrors.Add(error);
		}
		try
		{
			__state.Context.Dispose();
		}
		catch (Exception error2)
		{
			routineErrors.Add(error2);
		}
		return routineErrors.Result("Instant camera positioning and cleanup failed.");
	}

	private static void CameraPositionMode(CameraController camera, CameraController.CameraMode mode, object iterator)
	{
		if (!CameraPositioning.Mode(camera, (int)mode, iterator))
		{
			camera.SetMode(mode);
		}
	}

	private static void CameraPositionFlagWrite(bool value, object iterator)
	{
		if (!CameraPositioning.Flag(value, iterator))
		{
			CameraPositionFlag.Set(value);
		}
	}

	private static void CameraPositionHandleWrite(CameraController camera, Coroutine? value, object iterator)
	{
		if (!CameraPositioning.Handle(camera, value, iterator))
		{
			CameraPositionHandle.Set(camera, value);
		}
	}

	internal static IEnumerable<CodeInstruction> CameraPositionTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		List<CodeInstruction> list = new List<CodeInstruction>();
		int num = 0;
		int num2 = 0;
		int num3 = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			string text = null;
			if (instruction.operand is MethodInfo methodInfo && methodInfo.DeclaringType == typeof(CameraController))
			{
				if (methodInfo.Name == "SetMode")
				{
					text = "CameraPositionMode";
					num++;
				}
				else if (methodInfo.Name == "set_IsPositioningCamera")
				{
					text = "CameraPositionFlagWrite";
					num2++;
				}
			}
			else if (instruction.opcode == OpCodes.Stfld && object.Equals(instruction.operand, FieldAccess.Field(typeof(CameraController), "positionToHeroCoroutine")))
			{
				text = "CameraPositionHandleWrite";
				num3++;
			}
			if (text == null)
			{
				list.Add(instruction);
				continue;
			}
			CodeInstruction codeInstruction = new CodeInstruction(instruction)
			{
				opcode = OpCodes.Ldarg_0,
				operand = null
			};
			codeInstruction.blocks.Clear();
			CodeInstruction codeInstruction2 = new CodeInstruction(OpCodes.Call, typeof(NativeHooks).GetMethod(text, BindingFlags.Static | BindingFlags.NonPublic));
			foreach (ExceptionBlock block in instruction.blocks)
			{
				if (block.blockType == ExceptionBlockType.EndExceptionBlock)
				{
					codeInstruction2.blocks.Add(block);
				}
				else
				{
					codeInstruction.blocks.Add(block);
				}
			}
			list.Add(codeInstruction);
			list.Add(codeInstruction2);
		}
		if (num != 5 || num2 != 1 || num3 != 1)
		{
			throw new InvalidOperationException("Native camera positioning contract changed: " + num + "/" + num2 + "/" + num3);
		}
		return list;
	}

	private static void CameraPositioningPrefix(CameraController __instance)
	{
		LocalSession.Active?.Camera.NativePositioning(__instance);
	}

	private static void CameraPrefix(CameraController __instance)
	{
		LocalSession.Active?.Camera.Prepare(__instance);
	}

	private static void CameraPostfix(CameraController __instance)
	{
		LocalSession.Active?.Camera.Apply(__instance);
	}

	private static bool CameraLockContactPrefix(TrackTriggerObjects __instance, Collider2D collision)
	{
		LocalSession active = LocalSession.Active;
		if (!(__instance is CameraLockArea) || active == null || !active.Bound)
		{
			return true;
		}
		PlayerSlot owner = active.Resolve(collision);
		return active.Camera.AllowNativeLockContact(owner, active.RetiredSource(collision ? collision.gameObject : null));
	}

	private static bool CameraOffsetContactPrefix(Collider2D collision)
	{
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound)
		{
			return true;
		}
		return active.Camera.AllowNativeLockContact(active.Resolve(collision), active.RetiredSource(collision ? collision.gameObject : null));
	}

	private static void CameraLockOwnerPrefix(TrackTriggerObjects __instance, out NativeContext.Lease __state)
	{
		LocalSession active = LocalSession.Active;
		__state = ((__instance is CameraLockArea && active != null && active.Bound) ? active.Context.Enter(active.Primary) : default(NativeContext.Lease));
	}

	internal static Collider2D[] CameraLockQueryBuffer(TrackTriggerObjects area)
	{
		if (!(area is CameraLockArea))
		{
			return NativeTriggerBuffer.Get();
		}
		return CameraQueries.GetValue(area, (TrackTriggerObjects _) => new CameraQuery()).Buffer;
	}

	internal static IEnumerable<CodeInstruction> CameraLockQueryTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		int replaced = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (instruction.opcode == OpCodes.Ldsfld && instruction.operand is FieldInfo fieldInfo && fieldInfo.DeclaringType == typeof(TrackTriggerObjects) && fieldInfo.Name == "_tempResults")
			{
				CodeInstruction codeInstruction = new CodeInstruction(instruction)
				{
					opcode = OpCodes.Ldarg_0,
					operand = null
				};
				codeInstruction.blocks.Clear();
				CodeInstruction call = new CodeInstruction(OpCodes.Call, typeof(NativeHooks).GetMethod("CameraLockQueryBuffer", BindingFlags.Static | BindingFlags.NonPublic));
				foreach (ExceptionBlock block in instruction.blocks)
				{
					if (block.blockType == ExceptionBlockType.EndExceptionBlock)
					{
						call.blocks.Add(block);
					}
					else
					{
						codeInstruction.blocks.Add(block);
					}
				}
				yield return codeInstruction;
				yield return call;
				replaced++;
			}
			else
			{
				yield return instruction;
			}
		}
		if (replaced == 0)
		{
			throw new InvalidOperationException("Native camera overlap buffer contract changed.");
		}
	}

	private static bool WalkEnter(WalkArea __instance, Collider2D otherCollider)
	{
		return LocalSession.Active?.Contacts.Walk(__instance, otherCollider, exit: false) ?? true;
	}

	private static bool WalkExit(WalkArea __instance, Collider2D otherCollider)
	{
		return LocalSession.Active?.Contacts.Walk(__instance, otherCollider, exit: true) ?? true;
	}

	private static void WalkDisable(WalkArea __instance)
	{
		LocalSession.Active?.Contacts.DisableWalk(__instance);
	}

	private static bool HazardPrefix(HazardRespawnTrigger __instance, Collider2D otherCollider)
	{
		return LocalSession.Active?.Contacts.Hazard(__instance, otherCollider) ?? true;
	}

	private static bool WaterfallEnter(WaterfallRegion __instance, Collider2D other)
	{
		return LocalSession.Active?.Contacts.Waterfall(__instance, other, exit: false) ?? true;
	}

	private static bool WaterfallExit(WaterfallRegion __instance, Collider2D other)
	{
		return LocalSession.Active?.Contacts.Waterfall(__instance, other, exit: true) ?? true;
	}

	private static bool WaterfallTick(WaterfallRegion __instance)
	{
		return LocalSession.Active?.Contacts.WaterfallTick(__instance) ?? true;
	}

	private static bool WaterEnter(SurfaceWaterRegion __instance, Collider2D collision)
	{
		return LocalSession.Active?.Surfaces.WaterContact(__instance, collision, exit: false) ?? true;
	}

	private static bool WaterExit(SurfaceWaterRegion __instance, Collider2D collision)
	{
		return LocalSession.Active?.Surfaces.WaterContact(__instance, collision, exit: true) ?? true;
	}

	private static void WaterDisable(SurfaceWaterRegion __instance)
	{
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return;
		}
		try
		{
			active.Surfaces.DisableWater(__instance);
		}
		finally
		{
			try
			{
				active.AbyssWater?.DisableSurface(__instance);
			}
			finally
			{
				active.Maggots?.DisableSurface(__instance);
			}
		}
	}

	private static bool WaterReentry(HeroWaterController waterControl, HeroController hero)
	{
		return LocalSession.Active?.Surfaces.Reentry(waterControl, hero) ?? true;
	}

	private static bool WaterCount(ref int __result)
	{
		LocalSession active = LocalSession.Active;
		if (active == null)
		{
			return true;
		}
		__result = active.Surfaces.InsideCount(active.Context.Current ?? active.Primary);
		return false;
	}

	private static bool AbyssContact(AbyssWater water, HeroController hero, bool exit, out NativeContext.Lease state)
	{
		state = default;
		LocalSession localSession = NativeSession();
		PartyAbyssWater partyAbyssWater = localSession?.AbyssWater;
		if (partyAbyssWater == null)
		{
			return true;
		}
		PlayerSlot playerSlot = partyAbyssWater.Player(hero);
		if (playerSlot == null)
		{
			if (partyAbyssWater.Retired(hero))
			{
				return false;
			}
			state = localSession.Context.Enter(localSession.Primary, targetSelection: true);
			return true;
		}
		if (!partyAbyssWater.Contact(water, playerSlot, exit))
		{
			return false;
		}
		state = localSession.Context.Enter(playerSlot);
		return true;
	}

	private static bool AbyssEnterPrefix(AbyssWater __instance, HeroController hc, out NativeContext.Lease __state)
	{
		return AbyssContact(__instance, hc, exit: false, out __state);
	}

	private static bool AbyssExitPrefix(AbyssWater __instance, HeroController hc, out NativeContext.Lease __state)
	{
		return AbyssContact(__instance, hc, exit: true, out __state);
	}

	private static void AbyssRoutinePostfix(AbyssWater __instance, ref IEnumerator __result)
	{
		PartyAbyssWater partyAbyssWater = NativeSession()?.AbyssWater;
		if (partyAbyssWater != null)
		{
			__result = partyAbyssWater.Wrap(__instance, __result);
		}
	}

	private static HeroController? AbyssHeroRead(AbyssWater host, object routine, Transform? target)
	{
		PartyAbyssWater partyAbyssWater = LocalSession.Active?.AbyssWater;
		if (partyAbyssWater == null)
		{
			return (HeroController)AbyssInside.GetValue(host);
		}
		return partyAbyssWater.Read(host, routine, target);
	}

	internal static IEnumerable<CodeInstruction> AbyssReadTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		int num = 0;
		List<CodeInstruction> list = new List<CodeInstruction>();
		foreach (CodeInstruction instruction in instructions)
		{
			if (instruction.opcode == OpCodes.Ldfld && object.Equals(instruction.operand, AbyssInside))
			{
				CodeInstruction codeInstruction = new CodeInstruction(instruction)
				{
					opcode = OpCodes.Ldarg_0,
					operand = null
				};
				codeInstruction.blocks.Clear();
				CodeInstruction codeInstruction2 = new CodeInstruction(OpCodes.Call, Callback("AbyssHeroRead"));
				foreach (ExceptionBlock block in instruction.blocks)
				{
					if (block.blockType == ExceptionBlockType.EndExceptionBlock)
					{
						codeInstruction2.blocks.Add(block);
					}
					else
					{
						codeInstruction.blocks.Add(block);
					}
				}
				list.Add(codeInstruction);
				list.Add(new CodeInstruction(OpCodes.Ldarg_0));
				list.Add(new CodeInstruction(OpCodes.Ldfld, AbyssTarget));
				list.Add(codeInstruction2);
				num++;
			}
			else
			{
				list.Add(instruction);
			}
		}
		if (num != 2)
		{
			throw new InvalidOperationException("AbyssWater native effect reader contract changed.");
		}
		return list;
	}

	private static bool ConveyorEnter(ConveyorZone __instance, Collider2D collision)
	{
		return LocalSession.Active?.Surfaces.ConveyorContact(__instance, collision, exit: false) ?? true;
	}

	private static bool ConveyorExit(ConveyorZone __instance, Collider2D collision)
	{
		return LocalSession.Active?.Surfaces.ConveyorContact(__instance, collision, exit: true) ?? true;
	}

	private static void ConveyorDisable(ConveyorZone __instance)
	{
		LocalSession.Active?.Surfaces.DisableConveyor(__instance);
	}

	private static void ConveyorChanged(ConveyorZone __instance)
	{
		LocalSession.Active?.Surfaces.ConveyorSpeedChanged(__instance);
	}

	private static bool PrimaryCameraTarget(CameraTarget __instance)
	{
		LocalSession active = LocalSession.Active;
		PlayerSlot playerSlot = active?.Context.Current;
		if (active != null && active.Bound && playerSlot != null && playerSlot.Index != 0)
		{
			return (object)CameraTargetHero.Get(__instance) != active.Primary.Hero;
		}
		return true;
	}

	internal static bool CameraTargetMethodScope(LocalSession s, PlayerSlot? body, bool retired, out NativeContext.Lease scope)
	{
		scope = default;
		if (retired || (body != null && !s.IsCurrent(body)))
		{
			return false;
		}
		scope = s.Context.Enter(body ?? s.Primary);
		return true;
	}

	private static bool CameraTargetMethodPrefix(CameraTargetMethods __instance, out NativeContext.Lease __state)
	{
		LocalSession localSession = NativeSession();
		__state = default;
		if (localSession == null || !localSession.Bound)
		{
			return true;
		}
		Fsm fsm = __instance.Fsm;
		MonoBehaviour monoBehaviour = fsm?.Owner;
		bool retired = (object)monoBehaviour != null && (!monoBehaviour || localSession.RetiredSource(monoBehaviour.gameObject));
		return CameraTargetMethodScope(localSession, localSession.Resolve(fsm), retired, out __state);
	}

	internal void WriteManifest()
	{
		string text = Path.Combine(Paths.BepInExRootPath, "Local8-Reports");
		Directory.CreateDirectory(text);
		File.WriteAllLines(Path.Combine(text, "Local8-native-hooks.txt"), new string[2] { "Local8 0.145.0-preview147", "Target 1.0.30000; Unity runtime not validated by the build tests." }.Concat(from m in installed
			select m.DeclaringType?.FullName + " :: " + m into x
			orderby x
			select x));
	}

	public void Dispose()
	{
		List<Exception> list = new List<Exception>();
		MethodBase[] array = installed.ToArray();
		foreach (MethodBase methodBase in array)
		{
			try
			{
				harmony.Unpatch(methodBase, HarmonyPatchType.All, "io.github.raulsb-code.silksonglocal8.actors");
				installed.Remove(methodBase);
			}
			catch (Exception item)
			{
				list.Add(item);
			}
		}
		scanned.Clear();
		inventoryTypes.Clear();
		spawning = 0;
		if (list.Count > 0)
		{
			throw new AggregateException("Local8 hook cleanup failed", list);
		}
	}

	private void InstallPartyControllers()
	{
		Named(typeof(UnityInputDeviceManager), "QueryJoystickInfo", "LegacyScanPrefix");
		string[] array = new string[2] { "Update", "ReloadDevices" };
		foreach (string name in array)
		{
			Patch(typeof(UnityInputDeviceManager).GetMethod(name, BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), null, null, null, "LegacyRefreshTranspiler");
		}
		Named(typeof(UnityInputDeviceManager), "DetectJoystickDevice", "LegacyRealPort");
		array = new string[2] { "ControllerAttached", "ControllerActivated" };
		foreach (string name2 in array)
		{
			Named(typeof(InputHandler), name2, "PrimaryControllerPrefix");
		}
		Named(typeof(PlayerActionSet), "Update", "OwnedActionPoll", "OwnedActionSample");
	}

	private static void LegacyScanPrefix(UnityInputDeviceManager __instance)
	{
		PartyControllers.BeforeLegacyScan(__instance);
	}

	private static bool LegacyRealPort(string unityJoystickName)
	{
		LocalSession? active = LocalSession.Active;
		if (active != null && active.Bound)
		{
			return !string.IsNullOrEmpty(unityJoystickName);
		}
		return true;
	}

	private static IEnumerable<CodeInstruction> LegacyRefreshTranspiler(IEnumerable<CodeInstruction> instructions)
	{
		MethodInfo native = typeof(UnityInputDeviceManager).GetMethod("DetachDevices", BindingFlags.Instance | BindingFlags.NonPublic);
		int rewrites = 0;
		foreach (CodeInstruction instruction in instructions)
		{
			if (instruction.Calls(native))
			{
				rewrites++;
				yield return new CodeInstruction(instruction)
				{
					opcode = OpCodes.Call,
					operand = Callback("RefreshLegacyPorts")
				};
			}
			else
			{
				yield return instruction;
			}
		}
		if (rewrites != 1)
		{
			throw new InvalidOperationException("The native legacy joystick refresh changed.");
		}
	}

	private static void RefreshLegacyPorts(UnityInputDeviceManager manager)
	{
		PartyControllers.DetachChangedLegacyPorts(manager);
	}

	private static bool PrimaryControllerPrefix(InputHandler __instance, InputDevice inputDevice)
	{
		LocalSession active = LocalSession.Active;
		if (active != null && active.Bound && (object)__instance == active.Input)
		{
			return PartyControllers.PrimaryCanUse(active, inputDevice);
		}
		return true;
	}

	private static bool OwnedActionPoll(PlayerActionSet __instance)
	{
		LocalSession active = LocalSession.Active;
		if (active == null || !active.Bound)
		{
			return true;
		}
		if (active.Primary.Actions == __instance)
		{
			active.Lobby?.RefreshPrimary(__instance);
		}
		PlayerSlot[] slots = active.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot.Index != 0 && playerSlot.Requested && playerSlot.Actions == __instance)
			{
				return PartyControllers.CanPoll(active, playerSlot);
			}
		}
		return true;
	}

	private static void OwnedActionSample(PlayerActionSet __instance, bool __runOriginal)
	{
		LocalSession active = LocalSession.Active;
		if (!__runOriginal || active == null || !active.Bound || !(__instance is HeroActions heroActions))
		{
			return;
		}
		PlayerSlot[] slots = active.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot.Requested && playerSlot.Ready && playerSlot.Actions == heroActions && active.IsCurrent(playerSlot))
			{
				ObserveNailInput(active, playerSlot, heroActions.Attack);
				break;
			}
		}
	}

	private static bool ShardCurrencyPrefix(int amount, CurrencyType type, bool showCounter)
	{
		LocalSession active = LocalSession.Active;
		if (type != CurrencyType.Shard || active == null || !active.Bound || !SharedWeakness.RequestedParty(active))
		{
			return true;
		}
		if (amount == 0)
		{
			return false;
		}
		PlayerSlot playerSlot = (active.Context.IsTargetSelection ? active.Primary : (active.Context.Current ?? active.Primary));
		int currencyCap = Gameplay.GetCurrencyCap(type);
		if (amount <= 0 && playerSlot != active.Primary)
		{
			PartyShards.Apply(active, playerSlot, amount, currencyCap);
			return false;
		}
		using (active.Context.Enter(active.Primary))
		{
			int shellShards = active.Primary.Data.ShellShards;
			CurrencyCounter.RefreshStartCount(type);
			PartyShards.Apply(active, playerSlot, amount, currencyCap);
			int num = active.Primary.Data.ShellShards - shellShards;
			if (showCounter && num != 0)
			{
				if (num > 0)
				{
					CurrencyCounter.Add(num, type);
				}
				else
				{
					CurrencyCounter.Take(-num, type);
				}
			}
			return false;
		}
	}
}
