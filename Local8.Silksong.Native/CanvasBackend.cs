using System;
using InControl;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Local8.Silksong.Native;

internal sealed class CanvasBackend
{
	private static readonly Action<GenericMessageCanvas> NativeHide = FieldAccess.OpenMethod<Action<GenericMessageCanvas>>(typeof(GenericMessageCanvas), "Hide", Array.Empty<Type>());

	internal Func<bool> NavigationGet = () => (bool)EventSystem.current && EventSystem.current.sendNavigationEvents;

	internal Action<bool> NavigationSet = (bool value) =>
	{
		if ((bool)EventSystem.current)
		{
			EventSystem.current.sendNavigationEvents = value;
		}
	};

	internal Func<bool> MouseGet = () => (bool)UIManager.instance && (bool)UIManager.instance.inputModule && UIManager.instance.inputModule.allowMouseInput;

	internal Action<bool> MouseSet = (bool value) =>
	{
		if ((bool)UIManager.instance && (bool)UIManager.instance.inputModule)
		{
			UIManager.instance.inputModule.allowMouseInput = value;
		}
	};

	internal Func<object?> SelectionGet = () => (!EventSystem.current) ? null : EventSystem.current.currentSelectedGameObject;

	internal Action<object?> SelectionSet = (object? value) =>
	{
		if ((bool)EventSystem.current)
		{
			GameObject gameObject = value as GameObject;
			EventSystem.current.SetSelectedGameObject(gameObject ? gameObject : null);
		}
	};

	internal Func<HollowKnightInputModule?> ModuleGet = () => (!UIManager.instance) ? null : UIManager.instance.inputModule;

	internal Action<GenericMessageCanvas> Hide = (GenericMessageCanvas source) =>
	{
		if ((bool)source)
		{
			NativeHide(source);
		}
	};

	internal Action<HeroController, object> Remove = (HeroController hero, object token) =>
	{
		hero.RemoveInputBlocker(token);
	};

	internal Action<GenericMessageCanvas> Track = (GenericMessageCanvas source) =>
	{
		(source.GetComponent<CanvasMessageLifetime>() ?? source.gameObject.AddComponent<CanvasMessageLifetime>()).Source = source;
	};
}
