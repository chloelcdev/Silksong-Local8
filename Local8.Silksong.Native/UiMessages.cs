using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal static class UiMessages
{
	internal sealed class Backend
	{
		internal Func<UIMsgProxy, bool> Alive = (UIMsgProxy x) => x;

		internal Func<bool> PickupGet = FieldAccess.StaticMethod<Func<bool>>(typeof(CollectableItemPickup), "get_IsPickupPaused", Array.Empty<Type>());

		internal Func<bool> InputGet = FieldAccess.StaticMethod<Func<bool>>(typeof(InventoryPaneInput), "get_IsInputBlocked", Array.Empty<Type>());

		internal Action<bool> PickupSet = FieldAccess.StaticMethod<Action<bool>>(typeof(CollectableItemPickup), "set_IsPickupPaused", new Type[1] { typeof(bool) });

		internal Action<bool> InputSet = FieldAccess.StaticMethod<Action<bool>>(typeof(InventoryPaneInput), "set_IsInputBlocked", new Type[1] { typeof(bool) });

		internal Func<object?> Rumble = () => (!GameCameras.SilentInstance) ? null : GameCameras.SilentInstance.worldRumbleManager;

		internal Action<object?, UIMsgProxy, bool> Prevent = (object? manager, UIMsgProxy source, bool add) =>
		{
			if (manager is WorldRumbleManager worldRumbleManager && (bool)worldRumbleManager)
			{
				if (add)
				{
					worldRumbleManager.AddPreventer(source);
				}
				else
				{
					worldRumbleManager.RemovePreventer(source);
				}
			}
		};

		internal Action<HeroController, object> Remove = (HeroController hero, object token) =>
		{
			hero.RemoveInputBlocker(token);
		};

		internal Action<UIMsgProxy> Hide = (UIMsgProxy source) =>
		{
			if ((bool)source)
			{
				source.gameObject.SetActive(value: false);
			}
		};

		internal Action<UIMsgProxy> Track = (UIMsgProxy source) =>
		{
			(source.GetComponent<UiMessageLifetime>() ?? source.gameObject.AddComponent<UiMessageLifetime>()).Source = source;
		};
	}

	internal sealed class Pause
	{
		internal bool Before;

		internal int Count;

		internal int Control;
	}

	internal sealed class World
	{
		internal readonly LocalSession Session;

		internal readonly Backend Engine;

		internal readonly List<Run> Runs = new List<Run>();

		internal readonly Dictionary<PlayerData, Pause> Pauses = new Dictionary<PlayerData, Pause>(ReferenceComparer<PlayerData>.Instance);

		internal long Epoch;

		internal long NextId;

		internal int Held;

		internal bool PickupBefore;

		internal bool InputBefore;

		internal bool Writing;

		internal World(LocalSession s, Backend engine)
		{
			Session = s;
			Engine = engine;
		}

		internal void Write()
		{
			if (LocalSession.Active != Session)
			{
				return;
			}
			Writing = true;
			RoutineErrors routineErrors = default;
			try
			{
				try
				{
					Engine.PickupSet(Held > 0 || PickupBefore);
				}
				catch (Exception error)
				{
					routineErrors.Add(error);
				}
				try
				{
					Engine.InputSet(Held > 0 || InputBefore);
				}
				catch (Exception error2)
				{
					routineErrors.Add(error2);
				}
			}
			finally
			{
				Writing = false;
			}
			routineErrors.Throw("Message shared flags cleanup failed.");
		}
	}

	internal sealed class Run
	{
		internal readonly LocalSession Session;

		internal readonly PlayerSlot Player;

		internal readonly UIMsgProxy Source;

		private readonly World world;

		private readonly ActorPreparation identity;

		private readonly PlayerData data;

		private readonly long epoch;

		private readonly long id;

		private readonly uint generation;

		private readonly Func<bool>? witness;

		private readonly Action<Exception>? failed;

		private readonly Action? releaseToolMessage;

		private OwnedRoutine? routine;

		private Pause? pause;

		private object? rumble;

		private bool proxy;

		private bool blocker;

		private bool closed;

		private bool delivered;

		internal bool NativeEnded;

		internal bool BodyCurrent
		{
			get
			{
				if (epoch == world.Epoch && LocalSession.Active == Session && Session.Bound)
				{
					return identity.Current;
				}
				return false;
			}
		}

		private bool OwnsSource
		{
			get
			{
				if (Sources.TryGetValue(Source, out Run value))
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
				if (!closed && BodyCurrent)
				{
					return OwnsSource;
				}
				return false;
			}
		}

		internal bool Available
		{
			get
			{
				if (Live && world.Engine.Alive(Source) && Player.Requested && Player.Ready && Player.Connected && !Player.Down && !Player.Suspended && Player.Error.Length == 0)
				{
					return witness?.Invoke() ?? true;
				}
				return false;
			}
		}

		private Run(LocalSession s, PlayerSlot p, UIMsgProxy source, World w)
		{
			Session = s;
			Player = p;
			Source = source;
			world = w;
			identity = new ActorPreparation(s, p);
			data = p.Data;
			epoch = w.Epoch;
			generation = p.Handle.Generation;
			id = ++w.NextId;
			witness = s.InteractionRouting?.MenuWitness(p);
			failed = s.InteractionRouting?.MenuFailure(p);
			if (source is ToolTutorialMsg)
			{
				releaseToolMessage = s.InteractionRouting?.HoldToolMessage(p);
			}
		}

		private void Log(string phase)
		{
			Session.Trace?.Record("menu-window", "message " + phase + " id=" + id + " type=" + Source.GetType().Name + " capturedGeneration=" + generation + " currentGeneration=" + Player.Handle.Generation + " epoch=" + epoch + " bodyCurrent=" + BodyCurrent + " held=" + world.Held + " nativeEnd=" + NativeEnded + " delivered=" + delivered + " control=" + Player.ControlVersion, Player.Index + 1);
		}

		internal void Bind(OwnedRoutine owned)
		{
			routine = owned;
			owned.BindMessage(this);
		}

		internal Action Complete(Action? callback)
		{
			return () =>
			{
				if (delivered || !Available)
				{
					Close(cancel: true, "stale callback");
					return;
				}
				delivered = true;
				using (Session.Context.Enter(Player))
				{
					try
					{
						callback?.Invoke();
						Close(cancel: false, "completed");
					}
					catch (Exception ex)
					{
						Log("callback failure " + ex);
						try
						{
							Close(cancel: true, "callback failed");
						}
						catch (Exception cleanup)
						{
							throw RoutineErrors.Join("Message callback and cleanup failed.", ex, cleanup);
						}
						throw;
					}
				}
			};
		}

		internal void Blocker(HeroController hero, bool add)
		{
			if (!BodyCurrent || (object)hero != Player.Hero)
			{
				Log("rejected token target add=" + add);
				return;
			}
			blocker = add;
			if (add && closed)
			{
				blocker = false;
				world.Engine.Remove(hero, Source);
			}
		}

		internal void State(bool value)
		{
			if (!value)
			{
				NativeEnded = true;
				ReleaseProxy();
			}
			else
			{
				if (!Available || proxy)
				{
					return;
				}
				using (Session.Context.Enter(Player))
				{
					if (world.Held == 0)
					{
						world.PickupBefore = world.Engine.PickupGet();
						world.InputBefore = world.Engine.InputGet();
					}
					if (!world.Pauses.TryGetValue(data, out pause))
					{
						pause = new Pause
						{
							Before = data.disablePause,
							Control = HeroController.ControlVersion
						};
						world.Pauses.Add(data, pause);
					}
					WasPause.Set(Source, data.disablePause);
					pause.Count++;
					proxy = true;
					world.Held++;
					rumble = world.Engine.Rumble();
					world.Engine.Prevent(rumble, Source, arg3: true);
					data.disablePause = true;
					world.Write();
					Log("acquired");
				}
			}
		}

		private void ReleaseProxy()
		{
			if (!proxy)
			{
				return;
			}
			proxy = false;
			world.Held--;
			RoutineErrors routineErrors = default;
			try
			{
				world.Engine.Prevent(rumble, Source, arg3: false);
			}
			catch (Exception error)
			{
				routineErrors.Add(error);
			}
			rumble = null;
			if (pause != null && --pause.Count == 0)
			{
				world.Pauses.Remove(data);
				if (BodyCurrent)
				{
					using (Session.Context.Enter(Player))
					{
						if (HeroController.ControlVersion == pause.Control && data.disablePause)
						{
							data.disablePause = pause.Before;
						}
					}
				}
			}
			pause = null;
			try
			{
				world.Write();
			}
			catch (Exception error2)
			{
				routineErrors.Add(error2);
			}
			Log("released");
			routineErrors.Throw("Message locks cleanup failed.");
		}

		internal void Close(bool cancel, string reason)
		{
			if (closed)
			{
				return;
			}
			closed = true;
			RoutineErrors routineErrors = default;
			try
			{
				routine?.Dispose();
			}
			catch (Exception error)
			{
				routineErrors.Add(error);
			}
			try
			{
				ReleaseProxy();
			}
			catch (Exception error2)
			{
				routineErrors.Add(error2);
			}
			if (blocker && BodyCurrent)
			{
				blocker = false;
				try
				{
					using (Session.Context.Enter(Player))
					{
						world.Engine.Remove(Player.Hero, Source);
					}
				}
				catch (Exception error3)
				{
					routineErrors.Add(error3);
				}
			}
			if (OwnsSource)
			{
				try
				{
					world.Engine.Hide(Source);
				}
				catch (Exception error4)
				{
					routineErrors.Add(error4);
				}
			}
			releaseToolMessage?.Invoke();
			if (cancel && BodyCurrent && failed != null)
			{
				try
				{
					using (Session.Context.Enter(Player))
					{
						failed(new OperationCanceledException(reason));
					}
				}
				catch (Exception error5)
				{
					routineErrors.Add(error5);
				}
			}
			world.Runs.Remove(this);
			Log("closed reason=" + reason);
			routineErrors.Throw("Message cancellation cleanup failed.");
		}

		internal static Run Create(LocalSession s, PlayerSlot p, UIMsgProxy source, World w)
		{
			return new Run(s, p, source, w);
		}
	}

	private static readonly ConditionalWeakTable<LocalSession, World> Worlds = new ConditionalWeakTable<LocalSession, World>();

	private static readonly ConditionalWeakTable<UIMsgProxy, Run> Sources = new ConditionalWeakTable<UIMsgProxy, Run>();

	private static readonly ConditionalWeakTable<IEnumerator, OwnedRoutine> Iterators = new ConditionalWeakTable<IEnumerator, OwnedRoutine>();

	private static readonly FieldAccess.InstanceField<UIMsgProxy, bool> WasPause = FieldAccess.Instance<UIMsgProxy, bool>("wasDisablePause");

	private static readonly HashSet<Type> Families = new HashSet<Type>
	{
		typeof(ToolTutorialMsg),
		typeof(SkillGetMsg),
		typeof(PowerUpGetMsg),
		typeof(ToolCrestUIMsg),
		typeof(ExtraToolSlotUIMsg)
	};

	private static World Get(LocalSession s)
	{
		return Worlds.GetValue(s, (LocalSession x) => new World(x, new Backend()));
	}

	internal static void Configure(LocalSession s, Backend engine)
	{
		Worlds.Remove(s);
		Worlds.Add(s, new World(s, engine));
	}

	internal static bool TryWrap(LocalSession s, MonoBehaviour host, ref IEnumerator iterator)
	{
		if (!s.Bound || !s.NativeIdentityCurrent || s.Context.IsTargetSelection || !(host is UIMsgProxy uIMsgProxy) || !Families.Contains(host.GetType()))
		{
			return false;
		}
		Type type = iterator.GetType();
		if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(UIMsgBase<>).GetNestedType("<DoMsg>d__10", BindingFlags.NonPublic))
		{
			return false;
		}
		if (FieldAccess.Field(type, "<>4__this").GetValue(iterator) != uIMsgProxy)
		{
			return false;
		}
		if (Iterators.TryGetValue(iterator, out OwnedRoutine value))
		{
			iterator = value;
			return true;
		}
		PlayerSlot playerSlot = s.Context.Current ?? s.Primary;
		if (!playerSlot.Requested || !playerSlot.Ready || !s.IsCurrent(playerSlot))
		{
			return false;
		}
		if (Sources.TryGetValue(uIMsgProxy, out Run value2))
		{
			value2.Close(cancel: true, "source reused");
		}
		World world = Get(s);
		Run run = Run.Create(s, playerSlot, uIMsgProxy, world);
		Sources.Remove(uIMsgProxy);
		Sources.Add(uIMsgProxy, run);
		world.Runs.Add(run);
		try
		{
			FieldInfo fieldInfo = FieldAccess.Field(type, "afterMsg");
			fieldInfo.SetValue(iterator, run.Complete((Action)fieldInfo.GetValue(iterator)));
			OwnedRoutine ownedRoutine = new OwnedRoutine(s, playerSlot, iterator, menu: true);
			run.Bind(ownedRoutine);
			Iterators.Add(iterator, ownedRoutine);
			world.Engine.Track(uIMsgProxy);
			iterator = ownedRoutine;
			return true;
		}
		catch (Exception original)
		{
			try
			{
				run.Close(cancel: true, "preparation failed");
			}
			catch (Exception cleanup)
			{
				throw RoutineErrors.Join("Message preparation and cleanup failed.", original, cleanup);
			}
			throw;
		}
	}

	internal static bool State(UIMsgProxy source, bool value)
	{
		if (!Sources.TryGetValue(source, out Run value2))
		{
			return true;
		}
		value2.State(value);
		return false;
	}

	internal static void Blocker(HeroController hero, object token, bool add)
	{
		if (token is UIMsgProxy key && Sources.TryGetValue(key, out Run value))
		{
			value.Blocker(hero, add);
		}
	}

	internal static void Disabled(UIMsgProxy source)
	{
		if (Sources.TryGetValue(source, out Run value))
		{
			value.Close(!value.NativeEnded, "host disabled or stopped");
		}
	}

	internal static void ForeignFlag(LocalSession? s, bool pickup, ref bool value)
	{
		if (s != null && Worlds.TryGetValue(s, out World value2) && !value2.Writing && value2.Held != 0)
		{
			if (pickup)
			{
				value2.PickupBefore = value;
			}
			else
			{
				value2.InputBefore = value;
			}
			value = true;
		}
	}

	internal static bool InputFor(LocalSession s, PlayerSlot p)
	{
		if (Worlds.TryGetValue(s, out World value))
		{
			foreach (Run run in value.Runs)
			{
				if (run.Player == p && run.Available)
				{
					return true;
				}
			}
		}
		return false;
	}

	internal static bool BlocksTravel(LocalSession s)
	{
		if (Worlds.TryGetValue(s, out World value))
		{
			foreach (Run run in value.Runs)
			{
				if (run.Live)
				{
					return true;
				}
			}
		}
		return false;
	}

	internal static void Tick(LocalSession s)
	{
		if (!Worlds.TryGetValue(s, out World value))
		{
			return;
		}
		Run[] array = value.Runs.ToArray();
		foreach (Run run in array)
		{
			if (!run.Available)
			{
				run.Close(cancel: true, "owner or origin unavailable");
			}
		}
	}

	internal static void Retire(LocalSession s, PlayerSlot p)
	{
		if (!Worlds.TryGetValue(s, out World value))
		{
			return;
		}
		Run[] array = value.Runs.ToArray();
		foreach (Run run in array)
		{
			if (run.Player == p)
			{
				run.Close(cancel: true, "actor retiring");
			}
		}
	}

	internal static void WorldChanged(LocalSession s)
	{
		if (!Worlds.TryGetValue(s, out World value))
		{
			return;
		}
		RoutineErrors routineErrors = default;
		try
		{
			Run[] array = value.Runs.ToArray();
			foreach (Run run in array)
			{
				try
				{
					run.Close(cancel: true, "world changing");
				}
				catch (Exception error)
				{
					routineErrors.Add(error);
				}
			}
		}
		finally
		{
			value.Epoch++;
			value.Runs.Clear();
		}
		routineErrors.Throw("Message world cleanup failed.");
	}
}
