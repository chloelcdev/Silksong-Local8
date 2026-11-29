using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using GlobalEnums;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

internal static class SharedWeakness
{
	internal sealed class World
	{
		internal Run? Current;

		internal long Serial;

		internal WeaknessBackend Engine = new WeaknessBackend();
	}

	private sealed class Phase
	{
		internal readonly int Kind;

		internal readonly string Name;

		internal readonly FsmStateAction? Action;

		internal readonly FsmState? State;

		internal readonly double At;

		internal readonly double Frame;

		internal readonly int Buckets;

		internal readonly int CreatedFrame;

		internal Phase(tk2dSpriteAnimationClip clip, double time, FsmStateAction? action, int frame, int kind = 0)
		{
			Kind = kind;
			Name = clip.name;
			Action = action;
			State = action?.State;
			At = time;
			Frame = 1.0 / (double)clip.fps;
			Buckets = Math.Max(1, Math.Min(3, (clip.frames?.Length ?? 0) / 6));
			CreatedFrame = frame;
		}
	}

	private sealed class Member
	{
		internal readonly PlayerSlot Player;

		internal readonly ActorPreparation Identity;

		internal readonly object Token = new object();

		internal readonly int Rank;

		private readonly HeroController body;

		private readonly ActorHandle handle;

		internal BodyFrame? Frame;

		internal IWeakWalker? Walker;

		internal readonly Queue<Phase> Queue = new Queue<Phase>();

		internal tk2dSpriteAnimator? Sprite;

		internal tk2dSpriteAnimationClip? Clip;

		internal Action<tk2dSpriteAnimator, tk2dSpriteAnimationClip>? Callback;

		internal object? Entry;

		internal bool Held;

		internal bool Stopped;

		internal bool Done = true;

		internal bool Finite;

		internal bool Abandoned;

		internal bool NativeWalk;

		// Handed back during a native walk SharedWeakness cannot replicate (no walk graph): driven by
		// WeakWalkPuppet instead of plain guest input.
		internal bool Puppet;

		internal int Version;

		internal int Control;

		internal Member(LocalSession s, PlayerSlot p, int rank)
		{
			Player = p;
			Identity = new ActorPreparation(s, p);
			body = p.Hero;
			handle = p.Handle;
			Rank = rank;
		}

		internal bool BodyCurrent(LocalSession s)
		{
			if (Player.Handle == handle && (object)Player.Hero == body)
			{
				return s.IsCurrent(Player);
			}
			return false;
		}
	}

	internal sealed class Run
	{
		internal readonly LocalSession Session;

		internal readonly Fsm Source;

		internal readonly PlayerSlot Owner;

		private readonly ActorPreparation identity;

		private readonly WeakActorTargets targets;

		private WeakWalkGraph? graph;

		private bool walking;

		private int expectedSourceControl;

		internal int SourceControl;

		internal bool SourceControlOwned;

		private readonly World world;

		private readonly List<Member> members = new List<Member>();

		private readonly long serial;

		private Phase? phase;

		private double clock;

		private bool closed;

		private bool ending;

		private bool Current
		{
			get
			{
				if (!closed && world.Current == this && LocalSession.Active == Session && Session.Bound)
				{
					return identity.Current;
				}
				return false;
			}
		}

		internal string DiagnosticPhase => serial + "/P" + (Owner.Index + 1) + "/" + Source.ActiveStateName + "/" + ending + "/" + walking;

		internal bool Ending => ending;

		internal bool OwnsSourceControl
		{
			get
			{
				if (SourceControlOwned)
				{
					return world.Engine.Control(Owner) == SourceControl;
				}
				return false;
			}
		}

		internal bool ReadyForTravel
		{
			get
			{
				if (Current && walking && !ending && (OwnsSourceControl || !Owner.Hero.controlReqlinquished))
				{
					return members.TrueForAll((Member m) => m.Player.Suspended || ((m.Player != Owner) ? ((m.Walker != null || m.NativeWalk) && !m.Abandoned && !world.Engine.Obstructed(m.Player, m.Token)) : world.Engine.SourceFree(m.Player, m.Token)));
				}
				return false;
			}
		}

		internal Run(LocalSession s, Fsm f, PlayerSlot p, World w)
		{
			Session = s;
			Source = f;
			Owner = p;
			world = w;
			serial = ++w.Serial;
			identity = new ActorPreparation(s, p);
			targets = new WeakActorTargets(w.Engine, p);
		}

		internal NativeView BodyView(HeroController hero)
		{
			if (!Current || (object)hero == Owner.Hero)
			{
				return default;
			}
			foreach (Member member2 in members)
			{
				if (member2.Held && member2.Identity.Current && (object)member2.Player.Hero == hero && !member2.Player.Suspended && !world.Engine.Obstructed(member2.Player, member2.Token))
				{
					Member member = member2;
					if (member.Frame == null)
					{
						member.Frame = new BodyFrame(Session, member2.Player, world.Engine);
					}
					if (member2.Frame.Linked)
					{
						return default;
					}
					member2.Frame.Enter();
					return new NativeView(member2.Frame);
				}
			}
			return default;
		}

