using System;
using System.Reflection;
using GlobalEnums;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;

namespace Local8.Silksong.Native;

internal sealed class TravelMenuCancellation
{
	private static readonly FieldAccess.InstanceField<OpenFastTravelUI, FastTravelMap> FastMap = FieldAccess.Instance<OpenFastTravelUI, FastTravelMap>("spawnedMap");

	private static readonly FieldAccess.InstanceField<OpenTubeTravelMap, TubeTravelMap> TubeMap = FieldAccess.Instance<OpenTubeTravelMap, TubeTravelMap>("spawnedMap");

	private static readonly MethodInfo FastLocation = typeof(OpenFastTravelUI).GetMethod("OnLocationConfirmed", BindingFlags.Instance | BindingFlags.NonPublic);

	private static readonly MethodInfo TubeLocation = typeof(OpenTubeTravelMap).GetMethod("OnLocationConfirmed", BindingFlags.Instance | BindingFlags.NonPublic);

	private readonly Func<bool> current;

	private readonly Func<bool> destination;

	private readonly Action cancel;

	internal bool Current => current();

	internal bool HasDestination
	{
		get
		{
			if (Current)
			{
				return destination();
			}
			return false;
		}
	}

	private TravelMenuCancellation(Func<bool> current, Action cancel, Func<bool> destination)
	{
		this.current = current;
		this.cancel = cancel;
		this.destination = destination;
	}

	internal void Cancel()
	{
		if (!Current)
		{
			throw new InvalidOperationException("La acción de viaje cambió antes de cancelar su destino.");
		}
		cancel();
	}

	internal static TravelMenuCancellation? Capture<T>(FsmStateAction action, FastTravelMapBase<T> map, Action<T> callback)
	{
		if (callback.Target != action || callback.GetInvocationList().Length != 1)
		{
			return null;
		}
		FsmState state = action.State;
		Fsm fsm = action.Fsm;
		OpenFastTravelUI fast = action as OpenFastTravelUI;
		if (fast != null && typeof(T) == typeof(FastTravelLocations) && callback.Method.Equals(FastLocation))
		{
			FsmEnum result = fast.StoreLocation;
			FsmObject tune = fast.StoreDestinationTune;
			return new TravelMenuCancellation(() => fast.State == state && fast.Fsm == fsm && fast.StoreLocation == result && fast.StoreDestinationTune == tune && (object)FastMap.Get(fast) == map, () =>
			{
				callback(default);
			}, () => Convert.ToInt32(result.Value) != 0);
		}
		OpenTubeTravelMap tube = action as OpenTubeTravelMap;
		if (tube != null && typeof(T) == typeof(TubeTravelLocations) && callback.Method.Equals(TubeLocation))
		{
			FsmEnum result2 = tube.StoreLocation;
			return new TravelMenuCancellation(() => tube.State == state && tube.Fsm == fsm && tube.StoreLocation == result2 && (object)TubeMap.Get(tube) == map, () =>
			{
				callback(default);
			}, () => Convert.ToInt32(result2.Value) != 0);
		}
		return null;
	}
}
