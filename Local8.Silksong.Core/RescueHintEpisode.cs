using System;

namespace Local8.Silksong.Core;

internal sealed class RescueHintEpisode
{
	private ActorHandle actor;

	private double away;

	private double home;

	private double shown;

	private bool fired;

	internal bool Active { get; private set; }

	internal double Opacity
	{
		get
		{
			if (!Active)
			{
				return 0.0;
			}
			return Math.Min(1.0, Math.Min(shown / 0.15, (5.0 - shown) / 0.35));
		}
	}

	internal void Observe(ActorHandle handle, bool outside, bool eligible, bool visible, double delta)
	{
		if (handle != actor)
		{
			Clear();
			actor = handle;
		}
		if (!visible || !PartyMath.Finite(delta) || delta < 0.0)
		{
			return;
		}
		delta = Math.Min(0.25, delta);
		if (!outside)
		{
			away = 0.0;
			Active = false;
			home += delta;
			if (home >= 1.5)
			{
				fired = false;
				shown = 0.0;
			}
			return;
		}
		home = 0.0;
		if (!eligible)
		{
			away = 0.0;
			Active = false;
			return;
		}
		away += delta;
		if (!fired && away >= 1.25)
		{
			Active = true;
			fired = true;
			shown = 0.0;
		}
	}

	internal void Present(double delta)
	{
		if (Active && PartyMath.Finite(delta) && !(delta < 0.0))
		{
			shown += Math.Min(0.25, delta);
			if (shown >= 5.0)
			{
				Active = false;
			}
		}
	}

	internal void Clear()
	{
		actor = default;
		away = (home = (shown = 0.0));
		bool flag = (Active = false);
		fired = flag;
	}
}
