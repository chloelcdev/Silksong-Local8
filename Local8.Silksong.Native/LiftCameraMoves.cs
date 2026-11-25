using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

internal sealed class LiftCameraMoves
{
	private sealed class Held
	{
		internal readonly object Camera;

		internal readonly CameraModeOwnership State;

		internal readonly CameraModeOwnership.Claim Claim;

		internal readonly bool NativePrevious;

		internal Held(object camera, CameraModeOwnership state, CameraModeOwnership.Claim claim, bool nativePrevious)
		{
			Camera = camera;
			State = state;
			Claim = claim;
			NativePrevious = nativePrevious;
		}
	}

	private sealed class Move : IDisposable
	{
		private readonly LiftCameraMoves owner;

		internal readonly object Host;

		internal readonly bool NativePrevious;

		internal WorldRoutine? Routine;

		internal Held? Held;

		internal object? AttemptedCamera;

		internal bool Disposed;

		internal Move(LiftCameraMoves owner, object host, bool nativePrevious)
		{
			this.owner = owner;
			Host = host;
			NativePrevious = nativePrevious;
		}

		public void Dispose()
		{
			owner.Release(this);
		}
	}

	private sealed class NativeBackend : LiftCameraBackend
	{
		private readonly LocalSession s;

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

		internal override void RestoreMode(object camera, int mode)
		{
			((CameraController)camera).SetMode((mode == 3) ? CameraController.CameraMode.PANNING : CameraController.CameraMode.PREVIOUS);
		}

		internal override bool MayRestore(object camera)
		{
			GameCameras silentInstance = GameCameras.SilentInstance;
			CameraController cameraController = camera as CameraController;
			if (s.NativeStateCurrent && (bool)cameraController && (bool)silentInstance && (object)silentInstance.cameraController == cameraController)
			{
				return !silentInstance.IsInCinematic;
			}
			return false;
		}

		internal override void Restored()
		{
			s.Camera.Reset();
		}
	}

	private readonly LocalSession s;

	private readonly LiftCameraBackend backend;

	private readonly Dictionary<object, Move> moves = new Dictionary<object, Move>(ReferenceComparer<object>.Instance);

	private readonly ConditionalWeakTable<object, CameraModeOwnership> cameras = new ConditionalWeakTable<object, CameraModeOwnership>();

	internal string LastError = "";

	internal LiftCameraMoves(LocalSession s)
		: this(s, new NativeBackend(s))
	{
	}

	internal LiftCameraMoves(LocalSession s, LiftCameraBackend backend)
	{
		this.s = s;
		this.backend = backend;
	}

	internal IEnumerator Wrap(object host, IEnumerator native)
	{
		Move move = new Move(this, host, nativePrevious: true);
		move.Routine = new WorldRoutine(s, native, keepHost: true, () =>
		{
			Release(move);
		})
		{
			Host = host
		};
		Replace(move);
		return move.Routine;
	}

	internal IDisposable BeginWeaver(object host)
	{
		Move move = new Move(this, host, nativePrevious: false);
		Replace(move);
		return move;
	}

	private void Replace(Move move)
	{
		moves.TryGetValue(move.Host, out Move value);
		moves[move.Host] = move;
		try
		{
			WorldRoutine worldRoutine = value?.Routine;
			if (worldRoutine != null)
			{
				worldRoutine.Dispose();
			}
			else
			{
				value?.Dispose();
			}
		}
		catch
		{
			WorldRoutine routine = move.Routine;
			if (routine != null)
			{
				routine.Dispose();
			}
			else
			{
				move.Dispose();
			}
			throw;
		}
	}

	internal void Observe(object camera)
	{
		if (cameras.TryGetValue(camera, out CameraModeOwnership value))
		{
			value.Changed();
		}
	}

	internal object Snapshot()
	{
		return new
		{
			active = moves.Count,
			error = LastError
		};
	}

	internal void SetMode(object host, object camera, int mode)
	{
		if (mode == 6 && moves.TryGetValue(host, out Move value))
		{
			Held held = value.Held;
			if (held != null && held.Camera == camera && held.State.Controlled(backend.Mode(camera)))
			{
				value.Held = null;
				Restore(held, refresh: false);
				return;
			}
		}
		if (mode != 3 || !moves.TryGetValue(host, out Move value2) || value2.Disposed)
		{
			backend.SetMode(camera, mode);
		}
		else
		{
			Acquire(value2, camera, mode);
		}
	}

	internal void WeaverMode(object host, object camera, int mode, bool entering)
	{
		if (!moves.TryGetValue(host, out Move value) || value.Disposed || value.NativePrevious)
		{
			WriteMode(camera, mode);
		}
		else if (entering)
		{
			value.AttemptedCamera = camera;
			Acquire(value, camera, mode);
		}
		else if (value.AttemptedCamera == camera)
		{
			Held held = value.Held;
			value.Held = null;
			if (held != null)
			{
				Restore(held, refresh: false);
			}
		}
		else
		{
			WriteMode(camera, mode);
		}
	}

	private void WriteMode(object camera, int mode)
	{
		using (s.Context.Enter(s.Primary))
		{
			backend.SetMode(camera, mode);
		}
	}

	private void Acquire(Move move, object camera, int mode)
	{
		CameraModeOwnership value = cameras.GetValue(camera, (object _) => new CameraModeOwnership());
		CameraModeOwnership.Request request = value.Prepare(backend.Mode(camera));
		try
		{
			WriteMode(camera, mode);
		}
		finally
		{
			if (backend.Mode(camera) == mode)
			{
				CameraModeOwnership.Claim claim = value.Capture(request, mode);
				if (claim != null)
				{
					Held held = new Held(camera, value, claim, move.NativePrevious);
					Held held2 = move.Held;
					move.Held = held;
					if (held2 != null)
					{
						Restore(held2);
					}
					if (move.Disposed)
					{
						move.Held = null;
						Restore(held);
					}
				}
			}
		}
	}

	private void Release(Move move)
	{
		if (!move.Disposed)
		{
			move.Disposed = true;
			if (moves.TryGetValue(move.Host, out Move value) && value == move)
			{
				moves.Remove(move.Host);
			}
			Held held = move.Held;
			move.Held = null;
			if (held != null)
			{
				Restore(held);
			}
		}
	}

	private void Restore(Held held, bool refresh = true)
	{
		try
		{
			if (!held.State.Release(held.Claim, backend.Mode(held.Camera), out var previous) || !backend.MayRestore(held.Camera) || previous == backend.Mode(held.Camera))
			{
				return;
			}
			using (s.Context.Enter(s.Primary))
			{
				if (held.NativePrevious)
				{
					backend.RestoreMode(held.Camera, previous);
				}
				else
				{
					backend.SetMode(held.Camera, previous);
				}
				if (refresh)
				{
					backend.Restored();
				}
			}
		}
		catch (Exception ex)
		{
			LastError = ex.ToString();
			s.Status = "La cámara del ascensor no pudo recuperarse. Captura un informe desde F8.";
			s.Trace?.Record("lift-camera", ex.GetBaseException().Message);
		}
	}
}
