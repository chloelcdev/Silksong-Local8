using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using GlobalEnums;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartyArenas
{
	private sealed class Contact
	{
		internal readonly LocalSession Session;

		internal readonly object Host;

		internal readonly object Collider;

		internal readonly PlayerSlot Player;

		internal readonly ActorPreparation Identity;

		internal readonly Contact? Previous;

		internal readonly int Thread = System.Threading.Thread.CurrentThread.ManagedThreadId;

		internal bool Ended;

		internal Contact(LocalSession s, object host, PlayerSlot p, object collider, Contact? previous)
		{
			Session = s;
			Host = host;
			Player = p;
			Collider = collider;
			Identity = new ActorPreparation(s, p);
			Previous = previous;
		}
	}

	internal readonly struct ContactLease : IDisposable
	{
		private readonly Contact? value;

		private ContactLease(Contact value)
		{
			this.value = value;
		}

		public void Dispose()
		{
			if (value == null)
			{
				return;
			}
			if (value.Thread != Thread.CurrentThread.ManagedThreadId)
			{
				throw new InvalidOperationException("Battle contact scope is main-thread only.");
			}
			if (!value.Ended)
			{
				if (contact != value)
				{
					throw new InvalidOperationException("Battle contacts must close in reverse order.");
				}
				value.Ended = true;
				contact = value.Previous;
			}
		}

		internal static ContactLease Enter(LocalSession s, object host, PlayerSlot p, object collider)
		{
			return new ContactLease(contact = new Contact(s, host, p, collider, contact));
		}
	}

	private sealed class LockedArena
	{
		internal readonly object Scene;

		internal readonly ActorHandle Primary;

		internal float Retry;

		internal int GeometryRetry;

		internal object? NativeVolume;

		internal object? CameraVolume;

		internal LockedArena(object scene, ActorHandle primary)
		{
			Scene = scene;
			Primary = primary;
		}
	}

	private sealed class Member
	{
		internal readonly PlayerSlot Player;

		internal readonly ActorPreparation Identity;

		internal Member(LocalSession s, PlayerSlot p)
		{
			Player = p;
			Identity = new ActorPreparation(s, p);
		}
	}

	private sealed class Run : IEnumerator, IDisposable
	{
		private readonly PartyArenas owner;

		internal readonly object Host;

		private readonly IEnumerator native;

		private readonly object scene;

		private readonly ActorHandle primary;

		private readonly PlayerData data;

		private readonly LocalSession? active;

		private readonly Member? source;

		private readonly Member[] members;

		private bool first = true;

		private float waited;

		private const float MaxEntryWait = 1.25f;

		internal WorldRoutine? World;

		private bool Valid
		{
			get
			{
				WorldRoutine? world = World;
				if ((world == null || !world.IsDisposed) && LocalSession.Active == active && owner.s.Primary.Handle == primary && owner.s.Primary.Data == data)
				{
					return owner.backend.Current(Host, scene);
				}
				return false;
			}
		}

		public object? Current
		{
			get
			{
				if (!first)
				{
					return native.Current;
				}
				return null;
			}
		}

		internal Run(PartyArenas owner, object host, IEnumerator native, PlayerSlot? source)
		{
			this.owner = owner;
			Host = host;
			this.native = native;
			scene = owner.backend.Scene;
			primary = owner.s.Primary.Handle;
			data = owner.s.Primary.Data;
			active = LocalSession.Active;
			this.source = ((source == null) ? null : new Member(owner.s, source));
			List<Member> list = new List<Member>(8);
			if (this.source != null)
			{
				list.Add(this.source);
			}
			PlayerSlot[] slots = owner.s.Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				if (playerSlot != source && owner.CanInitiate(playerSlot))
				{
					list.Add(new Member(owner.s, playerSlot));
				}
			}
			members = list.ToArray();
		}

		public bool MoveNext()
		{
			if (!Valid)
			{
				return false;
			}
			if (first)
			{
				try
				{
					if (owner.Gather(Host, source, members, () => Valid))
					{
						float retryStep = owner.backend.RetryStep;
						if (retryStep > 0f && PartyMath.Finite(retryStep) && waited < 1.25f)
						{
							waited += Mathf.Clamp(retryStep, 0.01f, 0.1f);
							return Valid;
						}
					}
					if (Valid && waited > 0f)
					{
						owner.s.ReportFlow("arena", "before gates waited=" + waited.ToString("0.00") + "s missing=" + owner.LastSkipped + " " + owner.LastError);
					}
				}
				catch (Exception ex)
				{
					owner.LastError = ex.ToString();
					owner.s.Status = "No se pudo reunir a todo el grupo antes del combate. Captura un informe desde F8.";
				}
				first = false;
			}
			if (!Valid)
			{
				return false;
			}
			bool result = native.MoveNext();
			if (Valid && owner.backend.Fighting(Host))
			{
				owner.ObserveLock(Host);
			}
			return result;
		}

		public void Reset()
		{
			throw new NotSupportedException();
		}

		public void Dispose()
		{
			(native as IDisposable)?.Dispose();
		}
	}

	private sealed class NativeBackend : ArenaBackend
	{
		private abstract class Volume
		{
			internal abstract bool Current();

			internal abstract bool Contains(Vector3 root, PlayerSlot actor);
		}

		private sealed class BoxVolume : Volume
		{
			private readonly BattleScene host;

			private readonly BoxCollider2D collider;

			private readonly Matrix4x4 inverse;

			private readonly Vector2 center;

			private readonly Vector2 size;

			private readonly LocalSession session;

			private readonly bool camera;

			internal BoxVolume(BattleScene host, BoxCollider2D collider, Matrix4x4 inverse, Vector2 center, Vector2 size, LocalSession session, bool camera = false)
			{
				this.host = host;
				this.collider = collider;
				this.inverse = inverse;
				this.center = center;
				this.size = size;
				this.session = session;
				this.camera = camera;
			}

			internal override bool Current()
			{
				bool num;
				if (!camera)
				{
					num = OnlyVolume(host, collider);
				}
				else
				{
					if (!host || !collider || !collider.isActiveAndEnabled)
					{
						goto IL_00a7;
					}
					num = collider.isTrigger;
				}
				if (num && collider.size.Equals(size) && collider.offset.Equals(center))
				{
					return collider.transform.worldToLocalMatrix.Equals(inverse);
				}
				goto IL_00a7;
				IL_00a7:
				return false;
			}

			internal override bool Contains(Vector3 root, PlayerSlot actor)
			{
				if (!Current())
				{
					return false;
				}
				session.Landing.Shape(actor, out var shape, out var offset);
				return ContainsBody(inverse, center, size, root, shape, offset);
			}
		}

		private sealed class PolygonVolume : Volume
		{
			private readonly BattleScene host;

			private readonly PolygonCollider2D collider;

			private readonly LocalSession session;

			private readonly Matrix4x4 world;

			private readonly Vector2 offset;

			private readonly Vector2[][] paths;

			private readonly ArenaPolygon geometry;

			private readonly List<Vector2> scratch;

			private readonly Func<Vector2, bool> filled;

			private readonly int total;

			private PolygonVolume(BattleScene host, PolygonCollider2D collider, LocalSession session, Matrix4x4 world, Vector2 offset, Vector2[][] paths, ArenaPolygon geometry, int capacity, int total)
			{
				this.host = host;
				this.collider = collider;
				this.session = session;
				this.world = world;
				this.offset = offset;
				this.paths = paths;
				this.geometry = geometry;
				this.total = total;
				scratch = new List<Vector2>(capacity);
				filled = collider.OverlapPoint;
			}

			internal static PolygonVolume? Capture(BattleScene host, PolygonCollider2D collider, LocalSession session)
			{
				int pathCount = collider.pathCount;
				int totalPointCount = collider.GetTotalPointCount();
				if (pathCount < 1 || pathCount > 32 || totalPointCount < 3 || totalPointCount > 1024)
				{
					return null;
				}
				Vector2[][] array = new Vector2[pathCount][];
				int num = 0;
				for (int i = 0; i < pathCount; i++)
				{
					array[i] = collider.GetPath(i);
					num = Math.Max(num, array[i].Length);
				}
				Matrix4x4 localToWorldMatrix = collider.transform.localToWorldMatrix;
				Vector2 vector = collider.offset;
				ArenaPolygon arenaPolygon = ArenaPolygon.Create(localToWorldMatrix, vector, array);
				PolygonVolume polygonVolume = ((arenaPolygon == null) ? null : new PolygonVolume(host, collider, session, localToWorldMatrix, vector, array, arenaPolygon, num, totalPointCount));
				if (polygonVolume == null || !polygonVolume.Current())
				{
					return null;
				}
				return polygonVolume;
			}

			internal override bool Current()
			{
				if (!OnlyVolume(host, collider) || collider.pathCount != paths.Length || collider.GetTotalPointCount() != total || !collider.offset.Equals(offset) || !collider.transform.localToWorldMatrix.Equals(world))
				{
					return false;
				}
				for (int i = 0; i < paths.Length; i++)
				{
					scratch.Clear();
					if (collider.GetPath(i, scratch) != paths[i].Length)
					{
						return false;
					}
					for (int j = 0; j < scratch.Count; j++)
					{
						if (!scratch[j].Equals(paths[i][j]))
						{
							return false;
						}
					}
				}
				return true;
			}

			internal override bool Contains(Vector3 root, PlayerSlot actor)
			{
				if (!Current())
				{
					return false;
				}
				session.Landing.Shape(actor, out var size, out var vector);
				if (geometry.Contains(root, size, vector, filled))
				{
					return Current();
				}
				return false;
			}
		}

		private readonly LocalSession s;

		private static readonly FieldAccess.InstanceField<BattleScene, BoxCollider2D?> Box = FieldAccess.Instance<BattleScene, BoxCollider2D>("boxCollider2D");

		private static readonly FieldAccess.InstanceField<BattleScene, PolygonCollider2D?> Polygon = FieldAccess.Instance<BattleScene, PolygonCollider2D>("polygonCollider2D");

		private static readonly FieldAccess.InstanceField<BattleScene, GameObject?> CameraLocks = FieldAccess.Instance<BattleScene, GameObject>("camLocks");

		private static readonly FieldAccess.InstanceField<BattleScene, bool> Began = FieldAccess.Instance<BattleScene, bool>("started");

		private static readonly FieldAccess.InstanceField<BattleScene, bool> Completed = FieldAccess.Instance<BattleScene, bool>("completed");

		internal override object Scene => s.Manager.sceneName ?? "";

		internal override float RetryStep => Time.unscaledDeltaTime;

		internal override bool Blocked
		{
			get
			{
				if (s.RoomReady && !s.PanelOpen && !s.Inventory.Active && !s.Manager.isPaused && !s.Manager.IsInSceneTransition)
				{
					if ((bool)GameCameras.SilentInstance)
					{
						return GameCameras.SilentInstance.IsInCinematic;
					}
					return false;
				}
				return true;
			}
		}

		internal NativeBackend(LocalSession s)
		{
			this.s = s;
		}

		internal override bool Current(object host, object scene)
		{
			if (host is BattleScene battleScene && (bool)battleScene && battleScene.isActiveAndEnabled && s.NativeStateCurrent && !s.Manager.IsInSceneTransition)
			{
				return object.Equals(scene, s.Manager.sceneName ?? "");
			}
			return false;
		}

		internal override bool Started(object host)
		{
			if (!Began.Get((BattleScene)host))
			{
				return Completed.Get((BattleScene)host);
			}
			return true;
		}

		internal override bool RegionCurrent(object region)
		{
			return ((Volume)region).Current();
		}

		internal override bool Fighting(object host)
		{
			if (Began.Get((BattleScene)host))
			{
				return !Finished(host);
			}
			return false;
		}

		internal override bool Finished(object host)
		{
			return Completed.Get((BattleScene)host);
		}

		internal override float Distance(PlayerSlot actor, PlayerSlot anchor)
		{
			return (actor.Hero.transform.position - anchor.Hero.transform.position).sqrMagnitude;
		}

		internal override object? CameraRegion(object host)
		{
			BattleScene battleScene = (BattleScene)host;
			GameObject gameObject = CameraLocks.Get(battleScene);
			if (!gameObject || !gameObject.activeInHierarchy)
			{
				return null;
			}
			BoxCollider2D boxCollider2D = null;
			CameraLockArea[] componentsInChildren = gameObject.GetComponentsInChildren<CameraLockArea>();
			foreach (CameraLockArea cameraLockArea in componentsInChildren)
			{
				if ((bool)cameraLockArea && cameraLockArea.isActiveAndEnabled)
				{
					BoxCollider2D component = cameraLockArea.GetComponent<BoxCollider2D>();
					if (!component || !component.isActiveAndEnabled || !component.isTrigger || component.compositeOperation != Collider2D.CompositeOperation.None || (bool)boxCollider2D)
					{
						return null;
					}
					boxCollider2D = component;
				}
			}
			if (!boxCollider2D)
			{
				return null;
			}
			Bounds bounds = boxCollider2D.bounds;
			if (bounds.size.x < 4f || bounds.size.y < 3f)
			{
				return null;
			}
			return new BoxVolume(battleScene, boxCollider2D, boxCollider2D.transform.worldToLocalMatrix, boxCollider2D.offset, boxCollider2D.size, s, camera: true);
		}

		internal override object? Region(object host)
		{
			BattleScene battleScene = (BattleScene)host;
			BoxCollider2D boxCollider2D = Box.Get(battleScene);
			PolygonCollider2D polygonCollider2D = Polygon.Get(battleScene);
			if ((bool)polygonCollider2D && OnlyVolume(battleScene, polygonCollider2D))
			{
				return PolygonVolume.Capture(battleScene, polygonCollider2D, s);
			}
			if (!boxCollider2D || !OnlyVolume(battleScene, boxCollider2D))
			{
				return null;
			}
			Vector2 size = boxCollider2D.size;
			Vector2 offset = boxCollider2D.offset;
			if (!PartyMath.Finite(size.x) || !PartyMath.Finite(size.y) || size.x <= 0f || size.y <= 0f || !PartyMath.Finite(offset.x) || !PartyMath.Finite(offset.y))
			{
				return null;
			}
			return new BoxVolume(battleScene, boxCollider2D, boxCollider2D.transform.worldToLocalMatrix, offset, size, s);
		}

		private static bool OnlyVolume(BattleScene host, Collider2D selected)
		{
			if (!host || !selected || !selected.isActiveAndEnabled || !selected.isTrigger || selected.compositeOperation != Collider2D.CompositeOperation.None)
			{
				return false;
			}
			BoxCollider2D boxCollider2D = Box.Get(host);
			PolygonCollider2D polygonCollider2D = Polygon.Get(host);
			if ((object)selected != boxCollider2D || ((bool)polygonCollider2D && polygonCollider2D.enabled))
			{
				if ((object)selected == polygonCollider2D)
				{
					if ((bool)boxCollider2D)
					{
						return !boxCollider2D.enabled;
					}
					return true;
				}
				return false;
			}
			return true;
		}

		internal override bool Available(PlayerSlot p)
		{
			HeroController hero = p.Hero;
			if (!hero)
			{
				return false;
			}
			HeroControllerStates cState = hero.cState;
			if (hero.Body.simulated && !cState.dead && !cState.hazardDeath && !cState.hazardRespawning && !cState.transitioning && !cState.isInCutsceneMovement && !cState.isBinding && !cState.recoiling && !hero.controlReqlinquished && !hero.IsBlocked(HeroLockStates.ControlLocked) && !hero.IsBlocked(HeroLockStates.GravityLocked) && !p.Data.atBench && !p.Data.isInventoryOpen && !s.Rescue.IsGhost(p))
			{
				PartyTransports transports = s.Transports;
				if (transports == null)
				{
					return true;
				}
				return !transports.Has(p);
			}
			return false;
		}

		internal override bool Grounded(PlayerSlot p)
		{
			return p.Hero.cState.onGround;
		}

		internal override bool Inside(object region, PlayerSlot p)
		{
			return ((Volume)region).Contains(p.Hero.transform.position, p);
		}

		internal override bool Landing(object region, PlayerSlot anchor, PlayerSlot actor, out Vector3 point)
		{
			return s.Landing.InArea(anchor, actor, (Vector3 p) => ((Volume)region).Contains(p, actor), out point);
		}

		internal override void Move(object region, PlayerSlot p, Vector3 point, Func<bool> allowed)
		{
			ActorPreparation actorPreparation = new ActorPreparation(s, p);
			actorPreparation.Require();
			if (!allowed() || Blocked || !Available(p))
			{
				throw new InvalidOperationException("El compañero ya no está libre para entrar en la batalla.");
			}
			s.Platforms.Detach(p);
			actorPreparation.Require();
			if (!allowed())
			{
				throw new InvalidOperationException("La entrada del grupo se interrumpió al separar la plataforma.");
			}
			actorPreparation.CancelActions(preserveDamage: true);
			if (!allowed() || Blocked || !Available(p) || !((Volume)region).Contains(point, p) || !s.Landing.Supported(point, p, shareFloor: true))
			{
				throw new InvalidOperationException("La llegada a la batalla dejó de ser segura.");
			}
			actorPreparation.Require();
			HeroController hero = p.Hero;
			Vector3 position = hero.transform.position;
			Vector3 safePoint = p.SafePoint;
			bool hasSafePoint = p.HasSafePoint;
			string sceneName = s.Manager.sceneName;
			try
			{
				hero.transform.position = point;
				hero.ResetVelocity();
				actorPreparation.Require();
				p.Actions.ClearInputState();
				Array.Clear(p.Queue, 0, p.Queue.Length);
				p.ForceDreamRepress = true;
				p.SafePoint = point;
				p.HasSafePoint = true;
				s.Rescue.PresentReveal(p);
			}
			catch
			{
				if (actorPreparation.Current && LocalSession.Active == s && s.NativeStateCurrent && sceneName == s.Manager.sceneName && hero.transform.position == point)
				{
					hero.transform.position = position;
					p.SafePoint = safePoint;
					p.HasSafePoint = hasSafePoint;
				}
				throw;
			}
		}

		internal override void Finish()
		{
			Physics2D.SyncTransforms();
		}
	}

	[ThreadStatic]
	private static Contact? contact;

	private readonly LocalSession s;

	private readonly ArenaBackend backend;

	private readonly Dictionary<object, Run> starts = new Dictionary<object, Run>(ReferenceComparer<object>.Instance);

	private readonly Dictionary<object, LockedArena> locked = new Dictionary<object, LockedArena>(ReferenceComparer<object>.Instance);

	private readonly List<KeyValuePair<object, LockedArena>> sweep = new List<KeyValuePair<object, LockedArena>>();

	private bool gathering;

	internal string LastError = "";

	internal int LastMoved;

	internal int LastSkipped;

	internal static ContactLease EnterContact(LocalSession s, object host, PlayerSlot p, object collider)
	{
		return ContactLease.Enter(s, host, p, collider);
	}

	internal static PlayerSlot? Source(LocalSession s, object host)
	{
		Contact contact = PartyArenas.contact;
		if (contact == null || contact.Ended || LocalSession.Active != s || contact.Session != s || contact.Host != host || ContactOrigin.Current != contact.Collider || s.Context.Current != contact.Player || s.Context.IsTargetSelection || !contact.Identity.Current)
		{
			return null;
		}
		return contact.Player;
	}

	internal PartyArenas(LocalSession s)
		: this(s, new NativeBackend(s))
	{
	}

	internal PartyArenas(LocalSession s, ArenaBackend backend)
	{
		this.s = s;
		this.backend = backend;
	}

	internal bool CanInitiate(PlayerSlot p)
	{
		if (s.IsCurrent(p) && p.Requested && p.Ready && !p.Down && !p.Suspended && p.Connected && !p.WaitingForExit && p.Error.Length == 0)
		{
			return p.Data.health > 0;
		}
		return false;
	}

	private bool GroupPresent()
	{
		int num = 0;
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot.Requested && playerSlot.Ready && s.IsCurrent(playerSlot) && ++num >= 2)
			{
				return true;
			}
		}
		return false;
	}

	private bool Eligible(PlayerSlot p)
	{
		if (CanInitiate(p))
		{
			return backend.Available(p);
		}
		return false;
	}

	internal IEnumerator Wrap(object host, IEnumerator native, PlayerSlot? source)
	{
		if (starts.ContainsKey(host))
		{
			(native as IDisposable)?.Dispose();
			return PartyDeath.Empty();
		}
		Run run = new Run(this, host, native, source);
		starts.Add(host, run);
		try
		{
			WorldRoutine worldRoutine = new WorldRoutine(s, run, keepHost: true, () =>
			{
				if (starts.TryGetValue(host, out Run value) && value == run)
				{
					starts.Remove(host);
				}
			})
			{
				Host = host
			};
			run.World = worldRoutine;
			return worldRoutine;
		}
		catch
		{
			starts.Remove(host);
			throw;
		}
	}

	private bool Gather(object host, Member? source, Member[] members, Func<bool> current)
	{
		if (gathering || !GroupPresent() || source == null || !source.Identity.Current || !CanInitiate(source.Player) || backend.Blocked || backend.Started(host))
		{
			return false;
		}
		if (!backend.Available(source.Player))
		{
			LastError = "El iniciador aún está ocupado.";
			return true;
		}
		object obj = backend.Region(host);
		if (obj == null)
		{
			LastError = "BattleScene sin un único volumen rectangular o poligonal válido: no se trasladan cuerpos.";
			return false;
		}
		int num = 0;
		Member[] array = members;
		foreach (Member member in array)
		{
			if (member.Identity.Current && CanInitiate(member.Player) && !backend.Inside(obj, member.Player))
			{
				num++;
			}
		}
		if (num == 0)
		{
			LastSkipped = 0;
			return false;
		}
		Member anchor = null;
		if (backend.Grounded(source.Player))
		{
			anchor = source;
		}
		else
		{
			array = members;
			foreach (Member member2 in array)
			{
				if (member2.Identity.Current && Eligible(member2.Player) && backend.Grounded(member2.Player) && backend.Inside(obj, member2.Player))
				{
					anchor = member2;
					break;
				}
			}
		}
		if (anchor == null)
		{
			LastSkipped = num;
			LastError = "No hay un compañero libre con apoyo en suelo para una llegada segura.";
			return true;
		}
		gathering = true;
		LastMoved = (LastSkipped = 0);
		LastError = "";
		try
		{
			array = members;
			foreach (Member member3 in array)
			{
				PlayerSlot p = member3.Player;
				if (!current() || backend.Blocked)
				{
					break;
				}
				if (!member3.Identity.Current || !Eligible(p) || backend.Inside(obj, p))
				{
					continue;
				}
				if (backend.Blocked || !source.Identity.Current || !Eligible(source.Player) || !anchor.Identity.Current || !Eligible(anchor.Player))
				{
					break;
				}
				try
				{
					if (!backend.Landing(obj, anchor.Player, p, out var point))
					{
						LastSkipped++;
					}
					else if (Allowed())
					{
						using (s.Context.Enter(p))
						{
							backend.Move(obj, p, point, Allowed);
							LastMoved++;
						}
					}
				}
				catch (Exception ex)
				{
					LastSkipped++;
					LastError = ex.ToString();
				}
				bool Allowed()
				{
					if (current() && member3.Identity.Current && Eligible(p) && source.Identity.Current && Eligible(source.Player) && anchor.Identity.Current && Eligible(anchor.Player) && backend.Grounded(anchor.Player))
					{
						return !backend.Blocked;
					}
					return false;
				}
			}
		}
		finally
		{
			try
			{
				if (LastMoved > 0)
				{
					backend.Finish();
				}
			}
			finally
			{
				gathering = false;
			}
		}
		if (LastSkipped > 0)
		{
			s.Status = "No se encontró una llegada segura para todos los compañeros. No se ha forzado el teleporte.";
		}
		return LastMoved < num;
	}

	internal void ObserveLock(object host)
	{
		if (!locked.ContainsKey(host) && !backend.Finished(host))
		{
			locked.Add(host, new LockedArena(backend.Scene, s.Primary.Handle));
		}
	}

	internal void Clear()
	{
		locked.Clear();
	}

	private bool Current(object host, LockedArena arena)
	{
		if (arena.Primary == s.Primary.Handle && locked.TryGetValue(host, out LockedArena value) && value == arena && !backend.Finished(host))
		{
			return backend.Current(host, arena.Scene);
		}
		return false;
	}

	internal void Tick(float delta)
	{
		if (locked.Count == 0 || gathering || !PartyMath.Finite(delta) || delta <= 0f)
		{
			return;
		}
		sweep.AddRange(locked);
		gathering = true;
		try
		{
			foreach (KeyValuePair<object, LockedArena> item in sweep)
			{
				object key = item.Key;
				LockedArena value = item.Value;
				if (!Current(key, value))
				{
					if (locked.TryGetValue(key, out LockedArena value2) && value2 == value)
					{
						locked.Remove(key);
					}
				}
				else
				{
					if (backend.Blocked || !GroupPresent())
					{
						continue;
					}
					value.Retry -= Mathf.Min(0.1f, delta);
					if (!(value.Retry > 1E-06f))
					{
						value.Retry = 0.25f;
						try
						{
							RegroupLocked(key, value);
						}
						catch (Exception ex)
						{
							LastError = ex.ToString();
						}
					}
				}
			}
		}
		finally
		{
			sweep.Clear();
			gathering = false;
		}
	}

	private PlayerSlot? InteriorAnchor(object region, PlayerSlot? actor)
	{
		PlayerSlot result = null;
		float num = float.PositiveInfinity;
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot != actor && Eligible(playerSlot) && backend.Grounded(playerSlot) && backend.Inside(region, playerSlot))
			{
				float num2 = ((actor == null) ? 0f : backend.Distance(actor, playerSlot));
				if (PartyMath.Finite(num2) && !(num2 >= num))
				{
					num = num2;
					result = playerSlot;
				}
			}
		}
		return result;
	}

	private object? InteriorRegion(object host, LockedArena arena)
	{
		if (arena.NativeVolume != null && !backend.RegionCurrent(arena.NativeVolume))
		{
			arena.NativeVolume = null;
		}
		if (arena.CameraVolume != null && !backend.RegionCurrent(arena.CameraVolume))
		{
			arena.CameraVolume = null;
		}
		if (arena.GeometryRetry == 0)
		{
			LockedArena lockedArena = arena;
			if (lockedArena.NativeVolume == null)
			{
				lockedArena.NativeVolume = backend.Region(host);
			}
			lockedArena = arena;
			if (lockedArena.CameraVolume == null)
			{
				lockedArena.CameraVolume = backend.CameraRegion(host);
			}
			arena.GeometryRetry = 4;
		}
		object nativeVolume = arena.NativeVolume;
		if (nativeVolume != null && InteriorAnchor(nativeVolume, null) != null)
		{
			return nativeVolume;
		}
		nativeVolume = arena.CameraVolume;
		if (nativeVolume == null || InteriorAnchor(nativeVolume, null) == null)
		{
			return null;
		}
		return nativeVolume;
	}

	private void RegroupLocked(object host, LockedArena arena)
	{
		if (arena.GeometryRetry > 0)
		{
			arena.GeometryRetry--;
		}
		object region = InteriorRegion(host, arena);
		if (region == null)
		{
			return;
		}
		int num = 0;
		int num2 = 0;
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot p in slots)
		{
			if (!Current(host, arena) || backend.Blocked)
			{
				break;
			}
			if (!CanInitiate(p) || backend.Inside(region, p))
			{
				continue;
			}
			PlayerSlot anchor;
			ActorPreparation identity;
			ActorPreparation guide;
			if (Eligible(p))
			{
				anchor = InteriorAnchor(region, p);
				if (anchor != null)
				{
					identity = new ActorPreparation(s, p);
					guide = new ActorPreparation(s, anchor);
					if (!backend.Landing(region, anchor, p, out var point) || !Allowed())
					{
						num2++;
						continue;
					}
					using (s.Context.Enter(p))
					{
						backend.Move(region, p, point, Allowed);
						backend.Finish();
						num++;
						s.ReportFlow("arena", "regrouped inside a locked battle next to P" + (anchor.Index + 1), p.Index + 1);
					}
					continue;
				}
			}
			num2++;
			bool Allowed()
			{
				if (Current(host, arena) && !backend.Blocked && identity.Current && guide.Current && Eligible(p) && Eligible(anchor) && backend.Grounded(anchor))
				{
					return backend.Inside(region, anchor);
				}
				return false;
			}
		}
		LastMoved = num;
		LastSkipped = num2;
		if (num > 0)
		{
			LastError = "";
		}
	}

	internal bool? RevivalLanding(PlayerSlot actor, out Vector3 point)
	{
		point = default;
		foreach (KeyValuePair<object, LockedArena> item in locked)
		{
			if (!Current(item.Key, item.Value))
			{
				continue;
			}
			object obj = InteriorRegion(item.Key, item.Value);
			if (obj != null)
			{
				PlayerSlot playerSlot = InteriorAnchor(obj, actor);
				if (playerSlot != null)
				{
					return backend.Landing(obj, playerSlot, actor, out point);
				}
			}
		}
		return null;
	}

	internal object Snapshot()
	{
		return new
		{
			pending = starts.Count,
			locked = locked.Count,
			moved = LastMoved,
			skipped = LastSkipped,
			error = LastError
		};
	}

	internal static bool ContainsBody(Matrix4x4 inverse, Vector2 center, Vector2 area, Vector3 root, Vector2 shape, Vector2 offset)
	{
		float num = inverse.m00 * inverse.m11 - inverse.m01 * inverse.m10;
		if (!PartyMath.Finite(num) || Mathf.Abs(num) < 1E-05f || !PartyMath.Finite(area.x) || !PartyMath.Finite(area.y) || area.x <= 0.08f || area.y <= 0.08f || !PartyMath.Finite(shape.x) || !PartyMath.Finite(shape.y) || shape.x <= 0f || shape.y <= 0f)
		{
			return false;
		}
		Vector3 c = root + (Vector3)offset;
		if (Point((0f - shape.x) * 0.5f, (0f - shape.y) * 0.5f) && Point(shape.x * 0.5f, (0f - shape.y) * 0.5f) && Point((0f - shape.x) * 0.5f, shape.y * 0.5f))
		{
			return Point(shape.x * 0.5f, shape.y * 0.5f);
		}
		return false;
		bool Point(float x, float y)
		{
			Vector3 vector = inverse.MultiplyPoint3x4(c + new Vector3(x, y, 0f));
			if (PartyMath.Finite(vector.x) && PartyMath.Finite(vector.y) && Mathf.Abs(vector.x - center.x) <= area.x * 0.5f - 0.04f)
			{
				return Mathf.Abs(vector.y - center.y) <= area.y * 0.5f - 0.04f;
			}
			return false;
		}
	}
}
