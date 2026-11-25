using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using GlobalEnums;

namespace Local8.Silksong.Native;

internal static class CinematicRestoration
{
	internal enum Part
	{
		Prompt,
		Screen,
		Vsync,
		Skip,
		Camera,
		Master,
		State,
		Input,
		Skipped,
		End
	}

	internal sealed class World
	{
		internal long Epoch;

		internal long Revision;

		internal long Sequence;

		internal int Steps;

		internal bool Flushing;

		internal bool Resetting;

		internal bool VsyncNeeded;

		internal readonly HashSet<Entry> Entries = new HashSet<Entry>();

		internal readonly List<Restore> Restores = new List<Restore>();
	}

	internal sealed class Entry
	{
		internal readonly NativeCinematics.Run Run;

		internal readonly LocalSession Session;

		private readonly World world;

		private readonly long epoch;

		private readonly long revision;

		private readonly ActorPreparation primary;

		private readonly int control;

		private readonly bool accepting;

		internal bool Active;

		internal bool Completed;

		internal bool AwaitTail;

		internal bool TailDone;

		internal bool Failed;

		internal long Order;

		internal bool WorldCurrent
		{
			get
			{
				if (LocalSession.Active == Session && (object)Session.Manager == Run.Session?.Manager)
				{
					return epoch == world.Epoch;
				}
				return false;
			}
		}

		internal bool SourceCurrent
		{
			get
			{
				if (WorldCurrent)
				{
					return NativeCinematics.Current(Run);
				}
				return false;
			}
		}

		internal bool RestoreCurrent
		{
			get
			{
				if (WorldCurrent && revision == world.Revision)
				{
					return !Failed;
				}
				return false;
			}
		}

		internal bool ControlsCurrent
		{
			get
			{
				if (RestoreCurrent && primary.Current)
				{
					return PrimaryVersion(Session) == control;
				}
				return false;
			}
		}

		internal bool CanInput
		{
			get
			{
				if (ControlsCurrent)
				{
					return accepting;
				}
				return false;
			}
		}

		internal Entry(NativeCinematics.Run run, LocalSession session, World world)
		{
			Run = run;
			Session = session;
			this.world = world;
			epoch = world.Epoch;
			revision = world.Revision;
			primary = new ActorPreparation(session, session.Primary);
			control = PrimaryVersion(session);
			accepting = !run.ObservedStart || ((session.Context.Current == null || session.Context.Current == session.Primary) ? session.Input.acceptingInput : session.Primary.AcceptingInput);
		}

		internal void Queue(Part part, Action action)
		{
			if (RestoreCurrent)
			{
				world.Restores.Add(new Restore(this, part, action));
			}
		}
	}

	internal sealed class Restore
	{
		internal readonly Entry Entry;

		internal readonly Part Part;

		internal readonly Action Action;

		internal bool Allowed
		{
			get
			{
				if (Part != Part.Input)
				{
					return Entry.RestoreCurrent;
				}
				return Entry.CanInput;
			}
		}

		internal Restore(Entry entry, Part part, Action action)
		{
			Entry = entry;
			Part = part;
			Action = action;
		}
	}

	internal sealed class Step : IDisposable
	{
		private readonly Entry? entry;

		private readonly World? world;

		private bool disposed;

		internal readonly bool Allowed;

		internal Step(IEnumerator iterator)
		{
			entry = For(NativeCinematics.RunFor(iterator));
			Allowed = entry == null || (entry.SourceCurrent && !entry.Completed);
			if (Allowed && entry != null)
			{
				world = For(entry.Session);
				world.Steps++;
				Begin(entry.Run);
			}
		}

		internal void Finish(bool more, Exception? failure)
		{
			if (entry != null && Allowed && (!more || failure != null))
			{
				Complete(entry, failure != null);
			}
		}

		public void Dispose()
		{
			if (!disposed)
			{
				disposed = true;
				if (world != null)
				{
					world.Steps--;
					Flush(entry.Session);
				}
			}
		}
	}

	private static readonly ConditionalWeakTable<GameManager, World> worlds = new ConditionalWeakTable<GameManager, World>();

	private static readonly ConditionalWeakTable<NativeCinematics.Run, Entry> entries = new ConditionalWeakTable<NativeCinematics.Run, Entry>();

	[ThreadStatic]
	private static int writing;

	private static readonly FieldAccess.InstanceField<CinematicPlayer, Platform.ResolutionModes> PreviousMode = FieldAccess.Instance<CinematicPlayer, Platform.ResolutionModes>("previousResMode");

	private static readonly FieldAccess.InstanceField<CinematicPlayer, bool> AppliedVsync = FieldAccess.Instance<CinematicPlayer, bool>("appliedVsync");

