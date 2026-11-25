using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

internal static class NativeCinematics
{
	internal sealed class Run
	{
		internal readonly object Source;

		internal LocalSession? Session;

		internal TransitionLifetimes.Activation? Owner;

		internal bool Begun;

		internal bool Ended;

		internal bool ObservedStart;

		private readonly Dictionary<GameCameras, object> keys = new Dictionary<GameCameras, object>(ReferenceComparer<GameCameras>.Instance);

		internal object Key(GameCameras camera)
		{
			if (!keys.TryGetValue(camera, out object value))
			{
				value = new object();
				keys.Add(camera, value);
			}
			return value;
		}

		internal Run(object source)
		{
			Source = source;
			Session = LocalSession.Active;
			Owner = TransitionLifetimes.CinematicOrigin();
		}
	}

	private sealed class SourceState
	{
		internal Run? Current;
	}

	private sealed class Lease
	{
		internal readonly GameCameras Camera;

		internal readonly Run? Run;

		internal TransitionLifetimes.Activation? Owner;

		internal Lease(GameCameras camera, TransitionLifetimes.Activation? owner, Run? run = null)
		{
			Camera = camera;
			Owner = owner;
			Run = run;
		}
	}

	private sealed class Journal
	{
		internal readonly Dictionary<object, Lease> Active = new Dictionary<object, Lease>(ReferenceComparer<object>.Instance);

		internal readonly Dictionary<GameCameras, object> Baselines = new Dictionary<GameCameras, object>(ReferenceComparer<GameCameras>.Instance);

		internal readonly CinematicBackend Engine = new CinematicBackend();

		internal bool Any(GameCameras camera)
		{
			foreach (Lease value in Active.Values)
			{
				if ((object)value.Camera == camera)
				{
					return true;
				}
			}
			return false;
		}

		internal void RemoveBaseline(GameCameras camera)
		{
			if (Baselines.TryGetValue(camera, out object value))
			{
				Active.Remove(value);
				Baselines.Remove(camera);
			}
		}
	}

	internal sealed class EmissionScope : IDisposable
	{
		private readonly Run? previous;

		private readonly bool finish;

		private bool disposed;

		internal EmissionScope(Run? run, bool finish = false)
		{
			this.finish = finish;
			previous = (finish ? finishing : executing);
			if (finish)
			{
				finishing = run;
			}
			else
			{
				executing = run;
			}
		}

		public void Dispose()
		{
			if (!disposed)
			{
				disposed = true;
				if (finish)
				{
					finishing = previous;
				}
				else
				{
					executing = previous;
				}
			}
		}
	}

	internal sealed class CallScope : IDisposable
	{
		internal readonly GameCameras Camera;

		internal readonly bool Beginning;

		internal readonly bool Before;

		internal readonly Run? Run;

		internal readonly LocalSession? Session;

		internal readonly TransitionLifetimes.Activation? Owner;

		internal bool Seen;

		internal readonly bool EndAllowed = true;

		internal readonly bool ClosingKnown;

		internal readonly CallScope? Previous;

		private bool disposed;

		internal CallScope(GameCameras camera, bool beginning)
		{
			Camera = camera;
			Beginning = beginning;
			Before = camera.IsInCinematic;
			Run = executing;
			executing = null;
			Session = LocalSession.Active;
			Owner = ((Run == null) ? TransitionLifetimes.CinematicOrigin() : ((!Run.Ended && Run.Session == Session) ? Run.Owner : null));
			Previous = operation;
			if (!beginning && (object)Session?.Manager != null)
			{
				journals.TryGetValue(Session.Manager, out Journal value);
				object key = ((Run == null) ? camera : Run.Key(camera));
				if (Run != null && !CinematicRestoration.Resetting(Session) && !CinematicRestoration.Valid(Run))
				{
					EndAllowed = false;
				}
				else if (Run != null && (object)Run.Session?.Manager != Session.Manager && (value == null || !value.Active.ContainsKey(key)))
				{
					EndAllowed = false;
				}
				else if (value != null)
				{
					if (value.Active.TryGetValue(key, out Lease value2) && (object)value2.Camera == camera)
					{
						value.Active.Remove(key);
						ClosingKnown = true;
					}
					else if (Run == null || !Run.Begun)
					{
						ClosingKnown = value.Baselines.ContainsKey(camera);
						value.RemoveBaseline(camera);
					}
					if (Run != null)
					{
						Run.Ended = true;
					}
					EndAllowed = !value.Any(camera);
				}
			}
			operation = this;
		}

		public void Dispose()
		{
			if (!disposed)
			{
				disposed = true;
				operation = Previous;
				if (Session != null)
				{
					CinematicRestoration.Flush(Session);
				}
			}
		}
	}

	private static readonly ConditionalWeakTable<GameManager, Journal> journals = new ConditionalWeakTable<GameManager, Journal>();

	private static readonly ConditionalWeakTable<IEnumerator, Run> routines = new ConditionalWeakTable<IEnumerator, Run>();

