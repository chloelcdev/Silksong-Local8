using System;
using System.Collections.Generic;
using System.Linq;
using GlobalEnums;
using HutongGames.PlayMaker;
using UnityEngine;
using UnityEngine.Events;

namespace Local8.Silksong.Native;

internal sealed class TransitionControlBackend
{
	internal Action<UnityEvent> InvokeEnter = (UnityEvent e) =>
	{
		e.Invoke();
	};

	internal Action<InteractableBase> Disable = FieldAccess.OpenMethod<Action<InteractableBase>>(typeof(InteractableBase), "DisableInteraction", Array.Empty<Type>());

	internal Action<InteractableBase> Enable = FieldAccess.OpenMethod<Action<InteractableBase>>(typeof(InteractableBase), "EnableInteraction", Array.Empty<Type>());

	internal Action<HeroController> Relinquish = (HeroController h) =>
	{
		h.RelinquishControl();
	};

	internal Action<HeroController> Ignore = (HeroController h) =>
	{
		h.IgnoreInput();
	};

	internal Func<HeroController, bool> Animated = (HeroController h) => h.HasAnimationControl;

	internal Action<HeroController> Stop = (HeroController h) =>
	{
		h.StopAnimationControl();
	};

	internal Action<HeroController, int> Start = (HeroController h, int v) =>
	{
		h.StartAnimationControl(v);
	};

	internal Func<HeroController, bool> Walking = (HeroController h) => h.ForceWalkingSound;

	internal Action<HeroController, bool> Walk = (HeroController h, bool v) =>
	{
		h.ForceWalkingSound = v;
	};

	internal Func<HeroController, bool> Locked = (HeroController h) => h.HeroLockState != HeroLockStates.None;

	internal Func<InteractableBase?> Blocker = () => InteractManager.BlockingInteractable;

	internal Action<InteractableBase?> SetBlocker = (InteractableBase? b) =>
	{
		InteractManager.BlockingInteractable = b;
	};

	internal Func<GameObject, bool, IEnumerable<Fsm>> Readers = (GameObject g, bool c) => (c ? g.GetComponentsInChildren<PlayMakerFSM>() : g.GetComponents<PlayMakerFSM>()).Select((PlayMakerFSM f) => f.Fsm);

	internal Action<GameObject, string, bool> Send = (GameObject g, string n, bool c) =>
	{
		FSMUtility.SendEventToGameObject(g, n, c);
	};

	internal Func<float> ReadinessDelta = () => (!Application.isFocused) ? 0f : Time.unscaledDeltaTime;

	internal Func<PlayMakerFSM, Fsm> FadeTarget = (PlayMakerFSM f) => f.Fsm;

	internal Func<PlayMakerFSM, bool> FadeAlive = (PlayMakerFSM f) => (bool)f && f.isActiveAndEnabled;

	internal Action<PlayMakerFSM, string> FadeEvent = (PlayMakerFSM f, string n) =>
	{
		f.SendEvent(n);
	};

	internal Func<GameManager, bool> Departing = (GameManager g) => g.IsInSceneTransition;

	internal Action<HeroController> Regain = (HeroController h) =>
	{
		h.RegainControl(allowInput: false);
	};

	internal Action<InteractableBase, bool> DeactivateSource = FieldAccess.OpenMethod<Action<InteractableBase, bool>>(typeof(InteractableBase), "Deactivate", new Type[1] { typeof(bool) });
}
