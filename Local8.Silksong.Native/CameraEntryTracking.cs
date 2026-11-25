using System;
using Local8.Silksong.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Local8.Silksong.Native;

internal sealed class CameraEntryTracking
{
	private sealed class NativeBackend : CameraEntryBackend
	{
		private readonly LocalSession session;

		private static readonly Func<GameManager, string, Scene, bool, TransitionPoint?> FindGate = FieldAccess.OpenMethod<Func<GameManager, string, Scene, bool, TransitionPoint>>(typeof(GameManager), "FindTransitionPoint", new Type[3]
		{
			typeof(string),
			typeof(Scene),
			typeof(bool)
		});

		private static readonly FieldAccess.InstanceField<HeroController, TransitionPoint?> HeroGate = FieldAccess.Instance<HeroController, TransitionPoint>("<sceneEntryGate>k__BackingField");

		internal override int Scene => SceneManager.GetActiveScene().handle;

		internal NativeBackend(LocalSession session)
		{
			this.session = session;
		}

		internal override bool TryEntry(int scene, out CameraEntryPoint point)
		{
			point = default;
			Scene activeScene = SceneManager.GetActiveScene();
			PlayerSlot primary = session.Primary;
			if (!session.Bound || LocalSession.Active != session || !session.IsCurrent(primary) || !activeScene.IsValid() || activeScene.handle != scene || !primary.Hero || !session.Manager)
			{
				return false;
			}
			ActorPreparation actorPreparation = new ActorPreparation(session, primary);
			TransitionPoint transitionPoint = HeroGate.Get(primary.Hero);
			if (!transitionPoint || transitionPoint.gameObject.scene != activeScene)
			{
				string entryGateName = session.Manager.GetEntryGateName();
				if (string.IsNullOrEmpty(entryGateName))
				{
					return false;
				}
				using (session.Context.Enter(primary))
				{
					transitionPoint = FindGate(session.Manager, entryGateName, activeScene, arg4: false);
				}
			}
			if (!actorPreparation.Current || !transitionPoint || transitionPoint.gameObject.scene != activeScene)
			{
				return false;
			}
			Vector3 position = transitionPoint.transform.position;
			Vector2 entryOffset = transitionPoint.entryOffset;
			point = new CameraEntryPoint(scene, (double)position.x + (double)entryOffset.x, (double)position.y + (double)entryOffset.y);
			return point.Valid;
		}
	}

	private readonly CameraEntryBackend backend;

	private CameraEntryPoint entry;

	private int attemptedScene;

	private bool attempted;

	internal string Source { get; private set; } = "unresolved";

	internal CameraEntryTracking(LocalSession session, CameraEntryBackend? backend = null)
	{
		this.backend = backend ?? new NativeBackend(session);
	}

	internal CameraEntryPoint Get()
	{
		int scene = backend.Scene;
		if (entry.Valid && entry.Scene == scene)
		{
			return entry;
		}
		if (attempted && attemptedScene == scene)
		{
			return default;
		}
		entry = default;
		attempted = true;
		attemptedScene = scene;
		Source = "unresolved";
		bool flag = backend.TryEntry(scene, out var point);
		if (backend.Scene != scene)
		{
			attempted = false;
			return default;
		}
		if (flag && point.Valid && point.Scene == scene)
		{
			entry = point;
			Source = "native entrance";
		}
		return entry;
	}

	internal void Reset()
	{
		entry = default;
		attempted = false;
		attemptedScene = 0;
		Source = "unresolved";
	}

	internal object Snapshot()
	{
		return new
		{
			known = entry.Valid,
			scene = entry.Scene,
			x = entry.X,
			y = entry.Y,
			source = Source,
			attemptedScene = attemptedScene
		};
	}
}