	private static readonly ConditionalWeakTable<object, SourceState> sources = new ConditionalWeakTable<object, SourceState>();

	private static readonly FieldAccess.InstanceField<CinematicPlayer, int> Trigger = FieldAccess.Instance<CinematicPlayer, int>("playTrigger");

	[ThreadStatic]
	private static Run? executing;

	[ThreadStatic]
	private static Run? finishing;

	[ThreadStatic]
	private static CallScope? operation;

	internal static bool InCall => operation != null;

	internal static void Start(object source, IEnumerator routine, bool finishing = false)
	{
		SourceState value = sources.GetValue(source, (object _) => new SourceState());
		Run run;
		if (!finishing)
		{
			run = new Run(source)
			{
				ObservedStart = true
			};
		}
		else
		{
			SourceState sourceState = value;
			run = sourceState.Current;
			if (run == null)
			{
				Run run2 = new Run(source)
				{
					Owner = null
				};
				Run run3 = run2;
				sourceState.Current = run2;
				run = run3;
			}
		}
		Run run4 = run;
		if (!finishing)
		{
			Run previous = value.Current;
			value.Current = run4;
			if (previous != null)
			{
				GameManager gameManager = previous.Session?.Manager;
				if ((object)gameManager != null && journals.TryGetValue(gameManager, out Journal value2))
				{
					KeyValuePair<object, Lease>[] array = value2.Active.Where((KeyValuePair<object, Lease> p) => p.Value.Run == previous).ToArray();
					for (int num = 0; num < array.Length; num++)
					{
						KeyValuePair<object, Lease> keyValuePair = array[num];
						value2.Active.Remove(keyValuePair.Key);
						GameCameras camera = keyValuePair.Value.Camera;
						value2.Active[run4.Key(camera)] = new Lease(camera, run4.Owner, run4);
					}
					previous.Ended = true;
					CinematicRestoration.Replaced(previous);
				}
			}
		}
		routines.Remove(routine);
		routines.Add(routine, run4);
		CinematicRestoration.Created(run4);
	}

	internal static Run RunFor(IEnumerator routine)
	{
		if (routines.TryGetValue(routine, out Run value))
		{
			return value;
		}
		object value2 = FieldAccess.Field(routine.GetType(), "<>4__this").GetValue(routine);
		value = new Run(value2)
		{
			Owner = null
		};
		routines.Add(routine, value);
		SourceState value3 = sources.GetValue(value2, (object _) => new SourceState());
		if (value3.Current == null)
		{
			value3.Current = value;
		}
		CinematicRestoration.Created(value);
		return value;
	}

	internal static bool Current(Run run)
	{
		if (sources.TryGetValue(run.Source, out SourceState value))
		{
			return value.Current == run;
		}
		return false;
	}

	internal static EmissionScope Enter(IEnumerator routine)
	{
		return new EmissionScope(RunFor(routine));
	}

	internal static Run FinishRun(CinematicPlayer source)
	{
		Run run = finishing;
		if (run != null && run.Source == source)
		{
			return run;
		}
		SourceState value = sources.GetValue(source, (object _) => new SourceState());
		Run run2 = value.Current;
		if (run2 == null)
		{
			Run run3 = new Run(source)
			{
				Owner = null
			};
			Run run4 = run3;
			value.Current = run3;
			run2 = run4;
		}
		return run2;
	}

	internal static EmissionScope Finish(CinematicPlayer source)
	{
		Run run = FinishRun(source);
		CinematicRestoration.Finishing(run);
		return new EmissionScope(run, finish: true);
	}

	internal static CinematicBackend Engine(LocalSession session)
	{
		return journals.GetValue(session.Manager, (GameManager _) => new Journal()).Engine;
	}

	internal static void FromIterator(GameCameras camera, IEnumerator iterator, bool begin)
	{
		using (Enter(iterator))
		{
			Invoke(camera, begin);
		}
	}

	internal static void FromSource(GameCameras camera, CinematicPlayer source)
	{
		Run run = finishing;
		if (run == null || run.Source != source)
		{
			SourceState value = sources.GetValue(source, (object _) => new SourceState());
			Run run2 = value.Current;
			if (run2 == null)
			{
				Run run3 = new Run(source)
				{
					Owner = null
				};
				Run run4 = run3;
				value.Current = run3;
				run2 = run4;
			}
			run = run2;
		}
		using (new EmissionScope(run))
		{
			Invoke(camera, begin: false);
		}
	}

	private static void Invoke(GameCameras camera, bool begin)
	{
		LocalSession active = LocalSession.Active;
		if ((object)active?.Manager == null)
		{
			if (begin)
			{
				camera.OnCinematicBegin();
			}
			else
			{
				camera.OnCinematicEnd();
			}
		}
		else
		{
			Engine(active).Invoke(camera, begin);
		}
	}

