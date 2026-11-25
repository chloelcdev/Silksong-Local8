using System;
using System.Collections;
using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

internal sealed class WorldRoutine : IEnumerator, IDisposable
{
	private readonly LocalSession session;

	private readonly IEnumerator inner;

	private readonly ActorHandle primary;

	private readonly Action? onRelease;

	private bool disposed;

	private bool stepping;

	private bool pendingRelease;

	private object? current;

	private WorldRoutine? childToRelease;

	internal bool KeepHost { get; }

	internal bool IsDisposed => disposed;

	internal object? Host { get; set; }

	public object? Current => current;

	internal WorldRoutine(LocalSession session, IEnumerator inner, bool keepHost = false, Action? onRelease = null)
	{
		this.session = session;
		this.inner = inner;
		KeepHost = keepHost;
		this.onRelease = onRelease;
		primary = session.Primary.Handle;
		session.WorldRoutines.Add(this);
	}

	public bool MoveNext()
	{
		if (disposed)
		{
			return false;
		}
		if (primary != session.Primary.Handle || !session.IsCurrent(session.Primary))
		{
			Dispose();
			return false;
		}
		using (session.Context.Enter(session.Primary))
		{
			stepping = true;
			Exception ex = null;
			try
			{
				if (Host is PressurePlateBase)
				{
					session.Switches?.Tick();
				}
				if (disposed)
				{
					return false;
				}
				bool flag = inner.MoveNext();
				if (disposed)
				{
					return false;
				}
				if (!flag)
				{
					Dispose();
					return false;
				}
				current = inner.Current;
				if (current is IEnumerator enumerator && !(enumerator is WorldRoutine))
				{
					current = new WorldRoutine(session, enumerator, KeepHost)
					{
						Host = Host
					};
				}
				return true;
			}
			catch (Exception ex2)
			{
				ex = ex2;
				Dispose();
				throw;
			}
			finally
			{
				stepping = false;
				if (pendingRelease)
				{
					try
					{
						Release();
					}
					catch (Exception cleanup)
					{
						if (ex == null)
						{
							throw;
						}
						throw RoutineErrors.Join("World coroutine step and cleanup failed.", ex, cleanup);
					}
				}
			}
		}
	}

	public void Reset()
	{
		throw new NotSupportedException();
	}

	public void Dispose()
	{
		if (!disposed)
		{
			disposed = true;
			pendingRelease = true;
			childToRelease = current as WorldRoutine;
			current = null;
			session.WorldRoutines.Remove(this);
			if (!stepping)
			{
				Release();
			}
		}
	}

	private void Release()
	{
		if (!pendingRelease)
		{
			return;
		}
		pendingRelease = false;
		WorldRoutine child = childToRelease;
		childToRelease = null;
		if (primary == session.Primary.Handle && session.IsCurrent(session.Primary))
		{
			using (session.Context.Enter(session.Primary))
			{
				Finish(child);
				return;
			}
		}
		Finish(child);
	}

	private void Finish(WorldRoutine? child)
	{
		RoutineErrors routineErrors = default;
		try
		{
			child?.Dispose();
		}
		catch (Exception error)
		{
			routineErrors.Add(error);
		}
		try
		{
			(inner as IDisposable)?.Dispose();
		}
		catch (Exception error2)
		{
			routineErrors.Add(error2);
		}
		try
		{
			onRelease?.Invoke();
		}
		catch (Exception error3)
		{
			routineErrors.Add(error3);
		}
		routineErrors.Throw("World coroutine cleanup failed.");
	}

	internal static Action? BindCompletion(LocalSession session, PlayerSlot? owner, Action? callback)
	{
		if (callback == null || owner == null)
		{
			return callback;
		}
		ActorHandle handle = owner.Handle;
		return () =>
		{
			if (owner.Handle != handle || !session.IsCurrent(owner))
			{
				return;
			}
			using (session.Context.Enter(owner))
			{
				callback();
			}
		};
	}
}
