using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HutongGames.PlayMaker;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal static class MenuWindows
{
	internal sealed class Backend
	{
		internal Func<Component, IEnumerable<object>> Readers = NativeReaders;

		internal Func<Component, bool> Alive = (Component c) => c;

		internal Action<LocalSession, Component> Prepare = (LocalSession s, Component c) =>
		{
			s.PrepareInventory(c.gameObject);
		};

		internal Func<Type, YesNoBox?> Question = (Type t) => FieldAccess.Field(t, "_instance").GetValue(null) as YesNoBox;

		internal Action<Component> Close = NativeAbandon;
	}

	internal sealed class World
	{
		internal readonly Backend Backend;

		internal readonly List<Run> Runs = new List<Run>();

		internal long Epoch;

		internal World(Backend backend)
		{
			Backend = backend;
		}
	}

	internal sealed class Run
	{
		internal readonly LocalSession Session;

		internal readonly PlayerSlot Player;

		internal readonly Component Source;

		private readonly World world;

		private readonly ActorPreparation identity;

		private readonly long epoch;

		private readonly Func<bool>? witness;

		private readonly Action<Exception>? failed;

		private readonly FsmStateAction? action;

		private readonly FsmState? state;

		private bool abandoned;

		private bool answered;

		private readonly HashSet<string> rejected = new HashSet<string>();

		private readonly long generation;

		internal bool Closing;

		internal bool Opening;

		internal bool BodyCurrent
		{
			get
			{
				if (epoch == world.Epoch && LocalSession.Active == Session && Session.Bound && identity.Current && Readers.TryGetValue(Source, out Run value))
				{
					return value == this;
				}
				return false;
			}
		}

		internal bool PlaybackCurrent
		{
			get
			{
				if (BodyCurrent)
				{
					return !abandoned;
				}
				return false;
			}
		}

		private bool OriginCurrent
		{
			get
			{
				if (!abandoned && BodyCurrent && world.Backend.Alive(Source))
				{
					Func<bool>? func = witness;
					if (func == null || func())
					{
						if (action != null)
						{
							if (action.State == state)
							{
								return action.Fsm?.ActiveState == state;
							}
							return false;
						}
						return true;
					}
				}
				return false;
			}
		}

		internal bool Available
		{
			get
			{
				if (OriginCurrent && Player.Requested && Player.Ready && Player.Connected && !Player.Down && !Player.Suspended)
				{
					return Player.Error.Length == 0;
				}
				return false;
			}
		}

		internal bool InputAllowed
		{
			get
			{
				if (Available && !Closing)
				{
					return !answered;
				}
				return false;
			}
		}

		internal Run(LocalSession s, PlayerSlot p, Component source, World world, Func<bool>? witness, Action<Exception>? failed)
		{
			Session = s;
			Player = p;
			Source = source;
			this.world = world;
			identity = new ActorPreparation(s, p);
			epoch = world.Epoch;
			this.witness = witness;
			this.failed = failed;
			generation = p.Handle.Generation;
			action = ((FsmOrigins.ExecutingAction is YesNoAction yesNoAction) ? yesNoAction : null);
			state = action?.State;
		}

		internal void Bind()
		{
			int num = 0;
			foreach (object item in world.Backend.Readers(Source))
			{
				Readers.Remove(item);
				Readers.Add(item, this);
				num++;
			}
			Readers.Remove(Source);
			Readers.Add(Source, this);
			world.Backend.Prepare(Session, Source);
			Session.Trace?.Record("menu-window", "bind type=" + Source.GetType().Name + " readers=" + num + " generation=" + Player.Handle.Generation + " epoch=" + epoch, Player.Index + 1);
		}

		internal Scope Enter()
		{
			return new Scope(this);
		}

		internal Action? Once(Action? callback)
		{
			if (callback == null)
			{
				return null;
			}
			bool used = false;
			return () =>
			{
				if (used || !Available)
				{
					Reject("callback");
					return;
				}
				used = true;
				using (Enter())
				{
					try
					{
						callback();
					}
					catch (Exception error)
					{
						Fail(error);
						throw;
					}
				}
			};
		}

		internal Action? Answer(Action? callback)
		{
			return () =>
			{
				if (answered || !Available)
				{
					Reject("answer");
					return;
				}
				answered = true;
				Closing = true;
				Session.Trace?.Record("menu-window", "answer type=" + Source.GetType().Name + " generation=" + Player.Handle.Generation, Player.Index + 1);
				using (Enter())
				{
					try
					{
						callback?.Invoke();
					}
					catch (Exception error)
					{
						Fail(error);
						throw;
					}
				}
			};
		}

		internal Action<bool> Cleanup(Action<bool> callback)
		{
			bool used = false;
			return (bool value) =>
			{
				if (used || !BodyCurrent)
				{
					Reject("close-fade");
					return;
				}
				used = true;
				using (Enter())
				{
					callback(value);
				}
			};
		}

		internal void Reject(string phase)
		{
			if (rejected.Add(phase))
			{
				Session.Trace?.Record("menu-window", "rejected phase=" + phase + " type=" + Source.GetType().Name + " capturedGeneration=" + generation + " currentGeneration=" + Player.Handle.Generation + " epoch=" + epoch + " worldEpoch=" + world.Epoch + " bodyCurrent=" + BodyCurrent + " abandoned=" + abandoned + " closing=" + Closing + " answered=" + answered + " requested=" + Player.Requested + " ready=" + Player.Ready + " down=" + Player.Down + " connected=" + Player.Connected + " inventoryVersion=" + Session.Inventory.Version + " requestVersion=" + (Session.InteractionRouting?.Version ?? 0) + " originAction=" + (action?.GetType().Name ?? "native") + " originState=" + (state?.Name ?? "none"), Player.Index + 1);
			}
		}

		internal void Finish()
		{
			Closing = true;
			world.Runs.Remove(this);
		}

		internal void Fail(Exception error)
		{
			if (!abandoned && BodyCurrent)
			{
				Session.Trace?.Record("menu-window", "callback failure type=" + Source.GetType().Name + " generation=" + Player.Handle.Generation + " error=" + error, Player.Index + 1);
				Exception ex = null;
				try
				{
					Abandon(close: true);
				}
				catch (Exception ex2)
				{
					ex = ex2;
				}
				try
				{
					failed?.Invoke(error);
				}
				catch (Exception ex3)
				{
					ex = ((ex == null) ? ex3 : RoutineErrors.Join("Menu cleanup failed", ex, ex3));
				}
				if (ex != null)
				{
					throw RoutineErrors.Join("Menu callback and cleanup failed", error, ex);
				}
			}
		}

		internal void Cancel(string reason)
		{
			if (abandoned)
			{
				return;
			}
			if (!BodyCurrent)
			{
				Abandon(close: false);
				return;
			}
			Session.Trace?.Record("menu-window", "cancel reason=" + reason + " type=" + Source.GetType().Name + " generation=" + generation, Player.Index + 1);
			RoutineErrors routineErrors = default;
			try
			{
				Abandon(close: true);
			}
			catch (Exception error)
			{
				routineErrors.Add(error);
			}
			try
			{
				failed?.Invoke(new OperationCanceledException(reason));
			}
			catch (Exception error2)
			{
				routineErrors.Add(error2);
			}
			routineErrors.Throw("Menu cancellation cleanup failed.");
		}

		internal void Abandon(bool close)
		{
			if (abandoned)
			{
				return;
			}
			bool bodyCurrent = BodyCurrent;
			abandoned = true;
			Closing = true;
			try
			{
				if (close & bodyCurrent)
				{
					using (Enter())
					{
						world.Backend.Close(Source);
						return;
					}
				}
			}
			finally
			{
				world.Runs.Remove(this);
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
			previous = executing;
			context = run.Session.Context.Enter(run.Player);
			executing = run;
		}

		public void Dispose()
		{
			if (Run == null)
			{
				return;
			}
			try
			{
				context.Dispose();
			}
			finally
			{
				executing = previous;
			}
		}
	}

	private static readonly ConditionalWeakTable<LocalSession, World> Worlds = new ConditionalWeakTable<LocalSession, World>();

	private static readonly ConditionalWeakTable<object, Run> Readers = new ConditionalWeakTable<object, Run>();

	[ThreadStatic]
	private static Run? executing;

	private static readonly FieldAccess.InstanceField<YesNoBox, bool> Selected = FieldAccess.Instance<YesNoBox, bool>("selectedState");

	internal static Run? Current
	{
		get
		{
			Run? run = executing;
			if (run == null || !run.BodyCurrent)
			{
				return null;
			}
			return executing;
		}
	}

	internal static void Configure(LocalSession s, Backend backend)
	{
		Worlds.Remove(s);
		Worlds.Add(s, new World(backend));
	}

	private static World Get(LocalSession s)
	{
		return Worlds.GetValue(s, (LocalSession _) => new World(new Backend()));
	}

	internal static Run? Begin(LocalSession s, Component source)
	{
		if (!s.Bound || !s.NativeStateCurrent || s.Context.IsTargetSelection)
		{
			return null;
		}
		Run current = Current;
		if (current != null && current.Opening && (object)current.Source == source)
		{
			return current;
		}
		PlayerSlot p = s.Context.Current ?? s.Primary;
		if (!p.Requested || !p.Ready || !s.IsCurrent(p))
		{
			return null;
		}
		Func<bool> witness = s.InteractionRouting?.MenuWitness(p);
		Action<Exception> failed = s.InteractionRouting?.MenuFailure(p);
		if (s.Inventory.Owner == p)
		{
			long version = s.Inventory.Version;
			witness = () => s.Inventory.Version == version && s.Inventory.Owner == p;
			failed = (Exception _) =>
			{
				if (s.Inventory.Version == version && s.Inventory.Owner == p)
				{
					s.Inventory.RequestClose();
				}
			};
		}
		World world = Get(s);
		Run run = new Run(s, p, source, world, witness, failed);
		if (Readers.TryGetValue(source, out Run value))
		{
			value.Abandon(close: true);
		}
		Readers.Remove(source);
		Readers.Add(source, run);
		world.Runs.Add(run);
		try
		{
			run.Bind();
			return run;
		}
		catch (Exception error)
		{
			run.Fail(error);
			throw;
		}
	}

	internal static YesNoBox? Question(LocalSession s, Type type)
	{
		return Get(s).Backend.Question(type);
	}

	internal static void ResetSelection(YesNoBox box)
	{
		Selected.Set(box, value: false);
	}

	private static bool Find(object target, out Run run)
	{
		if (!Readers.TryGetValue(target, out run))
		{
			if (target is Fsm fsm)
			{
				object owner = fsm.Owner;
				if (owner != null)
				{
					return Readers.TryGetValue(owner, out run);
				}
			}
			return false;
		}
		return true;
	}

	internal static Run? For(LocalSession s, object target)
	{
		if (!s.Bound || !Find(target, out Run run) || run.Session != s || !run.BodyCurrent)
		{
			return null;
		}
		return run;
	}

	internal static bool TryOwner(LocalSession s, object target, out PlayerSlot? owner)
	{
		owner = null;
		if (!s.Bound || !Find(target, out Run run))
		{
			return false;
		}
		if (run.Session == s && run.BodyCurrent)
		{
			owner = run.Player;
		}
		return true;
	}

	internal static bool Allows(LocalSession s, object target)
	{
		if (s.Bound && Find(target, out Run run))
		{
			if (run.Session == s)
			{
				return run.InputAllowed;
			}
			return false;
		}
		return true;
	}

	internal static bool InputFor(LocalSession s, PlayerSlot p)
	{
		foreach (Run run in Get(s).Runs)
		{
			if (run.Player == p && run.InputAllowed)
			{
				return true;
			}
		}
		return false;
	}

	internal static Scope Enter(LocalSession s, object target)
	{
		return For(s, target)?.Enter() ?? default(Scope);
	}

	internal static void Tick(LocalSession s)
	{
		Run[] array = Get(s).Runs.ToArray();
		foreach (Run run in array)
		{
			if (!run.Available)
			{
				run.Cancel("owner or origin unavailable");
			}
		}
	}

	internal static void Retire(LocalSession s, PlayerSlot p)
	{
		Run[] array = Get(s).Runs.ToArray();
		foreach (Run run in array)
		{
			if (run.Player == p)
			{
				run.Cancel("actor retiring");
			}
		}
	}

	internal static void WorldChanged(LocalSession s)
	{
		World world = Get(s);
		try
		{
			Run[] array = world.Runs.ToArray();
			for (int i = 0; i < array.Length; i++)
			{
				array[i].Abandon(close: true);
			}
		}
		finally
		{
			world.Epoch++;
			world.Runs.Clear();
		}
	}

	internal static Func<T, CurrencyCounterBase.StateEvents, bool> Counter<T>(Func<T, CurrencyCounterBase.StateEvents, bool> callback)
	{
		Run run = Current;
		if (run == null)
		{
			return callback;
		}
		bool done = false;
		bool busy = false;
		return (T value, CurrencyCounterBase.StateEvents state) =>
		{
			if (done || !run.Available)
			{
				run.Reject("counter");
				return true;
			}
			if (busy)
			{
				return false;
			}
			busy = true;
			using (run.Enter())
			{
				try
				{
					done = callback(value, state);
					return done;
				}
				catch (Exception error)
				{
					done = true;
					run.Fail(error);
					throw;
				}
				finally
				{
					busy = false;
				}
			}
		};
	}

	private static IEnumerable<object> NativeReaders(Component source)
	{
		HashSet<object> seen = new HashSet<object>(ReferenceComparer<object>.Instance);
		List<Component> list = new List<Component> { source };
		if (source is YesNoBox)
		{
			string[] array = new string[3] { "pane", "uiList", "yesButton" };
			foreach (string name in array)
			{
				if (FieldAccess.Field(typeof(YesNoBox), name).GetValue(source) is Component component && (bool)component)
				{
					list.Add(component);
				}
			}
		}
		foreach (Component root in list)
		{
			if (seen.Add(root))
			{
				yield return root;
			}
			if (seen.Add(root.gameObject))
			{
				yield return root.gameObject;
			}
			Component[] componentsInChildren = root.GetComponentsInChildren<Component>(includeInactive: true);
			foreach (Component c in componentsInChildren)
			{
				if (seen.Add(c))
				{
					yield return c;
				}
				if (c is PlayMakerFSM playMakerFSM && seen.Add(playMakerFSM.Fsm))
				{
					yield return playMakerFSM.Fsm;
				}
				if (!(c is UISelectionList obj) || !(FieldAccess.Field(typeof(UISelectionList), "listItems").GetValue(obj) is IEnumerable enumerable))
				{
					continue;
				}
				foreach (object item in enumerable)
				{
					if (item != null && seen.Add(item))
					{
						yield return item;
					}
				}
			}
		}
	}

	private static void NativeAbandon(Component source)
	{
		if (!source)
		{
			return;
		}
		if (source is YesNoBox obj)
		{
			FieldAccess.OpenMethod<Action<YesNoBox>>(typeof(YesNoBox), "Clear", Array.Empty<Type>())(obj);
			if (FieldAccess.Field(typeof(YesNoBox), "pane").GetValue(obj) is InventoryPaneStandalone inventoryPaneStandalone && (bool)inventoryPaneStandalone)
			{
				FieldAccess.OpenMethod<Action<InventoryPaneStandalone>>(typeof(InventoryPaneStandalone), "StopOpenAnim", Array.Empty<Type>())(inventoryPaneStandalone);
				FieldAccess.OpenMethod<Action<InventoryPaneStandalone>>(typeof(InventoryPaneStandalone), "StopCloseAnim", Array.Empty<Type>())(inventoryPaneStandalone);
				inventoryPaneStandalone.gameObject.SetActive(value: false);
			}
		}
		else if (source is MapMarkerMenu mapMarkerMenu)
		{
			mapMarkerMenu.Close();
		}
	}
}