	private static int PrimaryVersion(LocalSession session)
	{
		if (session.Context.Current != null && session.Context.Current != session.Primary)
		{
			return session.Primary.ControlVersion;
		}
		return HeroController.ControlVersion;
	}

	private static World For(LocalSession session)
	{
		return worlds.GetValue(session.Manager, (GameManager _) => new World());
	}

	internal static Entry? For(NativeCinematics.Run? run)
	{
		LocalSession s = run?.Session;
		if (run == null || (object)s?.Manager == null || s.Context == null || !s.IsCurrent(s.Primary))
		{
			return null;
		}
		return entries.GetValue(run, (NativeCinematics.Run _) => new Entry(run, s, For(s)));
	}

	internal static void Created(NativeCinematics.Run run)
	{
		For(run);
	}

	internal static void Begin(NativeCinematics.Run run)
	{
		Entry entry = For(run);
		if (entry != null && entry.SourceCurrent && !entry.Completed)
		{
			World world = For(entry.Session);
			if (entry.Order == 0L)
			{
				entry.Order = ++world.Sequence;
			}
			entry.Active = true;
			world.Entries.Add(entry);
		}
	}

	internal static bool Valid(NativeCinematics.Run run)
	{
		return For(run)?.SourceCurrent ?? true;
	}

	internal static bool Resetting(LocalSession session)
	{
		return For(session).Resetting;
	}

	internal static void Write(Action action)
	{
		writing++;
		try
		{
			action();
		}
		finally
		{
			writing--;
		}
	}

	internal static void StateChanging(GameManager manager)
	{
		if (writing == 0 && worlds.TryGetValue(manager, out World value))
		{
			value.Revision++;
			value.Restores.Clear();
		}
	}

	internal static void StartedState(GameManager manager, GameState value, IEnumerator iterator)
	{
		NativeCinematics.Run run = NativeCinematics.RunFor(iterator);
		if (value == GameState.CUTSCENE)
		{
			Begin(run);
		}
		LocalSession session = run.Session;
		if ((object)session?.Manager == null || (object)manager != session.Manager)
		{
			manager.SetState(value);
			return;
		}
		Write(() =>
		{
			NativeCinematics.Engine(session).State(manager, value);
		});
	}

	internal static void QueueScreen(CinematicPlayer source, IEnumerator iterator)
	{
		Entry entry = For(NativeCinematics.RunFor(iterator));
		if (entry == null)
		{
			LocalSession active = LocalSession.Active;
			if (active != null)
			{
				NativeCinematics.Engine(active).Screen(source);
			}
		}
		else if (entry.RestoreCurrent)
		{
			Platform.ResolutionModes mode = PreviousMode.Get(source);
			bool flag = AppliedVsync.Get(source);
			AppliedVsync.Set(source, value: false);
			World world = For(entry.Session);
			world.VsyncNeeded |= flag;
			entry.Queue(Part.Screen, () =>
			{
				NativeCinematics.Engine(entry.Session).ScreenSnapshot(mode, TakeVsync(world));
			});
		}
	}

	internal static void QueueSkip(IEnumerator iterator, InputHandler input, SkipPromptMode mode)
	{
		Entry entry = For(NativeCinematics.RunFor(iterator));
		Queue(iterator, Part.Skip, (CinematicBackend engine) =>
		{
			bool acceptingInput = input.acceptingInput;
			engine.Skip(input, mode);
			if (entry != null && !entry.CanInput)
			{
				input.acceptingInput = acceptingInput;
			}
		});
	}

	internal static void Queue(IEnumerator iterator, Part part, Action<CinematicBackend> action)
	{
		NativeCinematics.Run run = NativeCinematics.RunFor(iterator);
		Entry entry = For(run);
		if (entry == null)
		{
			LocalSession active = LocalSession.Active;
			if (active != null)
			{
				action(NativeCinematics.Engine(active));
			}
		}
		else
		{
			entry.Queue(part, () =>
			{
				action(NativeCinematics.Engine(entry.Session));
			});
		}
	}

	internal static Step Enter(IEnumerator iterator)
	{
		return new Step(iterator);
	}

	internal static void Finishing(NativeCinematics.Run run)
	{
		Entry entry = For(run);
		if (entry != null && entry.SourceCurrent && !entry.Completed)
		{
			Begin(run);
			entry.AwaitTail = true;
		}
	}

	private static void Complete(Entry entry, bool failed = false)
	{
		entry.Failed |= failed;
		entry.Completed = true;
		entry.Active = (entry.AwaitTail = false);
		For(entry.Session).Entries.Remove(entry);
	}

	internal static void Replaced(NativeCinematics.Run run)
	{
		if (entries.TryGetValue(run, out Entry value))
		{
			Complete(value);
		}
	}