		internal string Describe()
		{
			List<string> list = new List<string>();
			list.Add("weak=active serial=" + serial + " owner=P" + (Owner.Index + 1) + " current=" + Current + " root=" + ActorFsmOwnership.Id(Source) + " state=" + Source.ActiveStateName + " ending=" + ending + " walking=" + walking + " controlOwned=" + SourceControlOwned + " expectedControl=" + expectedSourceControl + " sourceControl=" + SourceControl + " phase=" + (phase?.Name ?? "none"));
			List<string> list2 = list;
			foreach (Member member in members)
			{
				list2.Add("P" + (member.Player.Index + 1) + "[identity=" + member.Identity.Current + " held=" + member.Held + " stopped=" + member.Stopped + " done=" + member.Done + " finite=" + member.Finite + " abandoned=" + member.Abandoned + " pending=" + member.Queue.Count + " clip=" + (member.Clip?.name ?? "none") + " callback=" + (member.Callback != null) + " walker=" + (member.Walker != null) + " control=" + member.Control + " animationVersion=" + member.Version + "]");
			}
			return string.Join(";", list2);
		}

		internal PlayerSlot? JoinAnchor()
		{
			HeroControllerStates cState = Owner.Hero.cState;
			if (!Current || ending || Owner != Session.Primary || !OwnsSourceControl || !world.Engine.SourceAlive(Source) || !world.Engine.Available(Owner) || !world.Engine.Grounded(Owner) || cState == null || cState.dead || cState.transitioning || cState.hazardDeath || cState.hazardRespawning || cState.isInCutsceneMovement)
			{
				return null;
			}
			return Owner;
		}

		internal void ExpectControl()
		{
			expectedSourceControl = world.Engine.Control(Owner) + 1;
		}

		internal void ConfirmControl()
		{
			if (world.Engine.Control(Owner) == expectedSourceControl)
			{
				SourceControl = expectedSourceControl;
				SourceControlOwned = true;
			}
		}

		internal bool OwnScript(PlayerSlot p)
		{
			if (Current && p == Owner && OwnsSourceControl && walking)
			{
				return members.Exists((Member m) => m.Player == p && world.Engine.SourceFree(p, m.Token));
			}
			return false;
		}

		private bool MotionOwned(Member m)
		{
			if (m.BodyCurrent(Session) && m.Stopped && world.Engine.Version(m.Player) == m.Version)
			{
				return world.Engine.Control(m.Player) == m.Control;
			}
			return false;
		}

		private void StopWalk(Member m, bool owns)
		{
			IWeakWalker walker = m.Walker;
			m.Walker = null;
			if (walker == null)
			{
				return;
			}
			try
			{
				walker.Stop(owns);
			}
			finally
			{
				if (owns)
				{
					world.Engine.Halt(m.Player);
				}
			}
		}

		internal void PrepareWalk(FsmState? entered = null)
		{
			FsmState[] array = Source.States ?? Array.Empty<FsmState>();
			foreach (FsmState state in array)
			{
				targets.Bind(state);
			}
			graph = WeakWalkGraph.Discover(Source, Owner, world.Engine.TargetOwner, entered);
		}

		internal void StateEntered(FsmState state)
		{
			if (!Current || ending || state.Fsm != Source || Source.ActiveState != state)
			{
				return;
			}
			targets.Bind(state);
			if (graph == null && WeakWalkGraph.ListensForWalk(state.Actions ?? Array.Empty<FsmStateAction>()))
			{
				PrepareWalk(state);
			}
			bool flag = graph?.Contains(state) ?? WeakWalkGraph.WalkPhase(state, walking);
			if (flag == walking)
			{
				return;
			}
			walking = flag;
			tk2dSpriteAnimationClip tk2dSpriteAnimationClip2 = world.Engine.Clip(Owner, "Weak Walk");
			object obj;
			if (tk2dSpriteAnimationClip2 != null && tk2dSpriteAnimationClip2.fps > 0f)
			{
				tk2dSpriteAnimationFrame[] frames = tk2dSpriteAnimationClip2.frames;
				if (frames != null && frames.Length != 0)
				{
					obj = new Phase(tk2dSpriteAnimationClip2, clock, null, world.Engine.Frame(), flag ? 1 : 2);
					goto IL_00fe;
				}
			}
			obj = null;
			goto IL_00fe;
			IL_00fe:
			Phase phase = (this.phase = (Phase?)obj);
			foreach (Member member in members)
			{
				if (member.Player == Owner)
				{
					continue;
				}
				if (flag)
				{
					member.Queue.Clear();
					Detach(member);
					member.Finite = false;
					member.Done = true;
					if (graph == null || phase == null)
					{
						YieldWalk(member);
						continue;
					}
				}
				else if (member.NativeWalk)
				{
					member.NativeWalk = false;
					member.Puppet = false;
					member.Abandoned = false;
					if (member.Identity.Current && world.Engine.Available(member.Player))
					{
						Acquire(member);
					}
					continue;
				}
				if (phase != null && !member.Abandoned)
				{
					member.Queue.Enqueue(phase);
				}
			}
			Trace(flag ? "native walking admitted" : "native walking ended", Owner);
		}

