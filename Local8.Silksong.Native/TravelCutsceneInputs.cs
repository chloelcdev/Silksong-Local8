using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class TravelCutsceneInputs
{
	internal sealed class HostState
	{
		internal Block? Current;
	}

	internal sealed class Run
	{
		internal readonly FastTravelCutscene Host;

		private Block? block;

		private MonoBehaviour scheduler;

		private bool completed;

		private NamedTravelStarts.Group? group;

		internal bool Named;

		internal bool KnownNamed;

		internal bool Cancelled { get; private set; }

		internal Run(FastTravelCutscene host)
		{
			Host = host;
			scheduler = host;
		}

		internal void Schedule(MonoBehaviour value)
		{
			if (!completed && !Cancelled)
			{
				scheduler = value;
			}
		}

		internal bool CanCancel(MonoBehaviour value)
		{
			if (!completed && !Cancelled)
			{
				return (object)scheduler == value;
			}
			return false;
		}

		private void Unregister()
		{
			NamedTravelStarts.Group? obj = group;
			group = null;
			obj?.Remove(this);
		}

		internal void Complete()
		{
			completed = true;
			Unregister();
		}

		internal void Cancel()
		{
			if (!completed)
			{
				Abort();
			}
		}

		internal Step Enter()
		{
			if (group == null && !completed && !Cancelled)
			{
				group = NamedTravelStarts.Register(this);
			}
			Run executing = TravelCutsceneInputs.executing;
			TravelCutsceneInputs.executing = this;
			return new Step(this, executing);
		}

		internal void Capture(Block value)
		{
			block = value;
		}

		internal void Forget(Block value)
		{
			if (block == value)
			{
				block = null;
			}
		}

		internal void Abort()
		{
			Cancelled = true;
			Unregister();
			Block? block = this.block;
			this.block = null;
			block?.Release();
		}
	}

	internal readonly struct Step
	{
		private readonly Run? run;

		private readonly Run? previous;

		internal Step(Run run, Run? previous)
		{
			this.run = run;
			this.previous = previous;
		}

		internal Exception? Finish(Exception? error)
		{
			if (run == null)
			{
				return error;
			}
			try
			{
				if (error != null)
				{
					try
					{
						run.Abort();
					}
					catch (Exception ex)
					{
						return new AggregateException("Travel cinematic step cleanup failed.", error, ex);
					}
				}
				return error;
			}
			finally
			{
				executing = previous;
			}
		}
	}

	internal sealed class Block
	{
		internal readonly FastTravelCutscene Host;

		internal readonly HeroController Hero;

		private readonly HostState state;

		private readonly TravelCutsceneInputs? owner;

		private readonly Run? run;

		private bool released;

		internal Block(FastTravelCutscene host, HostState state, HeroController hero, TravelCutsceneInputs? owner, Run? run)
		{
			Host = host;
			this.state = state;
			Hero = hero;
			this.owner = owner;
			this.run = run;
		}

		internal void Release()
		{
			if (!released)
			{
				released = true;
				if (state.Current == this)
				{
					state.Current = null;
				}
				run?.Forget(this);
				owner?.Forget(this);
				Hero.RemoveInputBlocker(Host);
			}
		}
	}

	private static readonly ConditionalWeakTable<FastTravelCutscene, HostState> hosts = new ConditionalWeakTable<FastTravelCutscene, HostState>();

	[ThreadStatic]
	private static Run? executing;

	private readonly PartyTransports transports;

	private readonly TransportBackend backend;

	private readonly HashSet<Block> blocks = new HashSet<Block>();

	private Block[] snapshot = Array.Empty<Block>();

	internal int Count => blocks.Count;

	internal TravelCutsceneInputs(PartyTransports transports, TransportBackend backend)
	{
		this.transports = transports;
		this.backend = backend;
	}

	internal static void Add(HeroController hero, object token)
	{
		if (!(token is FastTravelCutscene fastTravelCutscene))
		{
			hero.AddInputBlocker(token);
			return;
		}
		Run run = (((object)executing?.Host == fastTravelCutscene) ? executing : null);
		if (run != null && run.Cancelled)
		{
			return;
		}
		HostState value = hosts.GetValue(fastTravelCutscene, (FastTravelCutscene _) => new HostState());
		value.Current?.Release();
		TravelCutsceneInputs travelCutsceneInputs = LocalSession.Active?.Transports?.CutsceneInputs;
		Block block = (value.Current = new Block(fastTravelCutscene, value, hero, travelCutsceneInputs, run));
		run?.Capture(block);
		try
		{
			hero.AddInputBlocker(token);
			travelCutsceneInputs?.Register(block);
		}
		catch (Exception ex)
		{
			try
			{
				block.Release();
			}
			catch (Exception ex2)
			{
				throw new AggregateException("Travel cinematic input cleanup failed.", ex, ex2);
			}
			throw;
		}
	}

	internal static void Release(FastTravelCutscene host)
	{
		if (hosts.TryGetValue(host, out HostState value))
		{
			value.Current?.Release();
		}
	}

	internal static void NativeRemove(HeroController hero, object token)
	{
		if (!(token is FastTravelCutscene key) || !hosts.TryGetValue(key, out HostState _))
		{
			hero.RemoveInputBlocker(token);
		}
	}

	private void Register(Block block)
	{
		blocks.Add(block);
		snapshot = blocks.ToArray();
		transports.Track(block.Host);
	}

	private void Forget(Block block)
	{
		if (blocks.Remove(block))
		{
			snapshot = blocks.ToArray();
		}
	}

	internal void Tick()
	{
		Block[] array = snapshot;
		foreach (Block block in array)
		{
			if (!backend.Active(block.Host))
			{
				block.Release();
			}
		}
	}

	internal void Disable(object host)
	{
		Block[] array = snapshot;
		foreach (Block block in array)
		{
			if (block.Host == host)
			{
				block.Release();
			}
		}
	}

	internal void Retire(PlayerSlot player)
	{
		Block[] array = snapshot;
		foreach (Block block in array)
		{
			if ((object)block.Hero == player.Hero)
			{
				block.Release();
			}
		}
	}

	internal void Clear()
	{
		List<Exception> list = null;
		Block[] array = snapshot;
		foreach (Block block in array)
		{
			try
			{
				block.Release();
			}
			catch (Exception item)
			{
				(list ?? (list = new List<Exception>())).Add(item);
			}
		}
		if (list != null)
		{
			throw new AggregateException("Travel cinematic input cleanup failed.", list);
		}
	}
}