	internal static Action BindTail(CinematicPlayer source, Action callback)
	{
		NativeCinematics.Run run = NativeCinematics.FinishRun(source);
		Entry entry = For(run);
		if (entry != null)
		{
			return () =>
			{
				Tail(entry, callback);
			};
		}
		return callback;
	}

	internal static void DirectTail(CinematicPlayer source)
	{
		Entry entry = For(NativeCinematics.FinishRun(source));
		if (entry == null)
		{
			LocalSession active = LocalSession.Active;
			if (active != null)
			{
				NativeCinematics.Engine(active).Tail(source);
			}
		}
		else
		{
			Tail(entry, () =>
			{
				NativeCinematics.Engine(entry.Session).Tail(source);
			});
		}
	}

	private static void Tail(Entry entry, Action callback)
	{
		if (entry.TailDone || !entry.SourceCurrent || entry.Completed)
		{
			return;
		}
		entry.TailDone = true;
		World world = For(entry.Session);
		world.Steps++;
		Exception ex = null;
		try
		{
			using (entry.Session.Context.Enter(entry.Session.Primary))
			{
				callback();
			}
		}
		catch (Exception ex2)
		{
			ex = ex2;
			throw;
		}
		finally
		{
			Complete(entry, ex != null);
			world.Steps--;
			Flush(entry.Session);
		}
	}

	private static bool Busy(LocalSession session, World world)
	{
		if (!world.Resetting && world.Steps == 0 && !NativeCinematics.Any(session))
		{
			return AnyActive(session);
		}
		return true;
	}

	internal static void Flush(LocalSession session)
	{
		World world = For(session);
		if (world.Flushing || Busy(session, world))
		{
			return;
		}
		world.Flushing = true;
		try
		{
			while (world.Restores.Count != 0 && !Busy(session, world))
			{
				world.Restores.RemoveAll((Restore r) => !r.Allowed);
				if (world.Restores.Count == 0)
				{
					break;
				}
				Restore next = world.Restores[0];
				next = (from r in world.Restores
					where r.Part == next.Part
					orderby r.Entry.Order
					select r).First();
				world.Restores.RemoveAll((Restore r) => r.Part == next.Part);
				using (session.Context.Enter(session.Primary))
				{
					if (next.Part == Part.State)
					{
						Write(next.Action);
					}
					else
					{
						next.Action();
					}
				}
			}
		}
		finally
		{
			world.Flushing = false;
		}
	}

	internal static Entry? Destroying(CinematicPlayer source)
	{
		return For(NativeCinematics.FinishRun(source));
	}

	internal static void RestoreVsync(CinematicPlayer source)
	{
		Entry entry = For(NativeCinematics.FinishRun(source));
		LocalSession session = entry?.Session ?? LocalSession.Active;
		if (session == null)
		{
			return;
		}
		if (entry == null)
		{
			NativeCinematics.Engine(session).Vsync(source);
		}
		else if (entry.RestoreCurrent)
		{
			bool flag = AppliedVsync.Get(source);
			AppliedVsync.Set(source, value: false);
			World world = For(session);
			world.VsyncNeeded |= flag;
			entry.Queue(Part.Vsync, () =>
			{
				NativeCinematics.Engine(session).VsyncSnapshot(TakeVsync(world));
			});
		}
	}

	private static bool TakeVsync(World world)
	{
		bool vsyncNeeded = world.VsyncNeeded;
		world.VsyncNeeded = false;
		return vsyncNeeded;
	}

	internal static bool AnyActive(LocalSession session)
	{
		foreach (Entry entry in For(session).Entries)
		{
			if (entry.SourceCurrent && entry.Active && !entry.Completed)
			{
				return true;
			}
		}
		return false;
	}

	internal static bool Blocks(LocalSession session, TransitionLifetimes.Activation? allowed)
	{
		foreach (Entry entry in For(session).Entries)
		{
			if (entry.SourceCurrent && entry.Active && !entry.Completed && (allowed == null || entry.Run.Owner != allowed))
			{
				return true;
			}
		}
		return false;
	}

	internal static void Destroyed(Entry? entry, Exception? failure)
	{
		if (entry != null)
		{
			Complete(entry, failure != null);
			NativeCinematics.Release(entry.Run);
			Flush(entry.Session);
		}
	}

	internal static void WorldChanged(LocalSession session)
	{
		World world = For(session);
		world.Resetting = true;
		try
		{
			world.Restores.Clear();
			world.VsyncNeeded = false;
			world.Revision++;
			world.Epoch++;
			foreach (Entry entry in world.Entries)
			{
				entry.Completed = true;
			}
			world.Entries.Clear();
			NativeCinematics.ReleaseWorld(session);
		}
		finally
		{
			world.Resetting = false;
		}
	}
}