		internal void PuppetWalkers(List<PlayerSlot> into)
		{
			if (!walking || closed)
			{
				return;
			}
			foreach (Member member in members)
			{
				if (member.NativeWalk && member.Puppet && member.Player != Owner && member.Identity.Current)
				{
					into.Add(member.Player);
				}
			}
		}

		private void YieldWalk(Member m)
		{
			Release(m);
			m.Puppet = true;
			m.NativeWalk = true;
			m.Abandoned = false;
			m.Done = true;
			m.Finite = false;
			Trace("guest input returned during unsupported native walk", m.Player);
		}

		internal bool Participant(PlayerSlot p)
		{
			if (ReadyForTravel && members.Exists((Member m) => m.Player == p && m.Identity.Current) && !p.Down)
			{
				return !p.Suspended;
			}
			return false;
		}

		internal bool Authored(PlayerSlot p, Fsm? origin)
		{
			if (Current && p == Owner && (OwnsSourceControl || (ending && !Owner.Hero.controlReqlinquished)) && SceneHeroBindings.WeakRoot(origin) == Source)
			{
				return !graphContainsSource();
			}
			return false;
		}

		private bool graphContainsSource()
		{
			return graph?.Contains(Source.ActiveState) ?? false;
		}

		internal void Acquire()
		{
			List<PlayerSlot> list = new List<PlayerSlot>();
			PlayerSlot[] slots = Session.Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				if (Session.IsCurrent(playerSlot) && world.Engine.Available(playerSlot))
				{
					list.Add(playerSlot);
				}
			}
			list.Sort((PlayerSlot a, PlayerSlot b) => Order(a).CompareTo(Order(b)));
			foreach (PlayerSlot item in list)
			{
				members.Add(new Member(Session, item, members.Count));
			}
			foreach (Member member in members)
			{
				Acquire(member);
			}
		}

		private uint Order(PlayerSlot p)
		{
			uint num = (uint)((int)serial * -1640531535);
			byte[] array = p.Identity.ToByteArray();
			foreach (byte b in array)
			{
				num = (num ^ b) * 16777619;
			}
			return num;
		}

		private void Enroll(PlayerSlot p)
		{
			Member member = new Member(Session, p, members.Count);
			members.Add(member);
			if (walking && (graph == null || phase == null) && p != Owner)
			{
				member.NativeWalk = true;
				member.Puppet = true;
				return;
			}
			Acquire(member);
			if (phase != null && p != Owner)
			{
				member.Queue.Enqueue(phase);
			}
		}

		private void Acquire(Member m)
		{
			if (!m.Identity.Current || !identity.Current || !world.Engine.Available(m.Player) || LocalSession.Active != Session || !Session.Bound)
			{
				throw new InvalidOperationException("Shared weak participant changed during admission.");
			}
			using (Session.Context.Enter(m.Player))
			{
				m.Held = true;
				world.Engine.Add(m.Player, m.Token);
			}
			if (!m.Identity.Current || !identity.Current || LocalSession.Active != Session || !Session.Bound)
			{
				throw new InvalidOperationException("Shared weak admission was interrupted.");
			}
			Trace("member acquired", m.Player);
		}

		internal void Joined(PlayerSlot p)
		{
			if (Current && Session.IsCurrent(p) && world.Engine.Available(p) && !members.Exists((Member m) => m.Player == p && m.Identity.Current))
			{
				Enroll(p);
			}
		}

		internal void Present(tk2dSpriteAnimationClip clip, FsmStateAction? action)
		{
			WeakWalkGraph? weakWalkGraph = graph;
			if ((weakWalkGraph != null && weakWalkGraph.Contains(action?.State)) || !Current || !WeakClip(clip.name) || clip.frames == null || clip.frames.Length == 0 || clip.fps <= 0f || float.IsNaN(clip.fps) || float.IsInfinity(clip.fps) || (phase != null && phase.Name == clip.name && phase.Action == action && phase.State == action?.State))
			{
				return;
			}
			phase = new Phase(clip, clock, action, world.Engine.Frame());
			foreach (Member member in members)
			{
				if (member.Player != Owner && !member.Abandoned && !member.NativeWalk)
				{
					member.Queue.Enqueue(phase);
				}
			}
			Trace("phase queued " + clip.name, Owner);
		}

		internal double RecoveryWindow()
		{
			double num = 0.0;
			foreach (Member member in members)
			{
				double num2 = 0.0;
				if (member.Finite && !member.Done)
				{
					num2 += Duration(member.Clip);
				}
				using (Session.Context.Enter(member.Player))
				{
					foreach (Phase item in member.Queue)
					{
						if (item.Kind == 0)
						{
							num2 += Duration(world.Engine.Clip(member.Player, item.Name));
						}
					}
					num = Math.Max(num, num2);
				}
			}
			return num + 0.5;
			static double Duration(tk2dSpriteAnimationClip? clip)
			{
				if (clip == null || !(clip.fps > 0f) || clip.frames == null || clip.wrapMode != tk2dSpriteAnimationClip.WrapMode.Once)
				{
					return 0.0;
				}
				return (double)clip.frames.Length / (double)clip.fps;
			}
		}

