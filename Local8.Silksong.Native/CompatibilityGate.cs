using System;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Bootstrap;

namespace Local8.Silksong.Native;

internal sealed class CompatibilityGate
{
	private readonly Func<bool>? editing;

	private readonly Func<bool>? configOpen;

	internal readonly string Status;

	internal bool BlocksInput
	{
		get
		{
			Func<bool>? func = editing;
			if (func == null || !func())
			{
				return configOpen?.Invoke() ?? false;
			}
			return true;
		}
	}

	private static Type? Contract()
	{
		if (!Chainloader.PluginInfos.TryGetValue("com.cometcake575.architect", out var value))
		{
			return null;
		}
		return value.Instance.GetType().Assembly.GetType("Architect.Editor.EditManager") ?? throw new NotSupportedException("Architect cambió su contrato de edición. Se requiere actualizar el adaptador Local8.");
	}

	internal CompatibilityGate()
		: this(Contract())
	{
	}

	internal CompatibilityGate(Type? type)
	{
		if (type == null)
		{
			Status = "Architect no está cargado.";
			return;
		}
		FieldInfo field = type.GetField("IsEditing", BindingFlags.Static | BindingFlags.Public);
		MethodInfo methodInfo = type.GetProperty("ConfigOpen", BindingFlags.Static | BindingFlags.Public)?.GetMethod;
		if (field?.FieldType != typeof(bool) || methodInfo?.ReturnType != typeof(bool) || !methodInfo.IsStatic || methodInfo.GetParameters().Length != 0)
		{
			throw new NotSupportedException("Architect cambió su contrato de edición. Se requiere actualizar el adaptador Local8.");
		}
		DynamicMethod dynamicMethod = new DynamicMethod("Local8_ArchitectEditing", typeof(bool), Type.EmptyTypes, typeof(CompatibilityGate), skipVisibility: true);
		ILGenerator iLGenerator = dynamicMethod.GetILGenerator();
		iLGenerator.Emit(OpCodes.Ldsfld, field);
		iLGenerator.Emit(OpCodes.Ret);
		editing = (Func<bool>)dynamicMethod.CreateDelegate(typeof(Func<bool>));
		configOpen = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), methodInfo);
		Status = "Architect detectado: controles extra bloqueados mientras editas. Compatibilidad jugable pendiente de verificar.";
	}
}
