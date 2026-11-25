using System;
using System.Collections;
using System.Runtime.CompilerServices;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class CameraPositioning
{
	private sealed class State
	{
		internal readonly CameraModeOwnership Ownership = new CameraModeOwnership();

		internal long Revision;

		internal void Changed()
		{
			Revision++;
			Ownership.Changed();
		}
	}

	private sealed class Run : IEnumerator, IDisposable
	{
		internal readonly CameraPositioning Owner;

		internal readonly object Camera;

		internal readonly object Scene;

		internal readonly IEnumerator Native;

		internal readonly ActorHandle Primary;

		internal readonly PlayerData Data;

		internal readonly LocalSession? Active;

		internal readonly State State;

		internal readonly bool Flag;

		internal WorldRoutine World;

		internal object? Handle;

		internal CameraModeOwnership.Claim? Claim;

		internal long Revision;

		internal bool Releasing;

		internal bool Finished;

		public object? Current => Native.Current;

		internal Run(CameraPositioning owner, object camera, IEnumerator native, State state)
		{
			Owner = owner;
			Camera = camera;
			Native = native;
			State = state;
			Revision = state.Revision;
			Scene = owner.backend.Scene(camera);
			Primary = owner.s.Primary.Handle;
			Data = owner.s.Primary.Data;
			Active = LocalSession.Active;
			Flag = owner.backend.Positioning && owner.backend.Positioner == camera;
		}

		public bool MoveNext()
		{
			if (Owner.CanStep(this))
			{
				return Native.MoveNext();
			}
			return false;
		}

		public void Reset()
		{
			throw new NotSupportedException();
		}

		public void Dispose()
		{
			(Native as IDisposable)?.Dispose();
		}
	}

	internal sealed class InstantRequest
	{
		private CameraPositioning? owner;

		private readonly object camera;

		private readonly object scene;

		private readonly object? handle;

		private readonly bool clear;

		private readonly long serial;

		private readonly State state;

		private readonly CameraModeOwnership.Request request;

		private readonly ActorHandle primary;

		private readonly PlayerData data;

		private readonly LocalSession? active;

		internal InstantRequest(CameraPositioning owner, object camera, long serial)
		{
			this.owner = owner;
			this.camera = camera;
			this.serial = serial;
			scene = owner.backend.Scene(camera);
			clear = owner.backend.Positioning && owner.backend.Positioner == camera;
			handle = owner.backend.Handle(camera);
			state = owner.states.GetValue(camera, (object _) => new State());
			request = state.Ownership.Prepare(owner.backend.Mode(camera));
			primary = owner.s.Primary.Handle;
			data = owner.s.Primary.Data;
			active = LocalSession.Active;
		}

		internal void Finish(Exception? original)
		{
			CameraPositioning value = owner;
			if (value == null)
			{
				return;
			}
			owner = null;
			RoutineErrors routineErrors = default;
			if (original != null && Exact() && value.backend.Mode(camera) == 0)
			{
				CameraModeOwnership.Claim claim = state.Ownership.Capture(request, 0);
				if (claim != null)
				{
					try
					{
						if (state.Ownership.Release(claim, 0, out var previous) && Exact() && value.backend.MayRestore(camera, scene))
						{
							value.backend.SetMode(camera, value.backend.RestoreMode(camera, previous));
							value.backend.Restored();
						}
					}
					catch (Exception error)
					{
						routineErrors.Add(error);
					}
				}
			}
			try
			{
				if (Exact() && clear && value.backend.Current(camera, scene) && value.backend.Positioner == camera && value.backend.Positioning)
				{
					value.backend.Positioning = false;
				}
			}
			catch (Exception error2)
			{
				routineErrors.Add(error2);
			}
			try
			{
				if (Exact() && value.backend.Current(camera, scene) && value.backend.Handle(camera) == handle)
				{
					value.backend.ClearHandle(camera);
				}
			}
			catch (Exception error3)
			{
				routineErrors.Add(error3);
			}
			routineErrors.Throw("Instant camera positioning cleanup failed.");
			bool Exact()
			{
				if (value.current == null && value.requests == serial && LocalSession.Active == active && value.s.Primary.Handle == primary)
				{
					return value.s.Primary.Data == data;
				}
				return false;
			}
		}
	}

	private sealed class NativeBackend : CameraPositioningBackend
	{
		private readonly LocalSession s;

		private static readonly FieldAccess.StaticField<bool> PositioningFlag = FieldAccess.Static<bool>(typeof(CameraController), "<IsPositioningCamera>k__BackingField");

		private static readonly FieldAccess.StaticField<CameraController?> LastPositioner = FieldAccess.Static<CameraController>(typeof(CameraController), "lastPositioner");

		private static readonly FieldAccess.InstanceField<CameraController, Coroutine?> Coroutine = FieldAccess.Instance<CameraController, Coroutine>("positionToHeroCoroutine");

		private static readonly FieldAccess.InstanceField<CameraController, HeroController> CameraHero = FieldAccess.Instance<CameraController, HeroController>("hero_ctrl");

		internal override bool Positioning
		{
			get
			{
				return CameraController.IsPositioningCamera;
			}
			set
			{
				PositioningFlag.Set(value);
			}
		}

		internal override object? Positioner => LastPositioner.Get();

		internal NativeBackend(LocalSession s)
		{
			this.s = s;
		}

		internal override int Mode(object camera)
		{
			return (int)((CameraController)camera).mode;
		}

		internal override void SetMode(object camera, int mode)
		{
			((CameraController)camera).SetMode((CameraController.CameraMode)mode);
		}

		internal override object? Handle(object camera)
		{
			return Coroutine.Get((CameraController)camera);
		}

		internal override void ClearHandle(object camera)
		{
			Coroutine.Set((CameraController)camera, null);
		}

		internal override object Scene(object camera)
		{
			return s.Manager.sceneName ?? "";
		}

		internal override bool Current(object camera, object scene)
		{
			GameCameras silentInstance = GameCameras.SilentInstance;
			if (s.NativeStateCurrent && s.Profiles.CampaignSelected && (bool)silentInstance && silentInstance.cameraController == camera && (object)CameraHero.Get((CameraController)camera) == s.Primary.Hero && s.Primary.Hero.playerData == s.Primary.Data)
			{
				return object.Equals(scene, s.Manager.sceneName ?? "");
			}
			return false;
		}

		internal override bool MayRestore(object camera, object scene)
		{
			if (Current(camera, scene) && !s.Manager.IsInSceneTransition)
			{
				return !GameCameras.SilentInstance.IsInCinematic;
			}
			return false;
		}

		internal override int RestoreMode(object camera, int previous)
		{
			if (previous != 2 || (bool)((CameraController)camera).CurrentLockArea)
			{
				return previous;
			}
			return 1;
		}

		internal override void Restored()
		{
			s.Camera.Reset();
		}
	}

	private readonly LocalSession s;

	private readonly CameraPositioningBackend backend;

	private readonly ConditionalWeakTable<object, State> states = new ConditionalWeakTable<object, State>();

	private static readonly ConditionalWeakTable<IEnumerator, Run> natives = new ConditionalWeakTable<IEnumerator, Run>();

	private static readonly ConditionalWeakTable<IEnumerator, Run> worlds = new ConditionalWeakTable<IEnumerator, Run>();

	private Run? current;

	private long requests;

	internal string LastError = "";

	internal CameraPositioning(LocalSession s)
		: this(s, new NativeBackend(s))
	{
	}

	internal CameraPositioning(LocalSession s, CameraPositioningBackend backend)
	{
		this.s = s;
		this.backend = backend;
	}

	private bool Exact(Run run)
	{
		if (current == run && !run.Finished && LocalSession.Active == run.Active && s.Primary.Handle == run.Primary)
		{
			return s.Primary.Data == run.Data;
		}
		return false;
	}

	private bool CanStep(Run run)
	{
		if (Exact(run) && run.State.Revision == run.Revision)
		{
			return backend.Current(run.Camera, run.Scene);
		}
		return false;
	}

	internal WorldRoutine Wrap(object camera, IEnumerator native)
	{
		if (natives.TryGetValue(native, out Run _))
		{
			throw new InvalidOperationException("La recolocación de cámara ya se ha programado.");
		}
		State value2 = states.GetValue(camera, (object _) => new State());
		Run run = new Run(this, camera, native, value2);
		run.World = new WorldRoutine(s, run, keepHost: true, () =>
		{
			Release(run);
		})
		{
			Host = camera
		};
		natives.Add(native, run);
		worlds.Add(run.World, run);
		Run run2 = current;
		if (run2 != null)
		{
			TransferFreeze(run2, run);
		}
		requests++;
		current = run;
		try
		{
			run2?.World.Dispose();
		}
		catch (Exception original)
		{
			try
			{
				run.World.Dispose();
			}
			catch (Exception cleanup)
			{
				throw RoutineErrors.Join("Camera positioning replacement failed.", original, cleanup);
			}
			throw;
		}
		return run.World;
	}

	private void TransferFreeze(Run from, Run to)
	{
		if (from.Claim != null && from.Camera == to.Camera && from.State == to.State && from.State.Ownership.Controlled(backend.Mode(from.Camera)))
		{
			CameraModeOwnership.Request request = from.State.Ownership.Prepare(backend.Mode(from.Camera));
			from.State.Changed();
			to.Revision = from.State.Revision;
			to.Claim = from.State.Ownership.Capture(request, backend.Mode(from.Camera));
		}
	}

	internal void Observe(object camera)
	{
		if (states.TryGetValue(camera, out State value))
		{
			value.Changed();
		}
	}

	internal static void Bind(IEnumerator? routine, object? handle)
	{
		if (routine != null && worlds.TryGetValue(routine, out Run value) && value.Owner.Exact(value))
		{
			value.Handle = handle;
		}
	}

	internal static bool Mode(object camera, int mode, object iterator)
	{
		if (!(iterator is IEnumerator key) || !natives.TryGetValue(key, out Run value))
		{
			return false;
		}
		value.Owner.WriteMode(value, camera, mode);
		return true;
	}

	private void WriteMode(Run run, object camera, int mode)
	{
		if (run.Camera != camera || !CanStep(run))
		{
			return;
		}
		int previous;
		if (mode == 0)
		{
			CameraModeOwnership.Request request = run.State.Ownership.Prepare(backend.Mode(camera));
			try
			{
				backend.SetMode(camera, mode);
				return;
			}
			finally
			{
				run.Revision = run.State.Revision;
				if (backend.Mode(camera) == mode)
				{
					CameraModeOwnership.Claim claim = run.State.Ownership.Capture(request, mode);
					if (claim != null)
					{
						CameraModeOwnership.Claim claim2 = run.Claim;
						run.Claim = claim;
						if (claim2 != null)
						{
							run.State.Ownership.Release(claim2, mode, out previous);
						}
						if (!Exact(run))
						{
							Run run2 = current;
							if (run2 != null && run2.Revision == run.State.Revision)
							{
								TransferFreeze(run, run2);
							}
						}
					}
				}
			}
		}
		CameraModeOwnership.Claim claim3 = run.Claim;
		run.Claim = null;
		if (claim3 == null || !run.State.Ownership.Release(claim3, backend.Mode(camera), out previous) || !Exact(run) || !backend.MayRestore(camera, run.Scene))
		{
			return;
		}
		try
		{
			backend.SetMode(camera, mode);
		}
		finally
		{
			run.Revision = run.State.Revision;
		}
	}

	internal static bool Flag(bool value, object iterator)
	{
		if (!(iterator is IEnumerator key) || !natives.TryGetValue(key, out Run value2))
		{
			return false;
		}
		CameraPositioning owner = value2.Owner;
		if (owner.Exact(value2) && value2.Flag && owner.backend.Positioner == value2.Camera && owner.backend.Current(value2.Camera, value2.Scene))
		{
			owner.backend.Positioning = value;
		}
		return true;
	}

	internal static bool Handle(object camera, object? value, object iterator)
	{
		if (!(iterator is IEnumerator key) || !natives.TryGetValue(key, out Run value2))
		{
			return false;
		}
		CameraPositioning owner = value2.Owner;
		if (value == null && camera == value2.Camera && owner.Exact(value2) && owner.backend.Current(camera, value2.Scene) && owner.backend.Handle(camera) == value2.Handle)
		{
			owner.backend.ClearHandle(camera);
		}
		return true;
	}

	private void Release(Run run)
	{
		if (run.Releasing || run.Finished)
		{
			return;
		}
		run.Releasing = true;
		RoutineErrors routineErrors = default;
		try
		{
			CameraModeOwnership.Claim claim = run.Claim;
			run.Claim = null;
			if (claim != null)
			{
				try
				{
					if (run.State.Ownership.Release(claim, backend.Mode(run.Camera), out var previous) && Exact(run) && backend.MayRestore(run.Camera, run.Scene))
					{
						backend.SetMode(run.Camera, backend.RestoreMode(run.Camera, previous));
						run.Revision = run.State.Revision;
						backend.Restored();
					}
				}
				catch (Exception error)
				{
					routineErrors.Add(error);
				}
			}
			try
			{
				if (Exact(run) && run.Flag && backend.Current(run.Camera, run.Scene) && backend.Positioner == run.Camera && backend.Positioning)
				{
					backend.Positioning = false;
				}
			}
			catch (Exception error2)
			{
				routineErrors.Add(error2);
			}
			try
			{
				if (Exact(run) && backend.Current(run.Camera, run.Scene) && backend.Handle(run.Camera) == run.Handle)
				{
					backend.ClearHandle(run.Camera);
				}
			}
			catch (Exception error3)
			{
				routineErrors.Add(error3);
			}
		}
		finally
		{
			run.Finished = true;
			if (current == run)
			{
				current = null;
			}
		}
		Exception ex = routineErrors.Result("Camera positioning cleanup failed.");
		if (ex != null)
		{
			LastError = ex.ToString();
			s.Status = "No se pudo recuperar la cámara. Captura un informe desde F8.";
			routineErrors.Throw("Camera positioning cleanup failed.");
		}
	}

	internal InstantRequest Instant(object camera)
	{
		InstantRequest instantRequest = new InstantRequest(this, camera, ++requests);
		Run run = current;
		current = null;
		try
		{
			run?.World.Dispose();
		}
		catch (Exception original)
		{
			try
			{
				instantRequest.Finish(original);
			}
			catch (Exception cleanup)
			{
				throw RoutineErrors.Join("Instant camera replacement failed.", original, cleanup);
			}
			throw;
		}
		return instantRequest;
	}

	internal object Snapshot()
	{
		return new
		{
			active = (current != null),
			error = LastError
		};
	}
}