		internal void End()
		{
			if (Current && !ending)
			{
				ending = true;
				Trace("native owner returned control; waiting for body presentation", Owner);
			}
		}

		internal void Tick(double delta, bool advancing)
		{
			if (!Current || !world.Engine.SourceAlive(Source) || !world.Engine.Available(Owner))
			{
				Close();
				return;
			}
			for (int num = members.Count - 1; num >= 0; num--)
			{
				Member member = members[num];
				if (!member.Identity.Current || !world.Engine.Available(member.Player))
				{
					Release(member);
					members.RemoveAt(num);
				}
				else if (member.Stopped && (world.Engine.Version(member.Player) != member.Version || world.Engine.Control(member.Player) != member.Control || ((object)member.Sprite != null && !world.Engine.SpriteAlive(member.Sprite))))
				{
					using (Session.Context.Enter(member.Player))
					{
						StopWalk(member, owns: false);
						member.Stopped = false;
						member.Abandoned = true;
						member.Queue.Clear();
						Detach(member);
						member.Done = true;
					}
				}
			}
			PlayerSlot[] slots = Session.Slots;
			foreach (PlayerSlot p in slots)
			{
				if (Session.IsCurrent(p) && world.Engine.Available(p) && !members.Exists((Member member2) => member2.Player == p && member2.Identity.Current))
				{
					Enroll(p);
				}
			}
			foreach (Member member2 in members)
			{
				if (member2.Player == Owner || member2.Player.Suspended || member2.NativeWalk)
				{
					continue;
				}
				if (member2.Walker != null && world.Engine.Obstructed(member2.Player, member2.Token))
				{
					using (Session.Context.Enter(member2.Player))
					{
						StopWalk(member2, owns: false);
						if (MotionOwned(member2))
						{
							world.Engine.Resume(member2.Player, member2.Version);
						}
						member2.Stopped = false;
						member2.Abandoned = true;
						member2.Queue.Clear();
						Detach(member2);
						Trace("body yielded to native interruption", member2.Player);
					}
				}
				if (advancing && member2.Abandoned && walking && world.Engine.Compatible(member2.Player, member2.Token) && this.phase != null)
				{
					member2.Abandoned = false;
					member2.Queue.Enqueue(new Phase(world.Engine.Clip(Owner, "Weak Walk"), clock, null, world.Engine.Frame(), 1));
				}
			}
			if (advancing && delta > 0.0 && !double.IsNaN(delta) && !double.IsInfinity(delta))
			{
				clock += Math.Min(delta, 0.1);
			}
			if (advancing)
			{
				foreach (Member m in members)
				{
					if (!Current)
					{
						return;
					}
					if (m.Player.Suspended || m.NativeWalk || m.Abandoned || m.Queue.Count == 0 || (m.Finite && !m.Done))
					{
						continue;
					}
					Phase phase = m.Queue.Peek();
					double num2 = phase.At + (double)(1 + m.Rank % phase.Buckets) * phase.Frame;
					if (world.Engine.Frame() == phase.CreatedFrame || clock + 1E-08 < num2 || (!m.Stopped && !world.Engine.Compatible(m.Player, m.Token)))
					{
						continue;
					}
					if (phase.Kind == 2 && !world.Engine.Grounded(m.Player))
					{
						using (Session.Context.Enter(m.Player))
						{
							StopWalk(m, MotionOwned(m));
						}
						continue;
					}
					m.Queue.Dequeue();
					if (phase.Kind == 1 && graph != null)
					{
						using (Session.Context.Enter(m.Player))
						{
							if (!m.Stopped)
							{
								world.Engine.Stop(m.Player);
								m.Version = world.Engine.Version(m.Player);
								m.Control = world.Engine.Control(m.Player);
								m.Stopped = true;
							}
							Detach(m);
							m.Finite = false;
							m.Done = true;
							StopWalk(m, MotionOwned(m));
							try
							{
								m.Walker = world.Engine.Walk(graph, Session, m.Player, () => Current && m.Identity.Current && MotionOwned(m) && !m.Player.Suspended && !m.Player.WaitingForExit && !world.Engine.Obstructed(m.Player, m.Token));
							}
							catch (Exception ex)
							{
								Trace("private walking unavailable: " + ex.GetBaseException().Message, m.Player);
								YieldWalk(m);
								goto end_IL_063a;
							}
							Trace("private native walking started", m.Player);
							end_IL_063a:;
						}
					}
					else if (phase.Kind == 2)
					{
						using (Session.Context.Enter(m.Player))
						{
							StopWalk(m, MotionOwned(m));
							m.Finite = false;
							m.Done = true;
						}
					}
					else
					{
						Play(m, phase);
					}
				}
			}
			if (advancing)
			{
				foreach (Member member3 in members)
				{
					if (member3.Walker != null && !member3.Player.Suspended && !member3.Player.WaitingForExit && !member3.Abandoned)
					{
						using (Session.Context.Enter(member3.Player))
						{
							member3.Walker.Update();
						}
					}
				}
			}
			if (ending && members.TrueForAll((Member member2) => member2.Player == Owner || member2.Player.Suspended || member2.Abandoned || (member2.Queue.Count == 0 && (!member2.Finite || member2.Done))))
			{
				Close();
			}
		}

