using System;
using System.Runtime.CompilerServices;
using InControl;

namespace Local8.Silksong.Native;

internal static class CanvasMessages
{
	internal sealed class World
	{
		internal long Epoch;

		internal long Revision;

		internal readonly long[] InputRevision = new long[8];

		internal Run? Current;

		internal CanvasBackend Engine = new CanvasBackend();
	}

	internal sealed class Run
	{
		internal readonly LocalSession Session;

		internal readonly PlayerSlot Player;

		internal readonly GenericMessageCanvas Source;

		internal readonly HollowKnightInputModule? Module;

		private readonly World world;

		private readonly ActorPreparation identity;

		private readonly long epoch;

		private readonly long revision;

		private readonly long inputRevision;

		private readonly uint generation;

		private readonly bool accepting;

		private readonly bool navigation;

		private readonly bool mouse;

		private readonly object? selected;

		private readonly int control;

		private readonly Action? onOk;

		private bool closed;

		private bool delivered;

		private bool awaitingNativeStart = true;

		private bool BodyCurrent
		{
			get
			{
				if (identity.Current && LocalSession.Active == Session && Session.Bound && Session.NativeIdentityCurrent)
				{
					return epoch == world.Epoch;
				}
				return false;
			}
		}

		private bool OwnsSource
		{
			get
			{
				if (runs.TryGetValue(Source, out Run value))
				{
					return value == this;
				}
				return false;
			}
		}

		internal bool Live
		{
			get
			{
				if (!closed && BodyCurrent && OwnsSource)
				{
					return world.Current == this;
				}
				return false;
			}
		}

		internal bool OwnsUi
		{
			get
			{
				if (BodyCurrent && OwnsSource && world.Revision == revision)
				{
					return world.Current == this;
				}
				return false;
			}
		}

		internal bool Available
		{
			get
			{
				if (Live && Player.Requested && !Player.Down)
				{
					return !Player.Suspended;
				}
				return false;
			}
		}

		internal Run(LocalSession session, PlayerSlot player, GenericMessageCanvas source, Action? onOk, World world)
		{
			Session = session;
			Player = player;
			Source = source;
			this.onOk = onOk;
			this.world = world;
			identity = new ActorPreparation(session, player);
			epoch = world.Epoch;
			revision = world.Revision;
			generation = player.Handle.Generation;
			inputRevision = world.InputRevision[player.Index];
			accepting = ((session.Context.Current == player) ? session.Input.acceptingInput : player.AcceptingInput);
			control = ((session.Context.Current == player) ? HeroController.ControlVersion : player.ControlVersion);
			navigation = world.Engine.NavigationGet();
			mouse = world.Engine.MouseGet();
			selected = world.Engine.SelectionGet();
			Module = world.Engine.ModuleGet();
		}

		internal bool NativeStart()
		{
			if (!awaitingNativeStart || !OwnsUi)
			{
				return false;
			}
			awaitingNativeStart = false;
			return true;
		}

		internal void Confirm()
		{
			if (delivered || !Available || !OwnsUi)
			{
				if (!closed)
				{
					Close(restore: true);
				}
				return;
			}
			delivered = true;
			Close(restore: true);
			if (!BodyCurrent || world.Revision != revision)
			{
				return;
			}
			using (Session.Context.Enter(Player))
			{
				onOk?.Invoke();
			}
		}

		internal void Close(bool restore)
		{
			if (closed)
			{
				return;
			}
			closed = true;
			RoutineErrors routineErrors = default;
			using (BodyCurrent ? Session.Context.Enter(Player) : default(NativeContext.Lease))
			{
				if (BodyCurrent && OwnsSource)
				{
					try
					{
						world.Engine.Remove(Player.Hero, Source);
					}
					catch (Exception error)
					{
						routineErrors.Add(error);
					}
				}
				if (OwnsSource)
				{
					Callback.Set(Source, null);
					Active.Set(Source, value: false);
					try
					{
						world.Engine.Hide(Source);
					}
					catch (Exception error2)
					{
						routineErrors.Add(error2);
					}
				}
				if (restore && OwnsUi)
				{
					Run editing = CanvasMessages.editing;
					CanvasMessages.editing = this;
					try
					{
						if (OwnsUi)
						{
							try
							{
								world.Engine.NavigationSet(navigation);
							}
							catch (Exception error3)
							{
								routineErrors.Add(error3);
							}
						}
						if (OwnsUi)
						{
							try
							{
								world.Engine.MouseSet(mouse);
							}
							catch (Exception error4)
							{
								routineErrors.Add(error4);
							}
						}
						if (OwnsUi)
						{
							try
							{
								world.Engine.SelectionSet(selected);
							}
							catch (Exception error5)
							{
								routineErrors.Add(error5);
							}
						}
					}
					finally
					{
						CanvasMessages.editing = editing;
					}
				}
				if (restore && BodyCurrent && OwnsSource && world.InputRevision[Player.Index] == inputRevision && HeroController.ControlVersion == control)
				{
					Session.Input.acceptingInput = accepting;
				}
				if (world.Current == this)
				{
					world.Current = null;
				}
				Session.Trace?.Record("canvas-message", "closed generation=" + generation + " restore=" + restore + " confirmed=" + delivered, Player.Index + 1);
				routineErrors.Throw("Native message cleanup failed.");
			}
		}
	}