	internal static void Triggered(CinematicPlayer source)
	{
		if (Trigger.Get(source) != 2 || !sources.TryGetValue(source, out SourceState value))
		{
			return;
		}
		Run current = value.Current;
		if (current != null && !current.Begun && !current.Ended)
		{
			if (current.Session == null)
			{
				current.Session = LocalSession.Active;
			}
			if (current.Session == LocalSession.Active)
			{
				current.Owner = TransitionLifetimes.CinematicOrigin();
			}
		}
	}

	internal static CallScope Call(GameCameras camera, bool beginning)
	{
		return new CallScope(camera, beginning);
	}

	internal static bool CanSet(GameCameras camera, bool value)
	{
		CallScope callScope = operation;
		if (!value && callScope != null && !callScope.Beginning && (object)callScope.Camera == camera && (object)callScope.Session?.Manager != null && journals.TryGetValue(callScope.Session.Manager, out Journal value2))
		{
			return !value2.Any(camera);
		}
		return true;
	}

	internal static void FlagChanged(GameCameras camera, bool value, bool original)
	{
		LocalSession active = LocalSession.Active;
		if (!original || (object)active?.Manager == null || camera.IsInCinematic != value)
		{
			return;
		}
		Journal value2 = journals.GetValue(active.Manager, (GameManager _) => new Journal());
		CallScope callScope = operation;
		if (callScope != null && !callScope.Seen && callScope.Beginning == value && (object)callScope.Camera == camera && callScope.Session == active)
		{
			callScope.Seen = true;
			if (value)
			{
				bool flag = callScope.Previous != null && !callScope.Previous.Beginning && callScope.Previous.ClosingKnown && callScope.Previous.EndAllowed && (object)callScope.Previous.Camera == camera;
				if (callScope.Before && !flag && !value2.Any(camera))
				{
					object obj = new object();
					value2.Baselines[camera] = obj;
					value2.Active[obj] = new Lease(camera, null);
				}
				Run run = callScope.Run;
				object key = ((run == null) ? camera : run.Key(camera));
				value2.Active[key] = new Lease(camera, callScope.Owner, run);
				if (run != null)
				{
					run.Begun = true;
					CinematicRestoration.Begin(run);
				}
			}
			return;
		}
		foreach (Lease value3 in value2.Active.Values)
		{
			if ((object)value3.Camera == camera)
			{
				value3.Owner = null;
			}
		}
		if (value)
		{
			value2.Active[camera] = new Lease(camera, null);
			return;
		}
		object[] array = (from p in value2.Active
			where (object)p.Value.Camera == camera
			select p.Key).ToArray();
		foreach (object key2 in array)
		{
			value2.Active.Remove(key2);
		}
		value2.RemoveBaseline(camera);
	}

	internal static bool Any(LocalSession session)
	{
		if ((object)session.Manager != null && journals.TryGetValue(session.Manager, out Journal value))
		{
			return value.Active.Count != 0;
		}
		return false;
	}

	internal static bool Blocks(LocalSession session, TransitionLifetimes.Activation? allowed, bool native, GameCameras? target = null)
	{
		if ((object)session.Manager == null || !journals.TryGetValue(session.Manager, out Journal value) || value.Active.Count == 0)
		{
			return native;
		}
		if (native && ((object)target == null || !value.Any(target)))
		{
			return true;
		}
		if (allowed == null || !TransitionLifetimes.CinematicOwnerCurrent(allowed, session))
		{
			return true;
		}
		foreach (Lease value2 in value.Active.Values)
		{
			if (value2.Owner != allowed)
			{
				return true;
			}
		}
		return false;
	}

	internal static void Release(Run run)
	{
		LocalSession session = run.Session;
		if ((object)session?.Manager == null || LocalSession.Active != session || !journals.TryGetValue(session.Manager, out Journal value))
		{
			return;
		}
		GameCameras[] array = (from x in value.Active.Values
			where x.Run == run
			select x.Camera).Distinct(ReferenceComparer<GameCameras>.Instance).ToArray();
		foreach (GameCameras camera in array)
		{
			using (new EmissionScope(run))
			{
				Invoke(camera, begin: false);
			}
		}
	}

	internal static void ReleaseWorld(LocalSession session)
	{
		if ((object)session.Manager != null && journals.TryGetValue(session.Manager, out Journal value))
		{
			Run[] array = (from x in value.Active.Values
				select x.Run into x
				where x != null
				select x).Distinct().ToArray();
			for (int num = 0; num < array.Length; num++)
			{
				Release(array[num]);
			}
		}
	}

	internal static void CameraDestroyed(GameCameras camera)
	{
		LocalSession active = LocalSession.Active;
		if ((object)active?.Manager != null && journals.TryGetValue(active.Manager, out Journal value))
		{
			object[] array = (from p in value.Active
				where (object)p.Value.Camera == camera
				select p.Key).ToArray();
			foreach (object key in array)
			{
				value.Active.Remove(key);
			}
			value.Baselines.Remove(camera);
			CinematicRestoration.Flush(active);
		}
	}
}
