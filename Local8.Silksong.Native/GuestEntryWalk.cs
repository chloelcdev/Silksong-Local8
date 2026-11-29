using System.Collections;
using UnityEngine;

namespace Local8.Silksong.Native;

// The game walks the main Hornet a short way into a room from a side entrance (EnterScene:
// transition_vel = run speed * direction for 0.33 s with the run animation). Guests were released
// at the entrance standing still (their departure speed is 0 after waiting at a party exit), so
// only P1 walked in. A guest released at a side entrance with no speed now gets the same walk.
internal static class GuestEntryWalk
{
	internal static void Start(LocalSession s, PlayerSlot p, int direction)
	{
		if (direction == 0 || !p.Hero || !s.IsCurrent(p))
		{
			return;
		}
		p.Hero.StartCoroutine(Walk(s, p, p.Handle, direction));
		s.ReportFlow("arrival", "walk-in started side=" + direction, p.Index + 1);
	}

	private static IEnumerator Walk(LocalSession s, PlayerSlot p, Core.ActorHandle handle, int direction)
	{
		HeroController hero = p.Hero;
		bool relinquished = false;
		try
		{
			using (s.Context.Enter(p))
			{
				if (!hero.controlReqlinquished)
				{
					hero.RelinquishControl();
					relinquished = true;
				}
				if (direction > 0)
				{
					hero.FaceRight();
				}
				else
				{
					hero.FaceLeft();
				}
				hero.GetComponent<HeroAnimationController>()?.PlayClip("Run");
			}
			float speed = hero.GetRunSpeed() * (float)direction;
			float end = Time.time + 0.33f;
			while (Time.time < end && (bool)hero && p.Handle == handle && s.IsCurrent(p))
			{
				Vector2 linearVelocity = hero.Body.linearVelocity;
				hero.Body.linearVelocity = new Vector2(speed, linearVelocity.y);
				yield return new WaitForFixedUpdate();
			}
		}
		finally
		{
			if (relinquished && (bool)hero && p.Handle == handle && s.IsCurrent(p) && hero.controlReqlinquished)
			{
				using (s.Context.Enter(p))
				{
					hero.RegainControl();
				}
			}
		}
	}
}
