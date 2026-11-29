using GlobalEnums;
using HutongGames.PlayMaker;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class GroupCamera
{
	private readonly LocalSession session;

	private readonly CameraFrameLease lease = new CameraFrameLease();

	private CameraController? controller;

	private Camera? camera;

	private tk2dCamera? tk;

	private bool orthographic;

	private bool initialized;

	private bool prepared;

	private Vector3 nativePosition;

	private Vector3 position;

	private readonly CameraFraming framing = new CameraFraming();

	private readonly CameraActor[] participants = new CameraActor[8];

	private readonly CameraEntryTracking entry;

	private readonly CameraBodyEnvelope[] envelopes = new CameraBodyEnvelope[8]
	{
		new CameraBodyEnvelope(),
		new CameraBodyEnvelope(),
		new CameraBodyEnvelope(),
		new CameraBodyEnvelope(),
		new CameraBodyEnvelope(),
		new CameraBodyEnvelope(),
		new CameraBodyEnvelope(),
		new CameraBodyEnvelope()
	};

	private float baseZoom;

	private float baseFov;

	private float normalHalf;

	private float half;

	private float lookOffset;

	private float lookVelocity;

	private float offscreenSince = -1f;

	private float offscreenLogged = -100f;

	private float planeDistance;

	private float settling;

	private int nativeInterruptions;

	private CameraFrameMode mode;

	internal GroupCamera(LocalSession s)
	{
		session = s;
		entry = new CameraEntryTracking(s);
	}

	private static bool Following(CameraController c)
	{
		CameraController.CameraMode cameraMode = c.mode;
		if ((uint)(cameraMode - 1) <= 1u)
		{
			return true;
		}
		return false;
	}

	private bool StableRoom()
	{
		if (session.Bound && (bool)session.Manager && (bool)session.Primary.Hero && session.Manager.HasFinishedEnteringScene && session.Manager.IsGameplayScene() && !session.Manager.IsInSceneTransition)
		{
			PartyDeath death = session.Death;
			if (death == null)
			{
				return true;
			}
			return !death.Active;
		}
		return false;
	}

	private bool Scripted(CameraController c)
	{
		if (!CameraController.IsPositioningCamera)
		{
			PartyTransports transports = session.Transports;
			if ((transports == null || !transports.Busy) && (session.Primary.Down || !session.Primary.Hero || session.Primary.Hero.cState == null || !session.Primary.Hero.cState.isInCutsceneMovement) && (!c.camTarget || c.camTarget.mode != CameraTarget.TargetMode.FREE))
			{
				if ((bool)GameCameras.SilentInstance)
				{
					return GameCameras.SilentInstance.IsInCinematic;
				}
				return false;
			}
		}
		return true;
	}

	internal static bool LocomotionTracking(HeroController hero, bool nativeSlide = false, bool nativeLocomotion = false, Fsm? harpoon = null)
	{
		if (!hero.controlReqlinquished)
		{
			return true;
		}
		HeroControllerStates cState = hero.cState;
		if (cState == null || cState.dead || cState.hazardDeath || cState.hazardRespawning || cState.transitioning || cState.isInCutsceneMovement)
		{
			return false;
		}
		if (harpoon != null && !harpoon.Finished && harpoon.ActiveStateName == "Ring Grabbing")
		{
			return true;
		}
		if (cState.swimming | nativeSlide | nativeLocomotion)
		{
			return !hero.IsBlocked(HeroLockStates.ControlLocked);
		}
		return false;
	}

	private int leavingScene = -1;

	// Once a room exit commits, hold the framing we had until the scene changes. Re-framing toward
	// the hidden (still-positioned) Hornets, or yielding to the native camera that follows P1's hidden
	// body, swung the view around just before the fade-out (same moment P1 used to flash).
	private bool Leaving()
	{
		int handle = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
		PartyTransitions? transitions = session.Transitions;
		if (transitions != null && initialized && (transitions.Starting || transitions.HoldingBodies))
		{
			if (leavingScene != handle)
			{
				leavingScene = handle;
				session.ReportFlow("camera", "room exit committed; holding the shared framing for the fade-out");
			}
			return true;
		}
		if (leavingScene == -1)
		{
			return false;
		}
		if (leavingScene == handle && initialized && (bool)session.Manager && session.Manager.IsInSceneTransition)
		{
			return true;
		}
		if (leavingScene == handle)
		{
			session.ReportFlow("camera", "room exit did not leave the room; shared framing resumed");
		}
		leavingScene = -1;
		return false;
	}

	private CameraFrameMode Decide(CameraController c)
	{
		if (Leaving())
		{
			return CameraFrameMode.Hold;
		}
		PlayerSlot primary = session.Primary;
		bool gameplay = session.GameplayAllowed && (primary.Down || LocomotionTracking(primary.Hero, session.Slides?.Tracking(primary) ?? false, NativeLocomotion.Tracking(session, primary), NativeLocomotion.ActiveHarpoon(session, primary)));
		return CameraFrameRules.Mode(session.Settings.GroupCamera.Value, session.Count, session.RoomReady, Following(c), Scripted(c), gameplay, Time.deltaTime, session.Compatibility.BlocksInput, initialized && StableRoom());
	}

	private CameraSample Sample()
	{
		return new CameraSample(controller.transform.position.x, controller.transform.position.y, controller.transform.position.z, tk ? tk.ZoomFactor : (orthographic ? camera.orthographicSize : camera.fieldOfView));
	}

	private void WriteLens(float value)
	{
		if ((bool)tk)
		{
			tk.ZoomFactor = value;
			tk.UpdateCameraMatrix();
		}
		else if ((bool)camera)
		{
			if (orthographic)
			{
				camera.orthographicSize = value;
			}
			else
			{
				camera.fieldOfView = value;
			}
		}
	}

	private void Withdraw(bool restorePosition)
	{
		if (!lease.Owned)
		{
			return;
		}
		if (!controller || !camera)
		{
			lease.Clear();
			return;
		}
		CameraRestore cameraRestore = lease.Withdraw(Sample(), restorePosition);
		if (cameraRestore.Position)
		{
			controller.transform.position = new Vector3((float)cameraRestore.Value.X, (float)cameraRestore.Value.Y, (float)cameraRestore.Value.Z);
		}
		if (cameraRestore.Lens)
		{
			WriteLens((float)cameraRestore.Value.Lens);
		}
	}

	private void ClearMotion()
	{
		initialized = false;
		settling = 0f;
		lookOffset = 0f;
		lookVelocity = 0f;
		framing.Reset();
		CameraBodyEnvelope[] array = envelopes;
		for (int i = 0; i < array.Length; i++)
		{
			array[i].Reset();
		}
	}

	internal void Prepare(CameraController c)
	{
		prepared = false;
		GameCameras silentInstance = GameCameras.SilentInstance;
		tk2dCamera tk2dCamera2 = (silentInstance ? silentInstance.tk2dCam : c.GetComponent<tk2dCamera>());
		if (controller != c || camera != c.cam || tk != tk2dCamera2 || ((bool)camera && orthographic != camera.orthographic))
		{
			Withdraw(restorePosition: false);
			ClearMotion();
			controller = c;
			camera = c.cam;
			tk = tk2dCamera2;
			orthographic = (bool)camera && camera.orthographic;
		}
		if (!camera)
		{
			return;
		}
		mode = Decide(c);
		if (mode == CameraFrameMode.Yield)
		{
			Withdraw(restorePosition: true);
			ClearMotion();
		}
		else if (mode != CameraFrameMode.Hold || !(Time.timeScale <= Mathf.Epsilon))
		{
			if (lease.Changed(Sample()))
			{
				nativeInterruptions++;
			}
			Withdraw(restorePosition: true);
			prepared = true;
		}
	}

	internal void Apply(CameraController c)
	{
		if (!prepared || controller != c || !camera)
		{
			return;
		}
		prepared = false;
		mode = Decide(c);
		if (mode == CameraFrameMode.Yield)
		{
			ClearMotion();
			return;
		}
		nativePosition = c.transform.position;
		CameraSample value = Sample();
		if (!value.Finite)
		{
			ClearMotion();
			return;
		}
		lease.Begin(value);
		baseZoom = (tk ? tk.ZoomFactor : 1f);
		baseFov = camera.fieldOfView;
		planeDistance = camera.WorldToViewportPoint(session.Primary.Hero.transform.position).z;
		Matrix4x4 projectionMatrix = camera.projectionMatrix;
		normalHalf = (float)CameraProjection.HalfFromMatrix(projectionMatrix.m11, planeDistance, orthographic);
		float num = (float)CameraProjection.Aspect(projectionMatrix.m00, projectionMatrix.m11);
		if (!PartyMath.Finite(normalHalf) || normalHalf < 0.1f || !PartyMath.Finite(num) || num < 0.1f)
		{
			ClearMotion();
			return;
		}
		if (mode == CameraFrameMode.Hold)
		{
			if (initialized)
			{
				Publish(c);
			}
			return;
		}
		int num2 = 0;
		bool flag = false;
		int lookDown = 0;
		int lookUp = 0;
		PlayerSlot[] slots = session.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			flag |= session.Rescue.IsGhost(playerSlot);
			if (!Framing(playerSlot))
			{
				envelopes[playerSlot.Index].Reset();
				continue;
			}
			Bounds b = Body(playerSlot);
			if (Finite(b))
			{
				HeroControllerStates look = playerSlot.Hero.cState;
				if (look.lookingDown || look.lookingDownRing)
				{
					lookDown++;
				}
				else if (look.lookingUp || look.lookingUpRing)
				{
					lookUp++;
				}
				Vector2 linearVelocity = playerSlot.Hero.Body.linearVelocity;
				participants[num2++] = new CameraActor(playerSlot.Handle, new CameraBox((double)b.min.x - 0.15, (double)b.max.x + 0.15, (double)b.min.y - 0.2, (double)b.max.y + 0.65), linearVelocity.x, linearVelocity.y);
			}
		}
		if (num2 == 0)
		{
			if (initialized)
			{
				Publish(c);
			}
			return;
		}
		CameraBox room = new CameraBox(0.5, (double)session.Manager.sceneWidth - 0.5, 0.25, (double)session.Manager.sceneHeight - 0.25);
		if (!room.Finite)
		{
			ClearMotion();
			return;
		}
		CameraLockBounds area = ((c.mode == CameraController.CameraMode.LOCKED) ? new CameraLockBounds(c.xLockMin, c.xLockMax, c.yLockMin, c.yLockMax) : default(CameraLockBounds));
		if (flag)
		{
			settling = 0.9f;
		}
		else
		{
			settling = Mathf.Max(0f, settling - Time.deltaTime);
		}
		Vector2 vector = (c.camTarget ? c.camTarget.GetCameraOffset() : Vector2.zero);
		// Comfort zone: margins scale with the view so players stay inside its middle ComfortZone share;
		// the old fixed MarginX/MarginY (2.8/2.1 units) only act as a minimum.
		float outside = 1f - Mathf.Clamp(session.Settings.ComfortZone.Value, 0.4f, 0.9f);
		float marginX = Mathf.Min(6f, Mathf.Max(session.Settings.MarginX.Value, outside * normalHalf * num));
		// Vertical gets proportionally more room: platforming players need to see above and below them.
		float marginY = Mathf.Min(5f, Mathf.Max(session.Settings.MarginY.Value, outside * 1.3f * normalHalf));
		CameraFramingSettings settings = new CameraFramingSettings(num, normalHalf, session.Settings.AutomaticZoom.Value ? session.Settings.MaxZoom.Value : 1f, marginX, marginY, session.Settings.CameraSmooth.Value, session.Settings.CameraStability.Value, vector.y, session.Settings.LeaderBias.Value);
		CameraPose cameraPose = framing.Step(participants, num2, new CameraPose(nativePosition.x, nativePosition.y, normalHalf), room, area, settings, Time.deltaTime, settling > 0f, entry.Get());
		if (framing.Ready && cameraPose.Finite)
		{
			WatchOffscreen(num2, cameraPose.Half, settings.Ratio * normalHalf);
			half = (float)cameraPose.Half;
			float lookTarget = LookTarget(c, lookDown, lookUp, num2, (float)cameraPose.Y, half, room);
			lookOffset = Mathf.SmoothDamp(lookOffset, lookTarget, ref lookVelocity, 0.15f, float.PositiveInfinity, Time.deltaTime);
			if (!PartyMath.Finite(lookOffset))
			{
				lookOffset = 0f;
				lookVelocity = 0f;
			}
			position = new Vector3((float)cameraPose.X, (float)cameraPose.Y + lookOffset, nativePosition.z);
			initialized = true;
			Publish(c);
		}
	}

	// Diagnostic: a framed player has been (partly) off screen for a while. Reports whether the camera
	// was already at its zoom cap (players simply too far apart) or should have zoomed but did not.
	private void WatchOffscreen(int framed, double poseHalf, double cap)
	{
		if (framing.Visible >= framed)
		{
			offscreenSince = -1f;
			return;
		}
		float now = Time.unscaledTime;
		if (offscreenSince < 0f)
		{
			offscreenSince = now;
		}
		else if (now - offscreenSince > 1.5f && now - offscreenLogged > 10f)
		{
			offscreenLogged = now;
			session.ReportFlow("camera", "framed player off screen for " + (now - offscreenSince).ToString("0.0") + " s; visible=" + framing.Visible + "/" + framed + " half=" + poseHalf.ToString("0.00") + " cap=" + cap.ToString("0.00") + ((poseHalf >= cap - 0.05) ? " (at zoom cap)" : " (NOT at cap: framing lagged)"));
		}
	}

	// Vanilla CameraController pans ~6 units while the hero holds up/down (cState.lookingUp/Down),
	// but the group framing overwrites the camera position, so that pan was lost. Re-apply it on
	// top of the group pose, limited so every framed player stays on screen and the view stays
	// inside the room / lock zone (respecting the zone's preventLookUp/Down like vanilla).
	private float LookTarget(CameraController c, int down, int up, int count, float y, float viewHalf, CameraBox room)
	{
		float distance = session.Settings.LookDistance.Value;
		if (distance <= 0f || (down > 0) == (up > 0) || !PartyMath.Finite(y) || !PartyMath.Finite(viewHalf) || viewHalf <= 0f)
		{
			return 0f;
		}
		double top = double.NegativeInfinity;
		double bottom = double.PositiveInfinity;
		for (int i = 0; i < count; i++)
		{
			top = System.Math.Max(top, participants[i].Box.MaxY);
			bottom = System.Math.Min(bottom, participants[i].Box.MinY);
		}
		const float margin = 0.6f;
		float target;
		if (down > 0)
		{
			target = -distance;
			target = Mathf.Max(target, (float)(top + margin) - (y + viewHalf));
			target = Mathf.Max(target, (float)room.MinY + viewHalf - y);
			if (c.mode == CameraController.CameraMode.LOCKED && c.CurrentLockArea && c.CurrentLockArea.preventLookDown)
			{
				c.CurrentLockArea.GetWorldBounds(out var _, out var _, out var _, out var _, out var lookYMin, out var _);
				target = Mathf.Max(target, Mathf.Min(lookYMin, y) - y);
			}
			return Mathf.Min(target, 0f);
		}
		target = distance;
		target = Mathf.Min(target, (float)(bottom - margin) - (y - viewHalf));
		target = Mathf.Min(target, (float)room.MaxY - viewHalf - y);
		if (c.mode == CameraController.CameraMode.LOCKED && c.CurrentLockArea && c.CurrentLockArea.preventLookUp)
		{
			c.CurrentLockArea.GetWorldBounds(out var _, out var _, out var _, out var _, out var _, out var lookYMax);
			target = Mathf.Min(target, Mathf.Max(lookYMax, y) - y);
		}
		return Mathf.Max(target, 0f);
	}

	internal void RoomUnavailable()
	{
		if (!StableRoom())
		{
			Reset();
		}
	}

	internal void NativePositioning(CameraController c)
	{
		if (!(controller != c))
		{
			prepared = false;
			Withdraw(restorePosition: true);
			ClearMotion();
		}
	}

	internal bool AllowNativeLockContact(PlayerSlot? owner, bool retired)
	{
		if (!retired)
		{
			if (owner != null)
			{
				if (owner.Index == 0)
				{
					return session.IsCurrent(owner);
				}
				return false;
			}
			return true;
		}
		return false;
	}

	private bool Framing(PlayerSlot p)
	{
		if (p.Requested && session.IsCurrent(p) && p.Error.Length == 0 && p.Alive && p.Connected && !p.Suspended && !p.WaitingForExit && !session.Rescue.IsGhost(p) && !p.Hero.cState.transitioning && !p.Hero.cState.hazardDeath)
		{
			return !p.Hero.cState.isInCutsceneMovement;
		}
		return false;
	}

	private Bounds Body(PlayerSlot p)
	{
		Vector3 vector = p.Hero.transform.position;
		CameraBodyEnvelope cameraBodyEnvelope = envelopes[p.Index];
		if (!cameraBodyEnvelope.Current(p.Handle))
		{
			Collider2D component = p.Hero.GetComponent<Collider2D>();
			Bounds b = (component ? component.bounds : default(Bounds));
			if (!Finite(b) && component is BoxCollider2D boxCollider2D)
			{
				b = BoxBounds(boxCollider2D.offset, boxCollider2D.size, boxCollider2D.transform.localToWorldMatrix);
			}
			if (!Finite(b))
			{
				b = new Bounds(vector + new Vector3(0f, -0.25f, 0f), new Vector3(0.72f, 2.15f, 1f));
			}
			if (!cameraBodyEnvelope.Capture(p.Handle, vector.x, vector.y, new CameraBox(b.min.x, b.max.x, b.min.y, b.max.y)))
			{
				return default;
			}
		}
		CameraBox cameraBox = cameraBodyEnvelope.At(vector.x, vector.y);
		if (!cameraBox.Finite)
		{
			return default;
		}
		Bounds result = default;
		result.SetMinMax(new Vector3((float)cameraBox.MinX, (float)cameraBox.MinY, vector.z), new Vector3((float)cameraBox.MaxX, (float)cameraBox.MaxY, vector.z));
		return result;
	}

	internal static Bounds BoxBounds(Vector2 offset, Vector2 size, Matrix4x4 transform)
	{
		if (!PartyMath.Finite(offset.x) || !PartyMath.Finite(offset.y) || !PartyMath.Finite(size.x) || !PartyMath.Finite(size.y) || size.x <= 0f || size.y <= 0f)
		{
			return default;
		}
		Vector3 center = transform.MultiplyPoint3x4(new Vector3(offset.x, offset.y, 0f));
		float num = Mathf.Abs(transform.m00) * size.x * 0.5f + Mathf.Abs(transform.m01) * size.y * 0.5f;
		float num2 = Mathf.Abs(transform.m10) * size.x * 0.5f + Mathf.Abs(transform.m11) * size.y * 0.5f;
		return new Bounds(center, new Vector3(num * 2f, num2 * 2f, 1f));
	}

	private static bool Finite(Bounds b)
	{
		if (PartyMath.Finite(b.min.x) && PartyMath.Finite(b.min.y) && PartyMath.Finite(b.max.x) && PartyMath.Finite(b.max.y) && b.size.x > 0f)
		{
			return b.size.y > 0f;
		}
		return false;
	}

	private void Publish(CameraController c)
	{
		if (!(half <= 0f) && PartyMath.Finite(half))
		{
			float num = (float)CameraProjection.Lens(tk, orthographic, baseZoom, baseFov, normalHalf, half, planeDistance);
			if (PartyMath.Finite(num) && !(num <= 0f))
			{
				lease.Publish(new CameraSample(position.x, position.y, position.z, num));
				WriteLens(num);
				c.transform.position = position;
			}
		}
	}

	internal bool TryView(out Vector2 min, out Vector2 max)
	{
		min = (max = default);
		if (!controller || !controller.cam || !session.RoomReady)
		{
			return false;
		}
		Camera cam = controller.cam;
		float z = cam.WorldToViewportPoint(session.Primary.Hero.transform.position).z;
		if (!PartyMath.Finite(z) || z <= 0f)
		{
			return false;
		}
		Vector3 vector = cam.ViewportToWorldPoint(new Vector3(0f, 0f, z));
		Vector3 vector2 = cam.ViewportToWorldPoint(new Vector3(1f, 1f, z));
		if (!PartyMath.Finite(vector.x) || !PartyMath.Finite(vector.y) || !PartyMath.Finite(vector2.x) || !PartyMath.Finite(vector2.y) || vector2.x - vector.x <= 1.2f || vector2.y - vector.y <= 1.2f)
		{
			return false;
		}
		min = new Vector2(vector.x + 0.6f, vector.y + 0.6f);
		max = new Vector2(vector2.x - 0.6f, vector2.y - 0.6f);
		return true;
	}

	internal void Reset()
	{
		prepared = false;
		Withdraw(restorePosition: false);
		ClearMotion();
		mode = CameraFrameMode.Yield;
	}

	internal void ForgetEntry()
	{
		entry.Reset();
	}

	internal string TraceState()
	{
		return "group=" + mode.ToString() + " nativeMode=" + (controller ? controller.mode.ToString() : "none") + " targetMode=" + (((bool)controller && (bool)controller.camTarget) ? controller.camTarget.mode.ToString() : "none") + " positioning=" + CameraController.IsPositioningCamera + " cinematic=" + ((bool)GameCameras.SilentInstance && GameCameras.SilentInstance.IsInCinematic) + " initialized=" + initialized + " owned=" + lease.Owned;
	}

	internal object Snapshot()
	{
		return new
		{
			state = mode.ToString(),
			initialized = initialized,
			owned = lease.Owned,
			halfHeight = half,
			nativeHalfHeight = normalHalf,
			focus = framing.Focus + 1,
			focusChanges = framing.FocusChanges,
			progressLeader = framing.ProgressLeader + 1,
			progressChanges = framing.ProgressChanges,
			entry = entry.Snapshot(),
			framedMask = framing.FramingMask,
			visiblePlayers = framing.Visible,
			nativeInterruptions = nativeInterruptions,
			rescueSettling = settling,
			stability = session.Settings.CameraStability.Value,
			aim = new
			{
				x = framing.AimX,
				y = framing.AimY
			},
			zoomTarget = framing.ZoomTarget,
			bodyEnvelope = "generation-bound physical shape, root position"
		};
	}
}
