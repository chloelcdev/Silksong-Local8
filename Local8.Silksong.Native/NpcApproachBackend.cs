using System;
using GlobalEnums;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class NpcApproachBackend
{
	internal Func<UnityEngine.Object, bool> Alive = (UnityEngine.Object o) => o;

	internal Action<InteractableBase> Disable = FieldAccess.OpenMethod<Action<InteractableBase>>(typeof(InteractableBase), "DisableInteraction", Array.Empty<Type>());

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

	internal Action<HeroController, bool> Walk = (HeroController h, bool b) =>
	{
		h.ForceWalkingSound = b;
	};

	internal Func<HeroController, bool> Locked = (HeroController h) => h.HeroLockState != HeroLockStates.None;

	internal Action<HeroController> Regain = (HeroController h) =>
	{
		h.RegainControl(allowInput: false);
	};

	internal Func<InteractableBase?> Blocker = () => InteractManager.BlockingInteractable;

	internal Action<InteractableBase?> SetBlocker = (InteractableBase? b) =>
	{
		InteractManager.BlockingInteractable = b;
	};

	internal Action<InteractableBase> Show = FieldAccess.OpenMethod<Action<InteractableBase>>(typeof(InteractableBase), "ShowInteraction", Array.Empty<Type>());

	internal Action<NPCControlBase> Cancel = FieldAccess.OpenMethod<Action<NPCControlBase>>(typeof(NPCControlBase), "CancelHeroMove", Array.Empty<Type>());
}
