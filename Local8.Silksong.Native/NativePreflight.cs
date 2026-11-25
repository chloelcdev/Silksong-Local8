using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using TeamCherry.NestedFadeGroup;
using UnityEngine;

namespace Local8.Silksong.Native;

internal static class NativePreflight
{
	internal static string Phase { get; private set; } = "not started";

	internal static int PlannedHooks { get; private set; }

	internal static void Run()
	{
		RuntimeHelpers.RunClassConstructor(typeof(ParticleScaleLifecycle).TypeHandle);
		RuntimeHelpers.RunClassConstructor(typeof(DialogueCloseRoutines).TypeHandle);
		RuntimeHelpers.RunClassConstructor(typeof(SlideSurfaceRouting).TypeHandle);
		RuntimeHelpers.RunClassConstructor(typeof(PartyArenas).GetNestedType("NativeBackend", BindingFlags.NonPublic).TypeHandle);
		(string, Type)[] array = new (string, Type)[3]
		{
			("_instance", typeof(StatusVignette)),
			("vignettes", typeof(Animator[])),
			("frostVignetteFadeGroup", typeof(NestedFadeGroupBase))
		};
		for (int i = 0; i < array.Length; i++)
		{
			(string, Type) tuple = array[i];
			FieldInfo fieldInfo = FieldAccess.Field(typeof(StatusVignette), tuple.Item1);
			if (fieldInfo.FieldType != tuple.Item2 || fieldInfo.IsStatic != (tuple.Item1 == "_instance"))
			{
				throw new InvalidOperationException("StatusVignette changed " + tuple.Item1);
			}
		}
		Type[] array2 = new Type[26]
		{
			typeof(ToolRuntime),
			typeof(CrestVersions),
			typeof(NativeContext),
			typeof(PartyCancellables),
			typeof(NativeHooks),
			typeof(EnemyTargetScope),
			typeof(WorldContacts),
			typeof(SurfaceContacts),
			typeof(PlayerDataPartition),
			typeof(PartyLighting),
			typeof(PartyHaptics),
			typeof(PartyInteractions),
			typeof(PartyTransitions),
			typeof(RoomArrivalWorld),
			typeof(PartyInventory),
			typeof(PartyBenches),
			typeof(PartyMaggots),
			typeof(PartyAbyssWater),
			typeof(PartyAbyssWater).GetNestedType("NativeBackend", BindingFlags.NonPublic),
			typeof(PartyInteractionPrompts).GetNestedType("NativeBackend", BindingFlags.NonPublic),
			typeof(PartyProtection),
			typeof(NativeHudArt),
			typeof(PartyHarpoons).GetNestedType("NativeBackend", BindingFlags.NonPublic),
			typeof(PartyRecovery).GetNestedType("NativeBackend", BindingFlags.NonPublic),
			typeof(PartyTransports).GetNestedType("NativeBackend", BindingFlags.NonPublic),
			typeof(PartyDeliveries).GetNestedType("NativeBackend", BindingFlags.NonPublic)
		};
		foreach (Type type in array2)
		{
			Phase = type.FullName ?? type.Name;
			try
			{
				RuntimeHelpers.RunClassConstructor(type.TypeHandle);
			}
			catch (Exception ex)
			{
				throw new InvalidOperationException("Contrato nativo: " + Phase + " -> " + ex.GetBaseException().Message, ex);
			}
		}
		Phase = "Weaver scene metadata";
		string[] array3 = new string[3] { "heroTeleportObject", "preTeleportActivate", "chargeActivate" };
		foreach (string text in array3)
		{
			FieldInfo fieldInfo2 = FieldAccess.Field(typeof(WeaverLift), text);
			if (fieldInfo2.IsStatic || fieldInfo2.FieldType != typeof(GameObject))
			{
				throw new InvalidOperationException("WeaverLift changed " + text);
			}
		}
		FieldInfo fieldInfo3 = FieldAccess.Field(typeof(WeaverLift), "_isTeleportingLift");
		FieldInfo fieldInfo4 = FieldAccess.Field(typeof(WeaverLift), "teleportRoutine");
		if (!fieldInfo3.IsStatic || fieldInfo3.FieldType != typeof(WeaverLift) || fieldInfo4.IsStatic || fieldInfo4.FieldType != typeof(Coroutine))
		{
			throw new InvalidOperationException("WeaverLift changed its active transport fields.");
		}
		if (typeof(WeaverLift).GetMethod("ChargeUpStopped", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null)?.ReturnType != typeof(void))
		{
			throw new InvalidOperationException("WeaverLift changed its charge cleanup method.");
		}
		Phase = "Needolin metadata";
		Type region = typeof(HeroPerformanceRegion);
		InstanceField("isPerforming", typeof(bool));
		InstanceField("amplifyAudioSource", typeof(AudioSource));
		InstanceField("needolinAudioSource", typeof(AudioSource));
		array3 = new string[2] { "amplifyEffect", "amplifyEffectB" };
		for (int i = 0; i < array3.Length; i++)
		{
			InstanceField(array3[i], typeof(Animator));
		}
		array3 = new string[3] { "amplifyAudioFadeRoutine", "endAmplifyEffectRoutineA", "endAmplifyEffectRoutineB" };
		for (int i = 0; i < array3.Length; i++)
		{
			InstanceField(array3[i], typeof(Coroutine));
		}
		array3 = new string[2] { "StartedPerforming", "StoppedPerforming" };
		foreach (string text2 in array3)
		{
			FieldInfo fieldInfo5 = FieldAccess.Field(region, text2);
			if (!fieldInfo5.IsStatic || fieldInfo5.FieldType != typeof(Action))
			{
				throw new InvalidOperationException("HeroPerformanceRegion changed " + text2);
			}
		}
		FieldInfo fieldInfo6 = FieldAccess.Field(region, "_instance");
		if (!fieldInfo6.IsStatic || fieldInfo6.FieldType != region)
		{
			throw new InvalidOperationException("HeroPerformanceRegion changed its instance.");
		}
		Array values = Enum.GetValues(typeof(HeroPerformanceRegion.AffectedState));
		if (values.Length != 3 || Convert.ToInt32(values.GetValue(0)) != 0 || Convert.ToInt32(values.GetValue(1)) != 1 || Convert.ToInt32(values.GetValue(2)) != 2)
		{
			throw new InvalidOperationException("HeroPerformanceRegion changed its range states.");
		}
		Phase = "native hook signatures";
		PlannedHooks = NativeHooks.InspectTargets();
		Phase = "ready";
		void InstanceField(string name, Type expected)
		{
			FieldInfo fieldInfo7 = FieldAccess.Field(region, name);
			if (fieldInfo7.IsStatic || fieldInfo7.FieldType != expected)
			{
				throw new InvalidOperationException("HeroPerformanceRegion changed " + name);
			}
		}
	}
}
