using System;
using GlobalEnums;

namespace Local8.Silksong.Native;

internal sealed class PanelPause : IDisposable
{
	private sealed class NativePause : IDisposable
	{
		private TimeManager.TimeControlInstance? control = TimeManager.CreateTimeControl(0f);

		public void Dispose()
		{
			TimeManager.TimeControlInstance? timeControlInstance = control;
			control = null;
			timeControlInstance?.Release();
		}
	}

	private readonly Func<IDisposable> create;

	private readonly LocalSession? session;

	private GameManager? world;

	private IDisposable? lease;

	private int revision;

	internal bool Held => lease != null;

	internal PanelPause(Func<IDisposable>? create = null, LocalSession? session = null)
	{
		this.create = create ?? ((Func<IDisposable>)(() => new NativePause()));
		this.session = session;
	}

	private NativeContext.Lease EnterWorld()
	{
		LocalSession? localSession = session;
		if (localSession == null || !localSession.Bound)
		{
			return default;
		}
		return session.Context.Enter(session.Primary);
	}

	internal static bool Eligible(bool open, GameState state, bool gameplay, bool entered, bool transition, bool positioned, bool dead)
	{
		if ((((open & gameplay & entered) && !transition) & positioned) && !dead)
		{
			if (state != GameState.PLAYING)
			{
				return state == GameState.PAUSED;
			}
			return true;
		}
		return false;
	}

	internal void Tick(bool open)
	{
		GameManager unsafeInstance = GameManager.UnsafeInstance;
		HeroController unsafeInstance2 = HeroController.UnsafeInstance;
		bool flag = open && (bool)unsafeInstance && (bool)unsafeInstance2 && unsafeInstance2.playerData != null && Eligible(open, unsafeInstance.GameState, unsafeInstance.IsGameplayScene(), unsafeInstance.HasFinishedEnteringScene, unsafeInstance.IsInSceneTransition || unsafeInstance2.cState.transitioning, unsafeInstance2.isHeroInPosition, unsafeInstance2.cState.dead);
		Set(flag ? unsafeInstance : null);
	}

	internal void Set(GameManager? target)
	{
		if ((object)world == target)
		{
			return;
		}
		Dispose();
		if ((object)target == null)
		{
			return;
		}
		world = target;
		target.UnloadingLevel += BeforeUnload;
		target.GameStateChange += StateChanged;
		int num = ++revision;
		IDisposable owned = null;
		try
		{
			using (EnterWorld())
			{
				owned = create();
				if (revision == num && (object)world == target)
				{
					lease = owned;
					owned = null;
				}
			}
		}
		catch
		{
			if (revision == num)
			{
				Dispose();
			}
			throw;
		}
		finally
		{
			Release(owned);
		}
	}

	private void BeforeUnload()
	{
		Dispose();
	}

	private void StateChanged(GameState state)
	{
		if (state != GameState.PLAYING && state != GameState.PAUSED)
		{
			Dispose();
		}
	}

	public void Dispose()
	{
		GameManager gameManager = world;
		IDisposable owned = lease;
		world = null;
		lease = null;
		revision++;
		try
		{
			if ((object)gameManager != null)
			{
				gameManager.UnloadingLevel -= BeforeUnload;
				gameManager.GameStateChange -= StateChanged;
			}
		}
		finally
		{
			Release(owned);
		}
	}

	private void Release(IDisposable? owned)
	{
		NativeContext.Lease lease = default;
		try
		{
			if (owned != null)
			{
				lease = EnterWorld();
			}
		}
		finally
		{
			try
			{
				owned?.Dispose();
			}
			finally
			{
				lease.Dispose();
			}
		}
	}
}
