using System.Collections.Generic;
using UnityEngine;

namespace Local8.Silksong.Native;

// SharedWeakness hands a guest back plain input during a native weak walk it cannot replicate (no
// walk graph — e.g. the Bonetown approach to the Chapel Maid), so P2 ran at full speed while P1
// limped. Such guests are now puppeted: they steer with their own left/right, but move at the
// owner's weak-walk speed and show the owner's current weak walk / idle clips, until SharedWeakness
// re-acquires them when the walk ends.
internal static class WeakWalkPuppet
{
	private sealed class State
	{
		internal bool Relinquished;

		internal string? Clip;
	}

	private static readonly Dictionary<PlayerSlot, State> puppets = new Dictionary<PlayerSlot, State>();

	private static readonly List<PlayerSlot> buffer = new List<PlayerSlot>();

	private static float ownerSpeed = 2.5f;

	private static string walkClip = "Weak Walk";

	private static string idleClip = "Weak Walk Idle";

	internal static void Tick(LocalSession s)
	{
		if (ShadowScripts.Enabled(s))
		{
			// Unsupported weak walks are run by per-player script copies (ShadowScripts) instead.
			foreach (PlayerSlot item0 in new List<PlayerSlot>(puppets.Keys))
			{
				Stop(s, item0);
			}
			return;
		}
		buffer.Clear();
		PlayerSlot? owner = (s.Bound ? SharedWeakness.PuppetWalkers(s, buffer) : null);
		foreach (PlayerSlot item in new List<PlayerSlot>(puppets.Keys))
		{
			if (!buffer.Contains(item))
			{
				Stop(s, item);
			}
		}
		if (owner == null || buffer.Count == 0 || !owner.Hero)
		{
			return;
		}
		// Learn the owner's weak-walk speed and clips while the scene drives them.
		float num = Mathf.Abs(owner.Hero.Body.linearVelocity.x);
		string? text = owner.Hero.GetComponent<tk2dSpriteAnimator>()?.CurrentClip?.name;
		if (num > 0.2f)
		{
			ownerSpeed = Mathf.Lerp(ownerSpeed, num, 0.2f);
			if (text != null)
			{
				walkClip = text;
			}
		}
		else if (text != null)
		{
			idleClip = text;
		}
		foreach (PlayerSlot item2 in buffer)
		{
			Drive(s, item2);
		}
	}

	private static void Drive(LocalSession s, PlayerSlot p)
	{
		if (!s.IsCurrent(p) || !p.Hero || p.Actions == null)
		{
			return;
		}
		HeroController hero = p.Hero;
		if (!puppets.TryGetValue(p, out State value))
		{
			value = (puppets[p] = new State());
			using (s.Context.Enter(p))
			{
				if (!hero.controlReqlinquished)
				{
					hero.RelinquishControl();
					value.Relinquished = true;
				}
				hero.StopAnimationControl();
			}
			s.ReportFlow("weak-walk", "puppeting unsupported native weak walk at the owner's pace", p.Index + 1);
		}
		int num = (p.Actions.Right.IsPressed ? 1 : 0) - (p.Actions.Left.IsPressed ? 1 : 0);
		Vector2 linearVelocity = hero.Body.linearVelocity;
		hero.Body.linearVelocity = new Vector2((float)num * ownerSpeed, linearVelocity.y);
		using (s.Context.Enter(p))
		{
			if (num > 0 && !hero.cState.facingRight)
			{
				hero.FaceRight();
			}
			else if (num < 0 && hero.cState.facingRight)
			{
				hero.FaceLeft();
			}
		}
		string text = ((num != 0) ? walkClip : idleClip);
		if (value.Clip != text)
		{
			tk2dSpriteAnimator? animator = hero.GetComponent<tk2dSpriteAnimator>();
			tk2dSpriteAnimationClip? clip = animator?.GetClipByName(text);
			if (clip != null)
			{
				animator.Play(clip);
				value.Clip = text;
			}
		}
	}

	private static void Stop(LocalSession s, PlayerSlot p)
	{
		State state = puppets[p];
		puppets.Remove(p);
		if (!s.IsCurrent(p) || !p.Hero)
		{
			return;
		}
		using (s.Context.Enter(p))
		{
			if (state.Relinquished && p.Hero.controlReqlinquished)
			{
				p.Hero.RegainControl();
			}
			p.Hero.StartAnimationControlToIdle();
		}
		s.ReportFlow("weak-walk", "stopped puppeting (walk ended or SharedWeakness took over)", p.Index + 1);
	}

	internal static void Clear()
	{
		puppets.Clear();
	}
}
