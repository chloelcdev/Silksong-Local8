using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartyAbyssWater
{
	private sealed class Cell
	{
		internal ActorHandle Handle;

		internal HeroController? Hero;

		internal long Version;

		internal bool Inside;
	}

	private sealed class Row
	{
		internal readonly SurfaceWaterRegion? Source;

		internal readonly Cell[] Cells = (from _ in Enumerable.Range(0, 8)
			select new Cell()).ToArray();

		internal readonly HashSet<Run> Runs = new HashSet<Run>();

		internal Row(SurfaceWaterRegion? source)
		{
			Source = source;
		}
	}

	private sealed class Run : IEnumerator, IDisposable
	{
		internal readonly PartyAbyssWater owner;

		internal readonly AbyssWater Host;

		private readonly Row row;

		private readonly PlayerSlot player;

		internal readonly HeroController Hero;

		private readonly ActorHandle handle;

		private readonly long version;

		private readonly IEnumerator native;

		internal OwnedRoutine? Outer;

		internal AbyssEffectLease? Effect;

		private bool started;

		private bool disposed;

		private bool firstStep;

		private bool stepping;

		private bool cancelled;

		private object? current;

		private bool ValidActor
		{
			get
			{
				if (handle == player.Handle && (object)Hero == player.Hero)
				{
					return owner.s.IsCurrent(player);
				}
				return false;
			}
		}

		internal bool Inside
		{
			get
			{
				if (!disposed && ValidActor && owner.rows.TryGetValue(Host, out Row value) && value == row && row.Cells[player.Index].Inside && row.Cells[player.Index].Handle == handle)
				{
					return row.Cells[player.Index].Version == version;
				}
				return false;
			}
		}

		internal HeroController? ReadHero
		{
			get
			{
				if (!firstStep)
				{
					if (!Inside)
					{
						return null;
					}
					return Hero;
				}
				return Hero;
			}
		}

		internal bool Stale
		{
			get
			{
				if (ValidActor && player.Requested && player.Ready && !player.Down)
				{
					return player.Error.Length > 0;
				}
				return true;
			}
		}

		public object? Current => current;

		internal Run(PartyAbyssWater owner, AbyssWater host, Row row, PlayerSlot p, long version, IEnumerator native)
		{
			this.owner = owner;
			Host = host;
			this.row = row;
			player = p;
			Hero = p.Hero;
			handle = p.Handle;
			this.version = version;
			this.native = native;
		}

		public bool MoveNext()
		{
			if (disposed)
			{
				return false;
			}
			if (cancelled)
			{
				Dispose();
				return false;
			}
			if (!ValidActor || !owner.Active(Host, row) || (!started && !Inside))
			{
				Dispose();
				return false;
			}
			firstStep = !started;
			started = true;
			stepping = true;
			Run spawning = PartyAbyssWater.spawning;
			PartyAbyssWater.spawning = this;
			try
			{
				if (!native.MoveNext())
				{
					Dispose();
					return false;
				}
				if (disposed)
				{
					return false;
				}
				current = native.Current;
				return true;
			}
			catch (Exception ex)
			{
				try
				{
					Dispose();
				}
				catch (Exception ex2)
				{
					throw new AggregateException("Abyss water effect cleanup", ex, ex2);
				}
				throw;
			}
			finally
			{
				PartyAbyssWater.spawning = spawning;
				firstStep = false;
				stepping = false;
				if (cancelled)
				{
					Dispose();
				}
			}
		}

		public void Reset()
		{
			throw new NotSupportedException();
		}

		public void Dispose()
		{
			if (disposed)
			{
				return;
			}
			disposed = true;
			current = null;
			row.Runs.Remove(this);
			owner.runs.Remove(native);
			AbyssEffectLease effect = Effect;
			Effect = null;
			Exception ex = null;
			try
			{
				(native as IDisposable)?.Dispose();
			}
			catch (Exception ex2)
			{
				ex = ex2;
			}
			try
			{
				effect?.Release();
			}
			catch (Exception ex3)
			{
				if (ex != null)
				{
					throw new AggregateException("Abyss native and visual cleanup", ex, ex3);
				}
				throw;
			}
			if (ex != null)
			{
				ExceptionDispatchInfo.Capture(ex).Throw();
			}
		}

		internal bool For(PlayerSlot p)
		{
			return player == p;
		}

		internal void Cancel()
		{
			cancelled = true;
			try
			{
				Outer?.Dispose();
			}
			finally
			{
				if (!stepping)
				{
					Dispose();
				}
			}
		}
	}

	private sealed class NativeBackend : AbyssWaterBackend
	{
		private sealed class EffectLease : AbyssEffectLease
		{
			private readonly GameObject effect;

			private readonly AbyssEffectTag tag;

			internal EffectLease(GameObject effect, AbyssEffectTag tag)
			{
				this.effect = effect;
				this.tag = tag;
			}

			internal override void Release()
			{
				if ((bool)effect && (bool)tag && tag.Token == this)
				{
					tag.Token = null;
					effect.Recycle();
				}
			}
		}

		private static readonly FieldAccess.InstanceField<AbyssWater, GameObject> Prefab = FieldAccess.Instance<AbyssWater, GameObject>("effectPrefab");

		internal override bool Active(AbyssWater host)
		{
			if ((bool)host)
			{
				return host.isActiveAndEnabled;
			}
			return false;
		}

		internal override bool SourceActive(SurfaceWaterRegion source)
		{
			if ((bool)source)
			{
				return source.isActiveAndEnabled;
			}
			return false;
		}

		internal override bool Matches(AbyssWater host, GameObject prefab)
		{
			return (object)Prefab.Get(host) == prefab;
		}

		internal override HeroController? LegacyHero(Transform target)
		{
			if (!target)
			{
				return null;
			}
			return target.GetComponent<HeroController>();
		}

		internal override AbyssEffectLease Claim(GameObject effect)
		{
			try
			{
				AbyssEffectTag abyssEffectTag = effect.GetComponent<AbyssEffectTag>() ?? effect.AddComponent<AbyssEffectTag>();
				return (AbyssEffectLease)(abyssEffectTag.Token = new EffectLease(effect, abyssEffectTag));
			}
			catch (Exception ex)
			{
				try
				{
					effect.Recycle();
				}
				catch (Exception ex2)
				{
					throw new AggregateException("Abyss water effect claim cleanup", ex, ex2);
				}
				throw;
			}
		}

		internal override void Track(AbyssWater host, PartyAbyssWater owner)
		{
			AbyssWaterWatch abyssWaterWatch = host.gameObject.GetComponent<AbyssWaterWatch>() ?? host.gameObject.AddComponent<AbyssWaterWatch>();
			abyssWaterWatch.Owner = owner;
			abyssWaterWatch.Host = host;
		}
	}

	private readonly LocalSession s;

	private readonly AbyssWaterBackend backend;

	private readonly Dictionary<AbyssWater, Row> rows = new Dictionary<AbyssWater, Row>(ReferenceComparer<AbyssWater>.Instance);

	private readonly HashSet<SurfaceWaterRegion> disablingSources = new HashSet<SurfaceWaterRegion>(ReferenceComparer<SurfaceWaterRegion>.Instance);

	private readonly ConditionalWeakTable<object, Run> runs = new ConditionalWeakTable<object, Run>();

	private int clearing;

	private readonly List<AbyssWater> inactive = new List<AbyssWater>(8);

	private readonly List<Run> stale = new List<Run>(8);

	private bool ticking;

	[ThreadStatic]
	private static Run? spawning;

	private static readonly FieldAccess.InstanceField<AbyssWater, HeroController?> NativeHero = FieldAccess.Instance<AbyssWater, HeroController>("insideHero");

	private static readonly FieldAccess.InstanceField<AbyssWater, SurfaceWaterRegion?> NativeSource = FieldAccess.Instance<AbyssWater, SurfaceWaterRegion>("surfaceWater");

	internal string LastError = "";

	internal PartyAbyssWater(LocalSession s)
		: this(s, new NativeBackend())
	{
	}

	internal PartyAbyssWater(LocalSession s, AbyssWaterBackend backend)
	{
		this.s = s;
		this.backend = backend;
	}

	internal PlayerSlot? Player(HeroController hero)
	{
		if ((object)hero == null)
		{
			return null;
		}
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if ((object)playerSlot.Hero == hero && playerSlot.Requested && playerSlot.Ready && s.IsCurrent(playerSlot))
			{
				return playerSlot;
			}
		}
		return null;
	}

	internal bool Retired(HeroController hero)
	{
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if ((object)playerSlot.Hero == hero)
			{
				if (playerSlot.Requested && playerSlot.Ready)
				{
					return !s.IsCurrent(playerSlot);
				}
				return true;
			}
		}
		return false;
	}

	internal bool Contact(AbyssWater host, PlayerSlot p, bool exit)
	{
		if (clearing > 0 || !p.Requested || !p.Ready || !s.IsCurrent(p))
		{
			return false;
		}
		SurfaceWaterRegion surfaceWaterRegion = NativeSource.Get(host);
		if (!backend.Active(host) || ((object)surfaceWaterRegion != null && (!backend.SourceActive(surfaceWaterRegion) || disablingSources.Contains(surfaceWaterRegion))))
		{
			return false;
		}
		if (!rows.TryGetValue(host, out Row value))
		{
			value = new Row(surfaceWaterRegion);
			rows.Add(host, value);
			PlayerSlot playerSlot = Player(NativeHero.Get(host));
			if (playerSlot != null)
			{
				Cell obj = value.Cells[playerSlot.Index];
				obj.Handle = playerSlot.Handle;
				obj.Hero = playerSlot.Hero;
				obj.Version = 1L;
				obj.Inside = true;
			}
			try
			{
				backend.Track(host, this);
			}
			catch
			{
				rows.Remove(host);
				throw;
			}
			if (!rows.TryGetValue(host, out Row value2) || value2 != value)
			{
				return false;
			}
		}
		if ((object)value.Source != null && (!backend.SourceActive(value.Source) || disablingSources.Contains(value.Source)))
		{
			return false;
		}
		Cell cell = value.Cells[p.Index];
		if (exit)
		{
			if (cell.Handle == p.Handle && (object)cell.Hero == p.Hero)
			{
				cell.Inside = false;
			}
			return true;
		}
		cell.Handle = p.Handle;
		cell.Hero = p.Hero;
		cell.Version++;
		cell.Inside = true;
		return true;
	}

	internal IEnumerator Wrap(AbyssWater host, IEnumerator native)
	{
		if (clearing > 0 || native is OwnedRoutine)
		{
			return native;
		}
		if (runs.TryGetValue(native, out Run value))
		{
			IEnumerator outer = value.Outer;
			return outer ?? native;
		}
		PlayerSlot playerSlot = Player(NativeHero.Get(host));
		if (playerSlot == null || !rows.TryGetValue(host, out Row value2))
		{
			return native;
		}
		Cell cell = value2.Cells[playerSlot.Index];
		if (!cell.Inside || cell.Handle != playerSlot.Handle || (object)cell.Hero != playerSlot.Hero)
		{
			return native;
		}
		Run run = new Run(this, host, value2, playerSlot, cell.Version, native);
		runs.Add(native, run);
		value2.Runs.Add(run);
		return run.Outer = new OwnedRoutine(s, playerSlot, run);
	}

	internal HeroController? Read(AbyssWater host, object iterator, Transform? capturedTarget)
	{
		if (runs.TryGetValue(iterator, out Run value) && (object)value.Host == host)
		{
			return value.ReadHero;
		}
		if ((object)capturedTarget != null)
		{
			PlayerSlot playerSlot = Player(backend.LegacyHero(capturedTarget));
			if (playerSlot != null && rows.TryGetValue(host, out Row value2))
			{
				Cell cell = value2.Cells[playerSlot.Index];
				if (playerSlot.Down || !cell.Inside || !(cell.Handle == playerSlot.Handle) || (object)cell.Hero != playerSlot.Hero)
				{
					return null;
				}
				return playerSlot.Hero;
			}
		}
		return NativeHero.Get(host);
	}

	internal static void Spawned(GameObject prefab, GameObject effect)
	{
		Run run = spawning;
		if (run != null && run.Effect == null && run.owner.backend.Matches(run.Host, prefab))
		{
			run.Effect = run.owner.backend.Claim(effect);
		}
	}

	internal void Retire(PlayerSlot p)
	{
		Row[] array = rows.Values.ToArray();
		foreach (Row obj in array)
		{
			Cell obj2 = obj.Cells[p.Index];
			obj2.Inside = false;
			obj2.Version++;
			obj2.Hero = null;
			obj2.Handle = default;
			Run[] array2 = obj.Runs.ToArray();
			foreach (Run run in array2)
			{
				if (run.For(p))
				{
					Cancel(run);
				}
			}
		}
	}

	private void Cancel(Run run)
	{
		try
		{
			run.Cancel();
		}
		catch (Exception ex)
		{
			LastError = ex.ToString();
		}
	}

	private bool Active(AbyssWater host, Row row)
	{
		if (backend.Active(host))
		{
			if ((object)row.Source != null)
			{
				return backend.SourceActive(row.Source);
			}
			return true;
		}
		return false;
	}

	internal void Tick()
	{
		if (ticking)
		{
			return;
		}
		ticking = true;
		try
		{
			foreach (KeyValuePair<AbyssWater, Row> row in rows)
			{
				if (!Active(row.Key, row.Value))
				{
					inactive.Add(row.Key);
					continue;
				}
				foreach (Run run in row.Value.Runs)
				{
					if (run.Stale)
					{
						stale.Add(run);
					}
				}
			}
			foreach (Run item in stale)
			{
				Cancel(item);
			}
			foreach (AbyssWater item2 in inactive)
			{
				Disable(item2);
			}
		}
		finally
		{
			inactive.Clear();
			stale.Clear();
			ticking = false;
		}
	}

	internal void Disable(AbyssWater host)
	{
		if (rows.TryGetValue(host, out Row value))
		{
			rows.Remove(host);
			WithdrawNativeHero(host, value);
			Run[] array = value.Runs.ToArray();
			foreach (Run run in array)
			{
				Cancel(run);
			}
		}
	}

	private void WithdrawNativeHero(AbyssWater host, Row row)
	{
		HeroController heroController = NativeHero.Get(host);
		if ((object)heroController == null)
		{
			return;
		}
		for (int i = 0; i < row.Cells.Length; i++)
		{
			Cell cell = row.Cells[i];
			PlayerSlot playerSlot = s.Slots[i];
			if ((object)cell.Hero == heroController && cell.Handle == playerSlot.Handle && s.IsCurrent(playerSlot))
			{
				NativeHero.Set(host, null);
				break;
			}
		}
	}

	internal void DisableSurface(SurfaceWaterRegion source)
	{
		if (!disablingSources.Add(source))
		{
			return;
		}
		try
		{
			KeyValuePair<AbyssWater, Row>[] array = rows.ToArray();
			for (int i = 0; i < array.Length; i++)
			{
				KeyValuePair<AbyssWater, Row> keyValuePair = array[i];
				if ((object)keyValuePair.Value.Source == source && rows.TryGetValue(keyValuePair.Key, out Row value) && value == keyValuePair.Value)
				{
					Disable(keyValuePair.Key);
				}
			}
		}
		finally
		{
			disablingSources.Remove(source);
		}
	}

	internal void Clear()
	{
		clearing++;
		try
		{
			AbyssWater[] array = rows.Keys.ToArray();
			foreach (AbyssWater host in array)
			{
				Disable(host);
			}
		}
		finally
		{
			rows.Clear();
			clearing--;
		}
	}

	internal object Snapshot()
	{
		return new
		{
			regions = rows.Count,
			routines = rows.Values.Sum((Row r) => r.Runs.Count),
			error = LastError
		};
	}
}