		internal void FixedUpdate()
		{
			if (!Current)
			{
				return;
			}
			foreach (Member member in members)
			{
				if (member.Walker != null && member.Identity.Current && MotionOwned(member) && !member.Player.Suspended && !member.Player.WaitingForExit && !world.Engine.Obstructed(member.Player, member.Token))
				{
					using (Session.Context.Enter(member.Player))
					{
						member.Walker.FixedUpdate();
					}
				}
			}
		}

		private void Play(Member m, Phase next)
		{
			using (Session.Context.Enter(m.Player))
			{
				StopWalk(m, MotionOwned(m));
				if (!m.Stopped)
				{
					world.Engine.Stop(m.Player);
					m.Version = world.Engine.Version(m.Player);
					m.Control = world.Engine.Control(m.Player);
					m.Stopped = true;
				}
				world.Engine.Halt(m.Player);
				Detach(m);
				m.Sprite = world.Engine.Sprite(m.Player);
				m.Clip = world.Engine.Clip(m.Player, next.Name);
				if ((object)m.Sprite == null || m.Clip == null)
				{
					throw new InvalidOperationException("Missing native weak presentation: P" + (m.Player.Index + 1) + " " + next.Name);
				}
				tk2dSpriteAnimator sprite = m.Sprite;
				tk2dSpriteAnimationClip clip = m.Clip;
				object entry = new object();
				m.Entry = entry;
				m.Finite = clip.wrapMode == tk2dSpriteAnimationClip.WrapMode.Once;
				m.Done = false;
				m.Callback = (tk2dSpriteAnimator a, tk2dSpriteAnimationClip c) =>
				{
					if (Current && m.Identity.Current && m.Entry == entry && (object)a == sprite && c == clip && m.Clip == clip && world.Engine.Version(m.Player) == m.Version && world.Engine.Control(m.Player) == m.Control)
					{
						m.Done = true;
						Trace("body clip complete " + clip.name, m.Player);
					}
				};
				tk2dSpriteAnimator tk2dSpriteAnimator2 = sprite;
				tk2dSpriteAnimator2.AnimationCompleted = (Action<tk2dSpriteAnimator, tk2dSpriteAnimationClip>)Delegate.Combine(tk2dSpriteAnimator2.AnimationCompleted, m.Callback);
				bool presenting = SharedWeakness.presenting;
				SharedWeakness.presenting = true;
				try
				{
					world.Engine.Play(sprite, clip);
				}
				finally
				{
					SharedWeakness.presenting = presenting;
				}
				Trace("body clip started " + clip.name, m.Player);
			}
		}

		private static void Detach(Member m)
		{
			m.Entry = null;
			if ((object)m.Sprite != null && m.Callback != null)
			{
				tk2dSpriteAnimator? sprite = m.Sprite;
				sprite.AnimationCompleted = (Action<tk2dSpriteAnimator, tk2dSpriteAnimationClip>)Delegate.Remove(sprite.AnimationCompleted, m.Callback);
			}
			m.Callback = null;
		}

		private void Release(Member m)
		{
			Detach(m);
			m.Queue.Clear();
			if (!m.BodyCurrent(Session))
			{
				return;
			}
			using (Session.Context.Enter(m.Player))
			{
				RoutineErrors routineErrors = default;
				try
				{
					StopWalk(m, MotionOwned(m));
				}
				catch (Exception error)
				{
					routineErrors.Add(error);
				}
				if (m.Held)
				{
					m.Held = false;
					try
					{
						world.Engine.Remove(m.Player, m.Token);
					}
					catch (Exception error2)
					{
						routineErrors.Add(error2);
					}
				}
				if (m.Stopped && world.Engine.Available(m.Player) && world.Engine.Version(m.Player) == m.Version && world.Engine.Control(m.Player) == m.Control)
				{
					try
					{
						world.Engine.Resume(m.Player, m.Version);
					}
					catch (Exception error3)
					{
						routineErrors.Add(error3);
					}
				}
				m.Stopped = false;
				routineErrors.Throw("Shared weak body cleanup failed.");
			}
		}

		internal void Retire(PlayerSlot p)
		{
			if (p == Owner)
			{
				Close();
				return;
			}
			for (int num = members.Count - 1; num >= 0; num--)
			{
				if (members[num].Player == p)
				{
					Release(members[num]);
					members.RemoveAt(num);
				}
			}
		}

		internal void Close()
		{
			if (closed)
			{
				return;
			}
			closed = true;
			RoutineErrors routineErrors = default;
			foreach (Member member in members)
			{
				try
				{
					Release(member);
				}
				catch (Exception error)
				{
					routineErrors.Add(error);
				}
			}
			members.Clear();
			targets.Dispose();
			if (world.Current == this)
			{
				world.Current = null;
			}
			Trace("closed; no native story callback replayed", Owner);
			routineErrors.Throw("Shared weak event cleanup failed.");
		}

