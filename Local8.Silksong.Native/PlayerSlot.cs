using System;
using System.Collections.Generic;
using InControl;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PlayerSlot
{
	internal int PendingShardPickups;

	internal readonly int Index;

	internal readonly Guid Identity;

	internal ActorHandle Handle;

	internal HeroController Hero;

	internal PlayerData Data;

	internal HeroActions Actions;

	internal InputDevice Device = InputDevice.Null;

	internal InputDevice NativeController = InputDevice.Null;

	internal bool ControllerAttached;

	internal bool ControllerNeedsNeutral;

	internal HeroChargeEffects? Charge;

	internal HeroTalkAnimation? Talk;

	internal CollectableItemHeroReaction? Reaction;

	internal RandomAudioClipTable? TalkAudio;

	internal Vector2 ReactionOffset;

	internal int TalkOverride;

	internal int QueuedBlueHealth;

	internal bool OwnsActions;

	internal bool Requested;

	internal bool Ready;

	internal bool Initializing;

	internal bool Down;

	internal bool Suspended;

	internal bool ExcludedDeviceAdded;

	internal bool WaitingForExit;

	internal int CarriedKnockout = -1;

	internal bool InfestationFromPreviousRoom;

	internal bool ProfileLoaded;

	internal LocalProfiles.Record? DeferredProfile;

	internal bool AcceptingInput = true;

	internal bool ForceDreamRepress;

	internal bool PauseAllowed = true;

	internal string Error = "";

	internal string DeviceLabel = "";

	internal ActorHandle NailArtReleaseOwner;

	internal int NailArtReleaseFrame;

	internal (ActorHandle Actor, PlayerAction Action, BindingSource Binding, InputDevice Device, int Frame) NailArtHold;

	internal float[] Queue = new float[32];

	internal bool BoxInactive;

	internal UniqueList<ICancellable> Cancellables = new UniqueList<ICancellable>();

	internal ToolRuntime Tools = new ToolRuntime();

	internal readonly RescueHold Rescue = new RescueHold();

	internal readonly RecoveryClock Recovery = new RecoveryClock();

	internal OffscreenRecoveryClock OffscreenRecovery;

	internal (ActorHandle Actor, int Version) LocomotionControl;

	internal BounceGlobals Bounce = BounceGlobals.Empty;

	internal readonly HashSet<OwnedRoutine> Routines = new HashSet<OwnedRoutine>();

	internal readonly SuspendedFlag Simulation = new SuspendedFlag();

	internal readonly Dictionary<GameObject, GameObject> NailStrikes = new Dictionary<GameObject, GameObject>(ReferenceComparer<GameObject>.Instance);

	internal readonly Dictionary<UnityEngine.Object, UnityEngine.Object?> References = new Dictionary<UnityEngine.Object, UnityEngine.Object>(ReferenceComparer<UnityEngine.Object>.Instance);

	internal Vector3 SafePoint;

	internal bool HasSafePoint;

	internal float LastSafeCheck;

	internal float NextUnlockSync;

	internal int QueueFrame = -1;

	internal int ControlVersion;

	internal int SilkMaximum;

	internal int HealthMaximum;

	internal int HealthBase;

	internal static readonly Color[] Colors = new Color[8]
	{
		new Color(0.9f, 0.9f, 0.85f),
		new Color(0.35f, 0.73f, 1f),
		new Color(1f, 0.47f, 0.59f),
		new Color(0.49f, 0.9f, 0.58f),
		new Color(0.76f, 0.57f, 1f),
		new Color(1f, 0.8f, 0.35f),
		new Color(0.3f, 0.9f, 0.84f),
		new Color(1f, 0.62f, 0.36f)
	};

	internal bool ExitPending
	{
		get
		{
			if (Index != 0 && !Requested)
			{
				if (!OwnsActions && !ExcludedDeviceAdded)
				{
					return (object)Hero != null;
				}
				return true;
			}
			return false;
		}
	}

	internal bool Alive
	{
		get
		{
			if (Ready && !Down && (bool)Hero && !Hero.cState.dead)
			{
				return Data.health > 0;
			}
			return false;
		}
	}

	internal bool Connected
	{
		get
		{
			InputDevice inputDevice = ((Index != 0) ? Device : (Actions?.Device ?? InputDevice.Null));
			if (inputDevice != InputDevice.Null)
			{
				return inputDevice.IsAttached;
			}
			return true;
		}
	}

	internal void ClearNailArtInput()
	{
		NailArtHold = default;
		NailArtReleaseOwner = default;
	}

	internal PlayerSlot(int index, Guid identity)
	{
		Index = index;
		Identity = identity;
	}
}
