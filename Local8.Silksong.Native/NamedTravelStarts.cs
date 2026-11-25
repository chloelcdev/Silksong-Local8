using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Local8.Silksong.Native;

internal static class NamedTravelStarts
{
	internal sealed class Group
	{
		private readonly HashSet<TravelCutsceneInputs.Run> runs = new HashSet<TravelCutsceneInputs.Run>();

		internal void Add(TravelCutsceneInputs.Run run)
		{
			runs.Add(run);
		}

		internal void Remove(TravelCutsceneInputs.Run run)
		{
			runs.Remove(run);
		}

		internal TravelCutsceneInputs.Run? Unique(MonoBehaviour scheduler)
		{
			if (runs.Count != 1)
			{
				return null;
			}
			foreach (TravelCutsceneInputs.Run run in runs)
			{
				if (run.KnownNamed && run.CanCancel(scheduler))
				{
					return run;
				}
			}
			return null;
		}

		internal void Disable()
		{
			List<Exception> list = null;
			TravelCutsceneInputs.Run[] array = runs.ToArray();
			foreach (TravelCutsceneInputs.Run run in array)
			{
				try
				{
					run.Cancel();
				}
				catch (Exception item)
				{
					(list ?? (list = new List<Exception>())).Add(item);
				}
			}
			if (list != null)
			{
				throw new AggregateException("Named travel cinematic cleanup failed.", list);
			}
		}
	}

	internal sealed class Ticket
	{
		internal readonly FastTravelCutscene Host;

		internal TravelCutsceneInputs.Run? Run;

		private bool ambiguous;

		internal Ticket(FastTravelCutscene host)
		{
			Host = host;
		}

		internal void Capture(TravelCutsceneInputs.Run run)
		{
			run.Named = true;
			if (ambiguous)
			{
				run.KnownNamed = false;
			}
			else if (Run == null)
			{
				Run = run;
				run.KnownNamed = true;
			}
			else if (Run != run)
			{
				Run.KnownNamed = false;
				run.KnownNamed = false;
				Run = null;
				ambiguous = true;
			}
		}
	}

	internal readonly struct Scope
	{
		private readonly Ticket? previous;

		private readonly Ticket? ticket;

		private readonly bool entered;

		internal TravelCutsceneInputs.Run? Run => ticket?.Run;

		internal Scope(Ticket? previous, Ticket? ticket)
		{
			this.previous = previous;
			this.ticket = ticket;
			entered = true;
		}

		internal Exception? Finish(Exception? error)
		{
			if (!entered)
			{
				return error;
			}
			try
			{
				if (error != null)
				{
					try
					{
						ticket?.Run?.Cancel();
					}
					catch (Exception ex)
					{
						return new AggregateException("Named travel cinematic start cleanup failed.", error, ex);
					}
				}
				return error;
			}
			finally
			{
				invoking = previous;
			}
		}
	}

	private static readonly ConditionalWeakTable<FastTravelCutscene, Group> active = new ConditionalWeakTable<FastTravelCutscene, Group>();

	[ThreadStatic]
	private static Ticket? invoking;

	internal static Group Register(TravelCutsceneInputs.Run run)
	{
		Group value = active.GetValue(run.Host, (FastTravelCutscene _) => new Group());
		value.Add(run);
		return value;
	}

	internal static bool Capturing(FastTravelCutscene host)
	{
		return (object)invoking?.Host == host;
	}

	internal static void Capture(TravelCutsceneInputs.Run run)
	{
		if (Capturing(run.Host))
		{
			invoking.Capture(run);
		}
	}

	internal static TravelCutsceneInputs.Run? Stopping(MonoBehaviour scheduler, string? method)
	{
		if (!(method == "Start") || !(scheduler is FastTravelCutscene key) || !active.TryGetValue(key, out Group value))
		{
			return null;
		}
		return value.Unique(scheduler);
	}

	internal static void Disable(FastTravelCutscene host)
	{
		if (active.TryGetValue(host, out Group value))
		{
			value.Disable();
		}
	}

	internal static Scope Begin(MonoBehaviour host, string method, object? argument)
	{
		Ticket? previous = invoking;
		invoking = ((host is FastTravelCutscene host2 && method == "Start" && argument == null) ? new Ticket(host2) : null);
		return new Scope(previous, invoking);
	}
}
