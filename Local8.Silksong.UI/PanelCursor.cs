using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Local8.Silksong.UI;

internal sealed class PanelCursor : IDisposable
{
	internal const string HookOwner = "io.github.raulsb-code.silksonglocal8.f8-cursor";

	private static PanelCursor? current;

	private readonly Harmony harmony = new Harmony("io.github.raulsb-code.silksonglocal8.f8-cursor");

	private readonly MethodInfo target;

	private readonly MethodInfo prefix;

	private bool captured;

	private bool installed;

	private MethodInfo? inputTarget;

	private bool previousVisible;

	private CursorLockMode previousLock;

	internal PanelCursor()
	{
		target = typeof(InputHandler).GetMethod("SetCursorEnabled", BindingFlags.DeclaredOnly | BindingFlags.Static | BindingFlags.NonPublic, null, new Type[1] { typeof(bool) }, null) ?? throw new MissingMethodException("InputHandler.SetCursorEnabled(bool)");
		if (target.ReturnType != typeof(void))
		{
			throw new MissingMethodException("Unexpected InputHandler cursor contract.");
		}
		prefix = typeof(PanelCursor).GetMethod("BeforeNativeCursor", BindingFlags.Static | BindingFlags.NonPublic);
	}

	internal void Open()
	{
		if (captured)
		{
			KeepAvailable();
			return;
		}
		if (current != null && current != this)
		{
			throw new InvalidOperationException("Another Local8 panel owns the cursor.");
		}
		if (installed || inputTarget != null)
		{
			Close();
		}
		previousVisible = Cursor.visible;
		previousLock = Cursor.lockState;
		captured = true;
		current = this;
		try
		{
			installed = true;
			harmony.Patch(target, new HarmonyMethod(prefix)
			{
				priority = 0
			});
			BaseInputModule baseInputModule = EventSystem.current?.currentInputModule;
			inputTarget = ((baseInputModule == null) ? null : baseInputModule.GetType().GetMethod("Process", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));
			if (inputTarget?.GetMethodBody() != null)
			{
				harmony.Patch(inputTarget, new HarmonyMethod(typeof(PanelCursor).GetMethod("BeforeNativeUI", BindingFlags.Static | BindingFlags.NonPublic)));
			}
			KeepAvailable();
		}
		catch (Exception ex)
		{
			try
			{
				Close();
			}
			catch (Exception ex2)
			{
				throw new AggregateException(ex, ex2);
			}
			throw;
		}
	}

	internal void KeepAvailable()
	{
		if (captured && Application.isFocused)
		{
			if (Cursor.lockState != CursorLockMode.None)
			{
				Cursor.lockState = CursorLockMode.None;
			}
			if (!Cursor.visible)
			{
				Cursor.visible = true;
			}
		}
	}

	private static bool BeforeNativeCursor()
	{
		PanelCursor panelCursor = current;
		if (panelCursor == null || !panelCursor.captured)
		{
			return true;
		}
		panelCursor.KeepAvailable();
		return false;
	}

	private static bool BeforeNativeUI()
	{
		if (current != null)
		{
			return !current.captured;
		}
		return true;
	}

	internal void Close()
	{
		bool flag = captured;
		captured = false;
		if (current == this)
		{
			current = null;
		}
		try
		{
			try
			{
				if (inputTarget != null)
				{
					harmony.Unpatch(inputTarget, HarmonyPatchType.Prefix, "io.github.raulsb-code.silksonglocal8.f8-cursor");
					inputTarget = null;
				}
			}
			finally
			{
				if (installed)
				{
					harmony.Unpatch(target, HarmonyPatchType.Prefix, "io.github.raulsb-code.silksonglocal8.f8-cursor");
					installed = false;
				}
			}
		}
		finally
		{
			if (flag)
			{
				try
				{
					Cursor.lockState = previousLock;
				}
				finally
				{
					Cursor.visible = previousVisible;
				}
			}
		}
	}

	public void Dispose()
	{
		Close();
	}
}
