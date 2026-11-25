using System;
using System.Collections;
using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

internal sealed class OwnedRoutine : IEnumerator, IDisposable
{
	private readonly LocalSession session;

	private readonly PlayerSlot player;

	private readonly ActorHandle handle;

	private readonly IEnumerator inner;

	private bool disposed;

	private bool stepping;

	private bool pendingRelease;

	private object? current;

	private OwnedRoutine? childToRelease;

	private OwnedRoutine? nestedChild;

	private readonly bool menu;

	private readonly bool terminal;

	private MenuWindows.Run? window;

	private UiMessages.Run? message;

	[ThreadStatic]
	internal static OwnedRoutine? Executing;

	private bool WindowCurrent => window?.PlaybackCurrent ?? true;

	internal bool Menu
	{
		get
		{
			if (!menu)
			{
				return window != null;
			}
			return true;
		}
	}

	public object? Current => current;

	internal void BindMessage(UiMessages.Run run)
	{
		if (message == null && run.Session == session && run.Player == player)
		{
			message = run;
		}
	}

	internal void BindWindow(MenuWindows.Run run)
	{
		if (window == null && run.Session == session && run.Player == player)
		{
			window = run;
		}
	}

	internal OwnedRoutine(LocalSession s, PlayerSlot p, IEnumerator inner, bool menu = false, bool terminal = false)
	{
		session = s;
		player = p;
		handle = p.Handle;
		this.inner = inner;
		this.menu = menu;
		this.terminal = terminal;
		p.Routines.Add(this);
	}

	public bool MoveNext()
	{
		if (disposed)
		{
			return false;
		}
		if (message != null && !message.Available)
		{
			Dispose();
			return false;
		}
		if (!WindowCurrent)
		{
			Dispose();
			return false;
		}
		if ((player.Down && !terminal) || !session.IsCurrent(player) || handle != player.Handle)
		{
			Dispose();
			return false;
		}
		if (!terminal && (player.Suspended || player.WaitingForExit) && (!Menu || session.Inventory.Owner != player))
		{
			current = null;
			return true;
		}
		using (session.Context.Enter(player))
		{
			using (window?.Enter() ?? default(MenuWindows.Scope))
			{
				OwnedRoutine executing = Executing;
				Executing = this;
				stepping = true;
				Exception ex = null;
				try
				{
					nestedChild?.Dispose();
					nestedChild = null;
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
					if (current is IEnumerator enumerator && !(current is OwnedRoutine) && !(current is WorldRoutine))
					{
						current = new OwnedRoutine(session, player, enumerator, Menu, terminal);
					}
					if (current is OwnedRoutine ownedRoutine && window != null)
					{
						ownedRoutine.BindWindow(window);
					}
					nestedChild = current as OwnedRoutine;
					return true;
				}
				catch (Exception ex2)
				{
					ex = ex2;
					player.Error = ex2.GetType().Name + ": " + ex2.Message;
					Dispose();
					throw;
				}
				finally
				{
					stepping = false;
					Executing = executing;
					if (pendingRelease)
					{
						try
						{
							Release();
						}
						catch (Exception cleanup)
						{
							Exception ex3 = RoutineErrors.Join("Actor coroutine step and cleanup failed.", ex, cleanup);
							player.Error = ex3.GetType().Name + ": " + ex3.Message;
							if (ex == null)
							{
								throw;
							}
							throw ex3;
						}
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
			childToRelease = nestedChild ?? (current as OwnedRoutine);
			nestedChild = null;
			current = null;
			player.Routines.Remove(this);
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
		OwnedRoutine ownedRoutine = childToRelease;
		childToRelease = null;
		if (!WindowCurrent || !session.IsCurrent(player) || handle != player.Handle)
		{
			try
			{
				ownedRoutine?.Dispose();
				return;
			}
			finally
			{
				message?.Close(!message.NativeEnded, "routine identity retired");
			}
		}
		using (session.Context.Enter(player))
		{
			RoutineErrors routineErrors = default;
			try
			{
				ownedRoutine?.Dispose();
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
				message?.Close(!message.NativeEnded, "routine disposed");
			}
			catch (Exception error3)
			{
				routineErrors.Add(error3);
			}
			routineErrors.Throw("Actor coroutine cleanup failed.");
		}
	}
}
