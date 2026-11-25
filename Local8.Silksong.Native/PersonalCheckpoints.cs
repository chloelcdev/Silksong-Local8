using System;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PersonalCheckpoints
{
	private sealed class Sample
	{
		internal ActorPreparation Identity;

		internal readonly Vector3[] Points = new Vector3[32];

		internal int Count;

		internal int Next;

		internal int Written;

		internal int Rejected;

		internal string Result = "no grounded step";

		internal Vector3 Point => Points[(Next + 32 - 1) % 32];
	}

	private sealed class NativeBackend : CheckpointBackend
	{
		private readonly LocalSession s;

		internal NativeBackend(LocalSession s)
		{
			this.s = s;
		}

		internal override bool Available(PlayerSlot p)
		{
			if (s.GameplayAllowed && p.Alive && (bool)p.Hero.Body && p.Hero.Body.simulated && p.Hero.cState.onGround && !p.Hero.cState.transitioning && !p.Hero.cState.hazardDeath && !p.Hero.cState.hazardRespawning && !p.Hero.cState.isInCutsceneMovement && !p.Hero.controlReqlinquished && !p.Data.atBench && !HazardRespawnTrigger.IsSuppressed && !s.Sequences.Cinematic && !s.Transports.Has(p))
			{
				return !s.Rescue.IsGhost(p);
			}
			return false;
		}

		internal override bool Find(PlayerSlot p, out Vector3 point)
		{
			return s.Landing.Checkpoint(p, out point);
		}

		internal override bool Supports(PlayerSlot p, Vector3 point)
		{
			return s.Landing.Standing(point, p);
		}

		internal override void Write(PlayerSlot p, Vector3 point)
		{
			ActorPreparation actorPreparation = new ActorPreparation(s, p);
			actorPreparation.Require();
			p.Hero.SetHazardRespawn(point, p.Hero.cState.facingRight);
			actorPreparation.Require();
		}
	}

	private readonly LocalSession s;

	private readonly CheckpointBackend backend;

	private readonly Sample?[] samples = new Sample[8];

	internal const int Capacity = 32;

	internal PersonalCheckpoints(LocalSession s, CheckpointBackend? backend = null)
	{
		this.s = s;
		this.backend = backend ?? new NativeBackend(s);
	}

	private bool Eligible(PlayerSlot p)
	{
		if (p.Requested && p.Ready && !p.Down && !p.Suspended && !p.WaitingForExit && p.Connected && s.IsCurrent(p))
		{
			return backend.Available(p);
		}
		return false;
	}

	internal void Tick(PlayerSlot p, float now)
	{
		if (!PartyMath.Finite(now) || now < p.LastSafeCheck || !Eligible(p))
		{
			return;
		}
		p.LastSafeCheck = now + 0.25f;
		ActorPreparation identity = new ActorPreparation(s, p);
		if (!backend.Find(p, out var point) || !identity.Current || !Eligible(p))
		{
			if (identity.Current)
			{
				Sample sample = samples[p.Index];
				if (sample != null)
				{
					sample.Rejected++;
					sample.Result = "ground probe rejected";
				}
			}
			return;
		}
		using (s.Context.Enter(p))
		{
			backend.Write(p, point);
			if (identity.Current && Eligible(p))
			{
				p.SafePoint = point;
				p.HasSafePoint = true;
				ref Sample reference = ref samples[p.Index];
				Sample sample2 = reference ?? (reference = new Sample());
				if (!sample2.Identity.Current)
				{
					sample2.Count = (sample2.Next = (sample2.Written = (sample2.Rejected = 0)));
					sample2.Identity = identity;
				}
				if (sample2.Count > 0 && ((Vector2)(sample2.Point - point)).sqrMagnitude < 0.01f)
				{
					sample2.Points[(sample2.Next + 32 - 1) % 32] = point;
				}
				else
				{
					sample2.Points[sample2.Next] = point;
					sample2.Next = (sample2.Next + 1) % 32;
					sample2.Count = Math.Min(32, sample2.Count + 1);
				}
				sample2.Written++;
				sample2.Result = "grounded step recorded";
			}
		}
	}

	internal bool Try(PlayerSlot p, out Vector3 point)
	{
		Sample sample = samples[p.Index];
		point = sample?.Point ?? default(Vector3);
		if (p.HasSafePoint)
		{
			return sample?.Identity.Current ?? false;
		}
		return false;
	}

	internal bool TrySupported(PlayerSlot p, out Vector3 point)
	{
		point = default;
		Sample sample = samples[p.Index];
		if (sample == null || !p.HasSafePoint || !p.Requested || !p.Ready || !sample.Identity.Current)
		{
			return false;
		}
		for (int i = 0; i < sample.Count; i++)
		{
			Vector3 vector = sample.Points[(sample.Next + 32 - 1 - i) % 32];
			bool flag = backend.Supports(p, vector);
			if (!p.Requested || !p.Ready || !sample.Identity.Current || samples[p.Index] != sample)
			{
				return false;
			}
			if (flag)
			{
				point = vector;
				sample.Result = "verified personal step age=" + i;
				return true;
			}
		}
		sample.Result = "no retained step is still supported";
		return false;
	}

	internal string Describe(PlayerSlot p)
	{
		Sample sample = samples[p.Index];
		if (sample != null)
		{
			return "steps=" + sample.Count + " writes=" + sample.Written + " rejected=" + sample.Rejected + " identity=" + sample.Identity.Current + " latest=" + sample.Point.ToString() + " result=" + sample.Result;
		}
		return "no personal footstep captured";
	}

	internal void Forget(PlayerSlot p)
	{
		samples[p.Index] = null;
		p.LastSafeCheck = 0f;
	}

	internal void Clear()
	{
		Array.Clear(samples, 0, samples.Length);
	}
}