	internal readonly struct Scope : IDisposable
	{
		private readonly NativeContext.Lease context;

		private readonly Run? previous;

		internal readonly Run? Run;

		internal Scope(Run run)
		{
			Run = run;
			previous = editing;
			context = run.Session.Context.Enter(run.Player);
			editing = run;
		}

		public void Dispose()
		{
			try
			{
				context.Dispose();
			}
			finally
			{
				if (Run != null)
				{
					editing = previous;
				}
			}
		}
	}

	private static readonly ConditionalWeakTable<LocalSession, World> worlds = new ConditionalWeakTable<LocalSession, World>();

	private static readonly ConditionalWeakTable<GenericMessageCanvas, Run> runs = new ConditionalWeakTable<GenericMessageCanvas, Run>();

	private static readonly FieldAccess.InstanceField<GenericMessageCanvas, Action?> Callback = FieldAccess.Instance<GenericMessageCanvas, Action>("okButtonCallback");

	private static readonly FieldAccess.InstanceField<GenericMessageCanvas, bool> Active = FieldAccess.Instance<GenericMessageCanvas, bool>("isActive");

	[ThreadStatic]
	private static Run? editing;

	internal static void UseBackend(LocalSession session, CanvasBackend backend)
	{
		worlds.GetOrCreateValue(session).Engine = backend;
	}

	internal static Run? Begin(LocalSession session, GenericMessageCanvas source, Action? onOk)
	{
		PlayerSlot playerSlot = (session.Context.IsTargetSelection ? session.Primary : (session.Context.Current ?? session.Primary));
		if (!session.IsCurrent(playerSlot))
		{
			return null;
		}
		World orCreateValue = worlds.GetOrCreateValue(session);
		orCreateValue.Current?.Close(restore: true);
		if (orCreateValue.Current != null)
		{
			return null;
		}
		orCreateValue.Revision++;
		Run run = new Run(session, playerSlot, source, onOk, orCreateValue);
		runs.Remove(source);
		runs.Add(source, run);
		orCreateValue.Current = run;
		try
		{
			orCreateValue.Engine.Track(source);
			session.Trace?.Record("canvas-message", "opened generation=" + playerSlot.Handle.Generation + " world=" + orCreateValue.Epoch + " ui=" + orCreateValue.Revision, playerSlot.Index + 1);
			return run;
		}
		catch (Exception original)
		{
			try
			{
				run.Close(restore: true);
			}
			catch (Exception cleanup)
			{
				throw RoutineErrors.Join("Native message preparation and cleanup failed.", original, cleanup);
			}
			throw;
		}
	}

	internal static void UnownedShow(GenericMessageCanvas source)
	{
		if (runs.TryGetValue(source, out Run value))
		{
			value.Close(restore: false);
		}
		runs.Remove(source);
	}

	internal static Action Bind(Action native, GenericMessageCanvas source)
	{
		if (!runs.TryGetValue(source, out Run value) || !value.Live)
		{
			return native;
		}
		return value.Confirm;
	}

	internal static bool Click(GenericMessageCanvas source)
	{
		LocalSession? active = LocalSession.Active;
		if (active == null || !active.Bound || !runs.TryGetValue(source, out Run value))
		{
			return true;
		}
		value.Confirm();
		return false;
	}

	internal static bool Hiding(GenericMessageCanvas source)
	{
		if (editing != null && (object)editing.Source == source)
		{
			return true;
		}
		if (runs.TryGetValue(source, out Run value))
		{
			value.Close(restore: true);
		}
		return true;
	}

	internal static void Disabled(GenericMessageCanvas source)
	{
		if (runs.TryGetValue(source, out Run value))
		{
			value.Close(restore: true);
		}
	}

	internal static void UiChanged(LocalSession? session)
	{
		if (session != null && worlds.TryGetValue(session, out World value) && (editing == null || editing.Session != session || !editing.OwnsUi))
		{
			value.Revision++;
		}
	}

	internal static void InputChanged(LocalSession? session, string method)
	{
		if (session != null && worlds.TryGetValue(session, out World value) && (!(method == "StartUIInput") || editing == null || editing.Session != session || !editing.NativeStart()))
		{
			value.Revision++;
			PlayerSlot playerSlot = (session.Context.IsTargetSelection ? session.Primary : (session.Context.Current ?? session.Primary));
			value.InputRevision[playerSlot.Index]++;
		}
	}

	internal static PlayerSlot? ForModule(LocalSession? session, HollowKnightInputModule module)
	{
		if (session != null && worlds.TryGetValue(session, out World value))
		{
			Run current = value.Current;
			if (current != null && current.Available && current.OwnsUi && (object)current.Module == module)
			{
				return current.Player;
			}
		}
		return null;
	}

	internal static Scope EnterModule(LocalSession? session, HollowKnightInputModule module)
	{
		if (ForModule(session, module) != null && worlds.TryGetValue(session, out World value))
		{
			return new Scope(value.Current);
		}
		return default;
	}

	internal static void Tick(LocalSession session)
	{
		if (worlds.TryGetValue(session, out World value))
		{
			Run current = value.Current;
			if (current != null && !current.Available)
			{
				current.Close(restore: true);
			}
		}
	}

	internal static void Retire(LocalSession session, PlayerSlot player)
	{
		if (worlds.TryGetValue(session, out World value))
		{
			Run current = value.Current;
			if (current != null && current.Player == player)
			{
				current.Close(restore: true);
			}
		}
	}

	internal static void WorldChanged(LocalSession session)
	{
		if (worlds.TryGetValue(session, out World value))
		{
			try
			{
				value.Current?.Close(restore: false);
			}
			finally
			{
				value.Epoch++;
				value.Revision++;
				value.Current = null;
			}
		}
	}
}