		private void Trace(string text, PlayerSlot p)
		{
			Session.Trace?.Record("shared-weakness", text + " activation=" + serial + " fsm=" + Source.Name + " generation=" + p.Handle.Generation, p.Index + 1);
		}
	}

	internal sealed class BodyFrame
	{
		private readonly LocalSession session;

		private readonly PlayerSlot player;

		private readonly WeaknessBackend engine;

		private HeroController body;

		private ActorHandle handle;

		private bool control;

		private ActorStates state;

		private int version;

		internal BodyFrame? Previous;

		internal bool Linked;

		internal bool Applied;

		internal int Serial;

		internal BodyFrame(LocalSession s, PlayerSlot p, WeaknessBackend e)
		{
			session = s;
			player = p;
			engine = e;
		}

		internal void Enter()
		{
			body = player.Hero;
			handle = player.Handle;
			version = engine.Control(player);
			control = body.controlReqlinquished;
			state = body.hero_state;
			Previous = currentFrame;
			currentFrame = this;
			Linked = (Applied = true);
			Serial++;
			body.controlReqlinquished = true;
			body.hero_state = ActorStates.no_input;
		}

		internal void Unmask()
		{
			if (!Applied)
			{
				return;
			}
			Applied = false;
			if (!(player.Handle != handle) && (object)player.Hero == body && session.IsCurrent(player) && engine.Control(player) == version)
			{
				if (body.controlReqlinquished)
				{
					body.controlReqlinquished = control;
				}
				if (body.hero_state == ActorStates.no_input)
				{
					body.hero_state = state;
				}
			}
		}

		internal void Exit()
		{
			try
			{
				Unmask();
			}
			finally
			{
				if (currentFrame == this)
				{
					currentFrame = Previous;
				}
				Previous = null;
				Linked = false;
			}
		}

		internal bool Targets(HeroController hero)
		{
			return (object)body == hero;
		}
	}

	internal readonly struct NativeView : IDisposable
	{
		private readonly BodyFrame? frame;

		private readonly int serial;

		internal NativeView(BodyFrame frame)
		{
			this.frame = frame;
			serial = frame.Serial;
		}

		public void Dispose()
		{
			BodyFrame? bodyFrame = frame;
			if (bodyFrame != null && bodyFrame.Linked && frame.Serial == serial)
			{
				frame.Exit();
			}
		}
	}

	private static readonly ConditionalWeakTable<LocalSession, World> worlds = new ConditionalWeakTable<LocalSession, World>();

	[ThreadStatic]
	private static bool presenting;

	[ThreadStatic]
	private static BodyFrame? currentFrame;

	internal static NativeView BodyView(LocalSession s, HeroController hero)
	{
		if (worlds.TryGetValue(s, out World value))
		{
			Run current = value.Current;
			if (current != null)
			{
				return current.BodyView(hero);
			}
		}
		return default;
	}

	internal static void BeforeNativeControl(HeroController hero)
	{
		for (BodyFrame previous = currentFrame; previous != null; previous = previous.Previous)
		{
			if (previous.Targets(hero))
			{
				previous.Unmask();
			}
		}
	}

	internal static Run? RecoveryStamp(LocalSession s, Fsm root)
	{
		if (worlds.TryGetValue(s, out World value))
		{
			Run current = value.Current;
			if (current != null && current.Source == root)
			{
				return current;
			}
		}
		return null;
	}

	internal static bool RecoveryPending(LocalSession s, Run? stamp)
	{
		if (stamp != null && worlds.TryGetValue(s, out World value))
		{
			return value.Current == stamp;
		}
		return false;
	}

	internal static void RecoveryEnd(LocalSession s, Run? stamp)
	{
		if (RecoveryPending(s, stamp))
		{
			stamp.End();
		}
	}

	internal static void RecoveryClose(LocalSession s, Run? stamp)
	{
		if (RecoveryPending(s, stamp))
		{
			stamp.Close();
		}
	}

	internal static void UseBackend(LocalSession s, WeaknessBackend backend)
	{
		worlds.GetOrCreateValue(s).Engine = backend;
	}

	internal static PlayerSlot? PuppetWalkers(LocalSession s, List<PlayerSlot> into, out Fsm? source)
	{
		source = null;
		if (!worlds.TryGetValue(s, out World value) || value.Current == null)
		{
			return null;
		}
		value.Current.PuppetWalkers(into);
		source = value.Current.Source;
		return value.Current.Owner;
	}

	internal static PlayerSlot? PuppetWalkers(LocalSession s, List<PlayerSlot> into)
	{
		if (!worlds.TryGetValue(s, out World value) || value.Current == null)
		{
			return null;
		}
		value.Current.PuppetWalkers(into);
		return value.Current.Owner;
	}

	internal static bool Active(LocalSession? s)
	{
		if (s != null && worlds.TryGetValue(s, out World value))
		{
			return value.Current != null;
		}
		return false;
	}

	internal static string DiagnosticPhase(LocalSession s)
	{
		if (worlds.TryGetValue(s, out World value))
		{
			Run current = value.Current;
			if (current != null)
			{
				return current.DiagnosticPhase;
			}
		}
		return "weak=none";
	}

	internal static string Describe(LocalSession s)
	{
		if (worlds.TryGetValue(s, out World value))
		{
			Run current = value.Current;
			if (current != null)
			{
				return current.Describe();
			}
		}
		return "weak=none";
	}

	internal static bool WeakClip(string name)
	{
		switch (name)
		{
		case "Weakened Stun":
		case "Weak Walk":
		case "Weak Fall":
		case "Weakened Stun End":
		case "Weak Rise To Idle":
		case "Taunt CollapseHit":
			return true;
		default:
			return false;
		}
	}

	internal static bool RequestedParty(LocalSession s)
	{
		int num = 0;
		PlayerSlot[] slots = s.Slots;
		for (int i = 0; i < slots.Length; i++)
		{
			if (slots[i].Requested && ++num == 2)
			{
				return true;
			}
		}
		return false;
	}

	internal static PlayerSlot? JoinAnchor(LocalSession s, PlayerSlot player)
	{
		if (player.Ready || player.Initializing || !player.Requested || !player.Connected || player.Suspended || player.Down || player.Error.Length > 0)
		{
			return null;
		}
		if (worlds.TryGetValue(s, out World value))
		{
			Run current = value.Current;
			if (current != null)
			{
				return current.JoinAnchor();
			}
		}
		return null;
	}

	internal static void Boundary(LocalSession s, HeroController hero, string method, Fsm? source)
	{
		if (!s.Bound || !RequestedParty(s) || source == null)
		{
			return;
		}
		Fsm fsm = SceneHeroBindings.WeakRoot(source);
		if (fsm == null || !ActorFsmOwnership.TryOwner(s, fsm, out PlayerSlot player) || player == null)
		{
			return;
		}
		World orCreateValue = worlds.GetOrCreateValue(s);
		if (orCreateValue.Engine.Resolve(hero) != player || !orCreateValue.Engine.Available(player))
		{
			return;
		}
		if (method == "RegainControl")
		{
			Run current = orCreateValue.Current;
			if (current != null && current.Source == fsm && current.Owner == player)
			{
				current.End();
			}
		}
		else
		{
			if (!method.StartsWith("RelinquishControl", StringComparison.Ordinal))
			{
				return;
			}
			Run current2 = orCreateValue.Current;
			if (current2 == null || current2.Source != fsm || current2.Ending)
			{
				Run current3 = orCreateValue.Current;
				Run run = new Run(s, fsm, player, orCreateValue);
				try
				{
					run.Acquire();
					orCreateValue.Current = run;
					PartyTransitions transitions = s.Transitions;
					if (transitions != null && transitions.Pending)
					{
						s.Transitions.CancelAll();
					}
					current3?.Close();
					run.PrepareWalk();
					run.ExpectControl();
					return;
				}
				catch (Exception original)
				{
					try
					{
						run.Close();
					}
					catch (Exception cleanup)
					{
						throw RoutineErrors.Join("Shared weak admission and cleanup failed.", original, cleanup);
					}
					finally
					{
						if (orCreateValue.Current == run)
						{
							orCreateValue.Current = null;
						}
					}
					throw;
				}
			}
			current2.ExpectControl();
		}
	}

	internal static void ConfirmControl(LocalSession s, HeroController hero, Fsm? origin)
	{
		if (worlds.TryGetValue(s, out World value))
		{
			Run current = value.Current;
			if (current != null && value.Engine.Resolve(hero) == current.Owner && SceneHeroBindings.WeakRoot(origin) == current.Source)
			{
				current.ConfirmControl();
			}
		}
	}

	internal static void StateEntered(LocalSession s, FsmState state)
	{
		if (!worlds.TryGetValue(s, out World value))
		{
			return;
		}
		Run current = value.Current;
		if (current == null)
		{
			return;
		}
		try
		{
			current.StateEntered(state);
		}
		catch (Exception original)
		{
			try
			{
				current.Close();
			}
			catch (Exception cleanup)
			{
				throw RoutineErrors.Join("Shared weak phase and cleanup failed.", original, cleanup);
			}
			throw;
		}
	}

	internal static void FixedTick(LocalSession s)
	{
		if (!worlds.TryGetValue(s, out World value))
		{
			return;
		}
		Run current = value.Current;
		if (current == null)
		{
			return;
		}
		try
		{
			current.FixedUpdate();
		}
		catch (Exception original)
		{
			try
			{
				current.Close();
			}
			catch (Exception cleanup)
			{
				throw RoutineErrors.Join("Shared weak physics and cleanup failed.", original, cleanup);
			}
			throw;
		}
	}

	internal static bool Blocks(LocalSession s, Run? permit = null)
	{
		if (Active(s))
		{
			return !Matches(s, permit);
		}
		return false;
	}

	internal static bool ReadyForTravel(LocalSession s)
	{
		if (worlds.TryGetValue(s, out World value))
		{
			return value.Current?.ReadyForTravel ?? false;
		}
		return false;
	}

	internal static bool ExitParticipant(LocalSession s, PlayerSlot p)
	{
		if (worlds.TryGetValue(s, out World value))
		{
			return value.Current?.Participant(p) ?? false;
		}
		return false;
	}

	internal static bool OwnScript(LocalSession s, PlayerSlot p)
	{
		if (worlds.TryGetValue(s, out World value))
		{
			return value.Current?.OwnScript(p) ?? false;
		}
		return false;
	}

	internal static Run? Authored(LocalSession s, PlayerSlot p)
	{
		if (s.Context.IsTargetSelection)
		{
			return null;
		}
		FsmState fsmState = FsmOrigins.Action?.State ?? FsmOrigins.State;
		if (fsmState == null || fsmState.Fsm.ActiveState != fsmState)
		{
			return null;
		}
		Fsm fsm = fsmState.Fsm;
		if (worlds.TryGetValue(s, out World value))
		{
			Run current = value.Current;
			if (current != null && current.Authored(p, fsm))
			{
				return current;
			}
		}
		return null;
	}

	internal static Run? TravelStamp(LocalSession s)
	{
		if (worlds.TryGetValue(s, out World value))
		{
			Run? current = value.Current;
			if (current != null && current.ReadyForTravel)
			{
				return value.Current;
			}
		}
		return null;
	}

	internal static bool Matches(LocalSession s, Run? stamp)
	{
		if (stamp != null && worlds.TryGetValue(s, out World value))
		{
			return value.Current == stamp;
		}
		return false;
	}

	internal static void Played(LocalSession s, tk2dSpriteAnimator sprite, tk2dSpriteAnimationClip clip, FsmStateAction? action)
	{
		if (!presenting && worlds.TryGetValue(s, out World value))
		{
			Run current = value.Current;
			if (current != null && action?.Fsm != null && action.Fsm.ActiveState == action.State && SceneHeroBindings.WeakRoot(action.Fsm) == current.Source && value.Engine.SpriteOwner(sprite) == current.Owner)
			{
				current.Present(clip, action);
			}
		}
	}

	internal static void StartingAction(LocalSession s, FsmStateAction action)
	{
		if (!worlds.TryGetValue(s, out World value))
		{
			return;
		}
		Run current = value.Current;
		if (current == null || action.Fsm == null || action.Fsm.ActiveState != action.State || SceneHeroBindings.WeakRoot(action.Fsm) != current.Source)
		{
			return;
		}
		string text;
		if (action is Tk2dPlayAnimationWithEvents { clipName: var clipName })
		{
			text = clipName?.Value;
		}
		else if (action is Tk2dPlayAnimationWithEventsV2 { clipName: var clipName2 })
		{
			text = clipName2?.Value;
		}
		else
		{
			text = ((!(action is Tk2dPlayAnimationWithEventsV3 { clipName: var clipName3 })) ? null : clipName3?.Value);
		}
		string text2 = text;
		if (text2 == null || !WeakClip(text2) || value.Engine.TargetOwner(SceneHeroBindings.AnimationTarget(action)) != current.Owner)
		{
			return;
		}
		try
		{
			tk2dSpriteAnimationClip tk2dSpriteAnimationClip2 = value.Engine.Clip(current.Owner, text2);
			if (tk2dSpriteAnimationClip2 != null)
			{
				current.Present(tk2dSpriteAnimationClip2, action);
			}
		}
		catch (Exception original)
		{
			try
			{
				current.Close();
			}
			catch (Exception cleanup)
			{
				throw RoutineErrors.Join("Shared weak action preparation and cleanup failed.", original, cleanup);
			}
			throw;
		}
	}

	internal static void Tick(LocalSession s, double delta, bool advancing)
	{
		if (!worlds.TryGetValue(s, out World value))
		{
			return;
		}
		Run current = value.Current;
		if (current == null)
		{
			return;
		}
		try
		{
			current.Tick(delta, advancing);
		}
		catch (Exception original)
		{
			try
			{
				current.Close();
			}
			catch (Exception cleanup)
			{
				throw RoutineErrors.Join("Shared weak presentation and cleanup failed.", original, cleanup);
			}
			throw;
		}
	}

	internal static void Retire(LocalSession s, PlayerSlot p)
	{
		if (worlds.TryGetValue(s, out World value))
		{
			value.Current?.Retire(p);
		}
	}

	internal static void Joined(LocalSession s, PlayerSlot p)
	{
		if (!worlds.TryGetValue(s, out World value))
		{
			return;
		}
		Run current = value.Current;
		if (current == null)
		{
			return;
		}
		try
		{
			current.Joined(p);
		}
		catch (Exception original)
		{
			try
			{
				current.Close();
			}
			catch (Exception cleanup)
			{
				throw RoutineErrors.Join("Shared weak rejoin and cleanup failed.", original, cleanup);
			}
			throw;
		}
	}

	internal static void Clear(LocalSession s)
	{
		if (worlds.TryGetValue(s, out World value))
		{
			value.Current?.Close();
		}
	}

	internal static void Failed(LocalSession? s, Fsm? fsm)
	{
		if (s != null && fsm != null && worlds.TryGetValue(s, out World value))
		{
			Run current = value.Current;
			if (current != null && SceneHeroBindings.WeakRoot(fsm) == current.Source)
			{
				current.Close();
			}
		}
	}
}
