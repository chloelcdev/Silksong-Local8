namespace Local8.Silksong.Core;

internal sealed class CameraModeOwnership
{
	internal sealed class Claim
	{
		internal readonly int Previous;

		internal readonly int Applied;

		internal long Revision;

		internal bool Released;

		internal readonly Claim? Parent;

		internal Claim(int previous, int applied, long revision, Claim? parent)
		{
			Previous = previous;
			Applied = applied;
			Revision = revision;
			Parent = parent;
		}
	}

	internal readonly struct Request
	{
		internal readonly int Previous;

		internal readonly long Revision;

		internal readonly Claim? Owner;

		internal readonly Claim? Parent;

		internal Request(int previous, long revision, Claim? owner, Claim? parent)
		{
			Previous = previous;
			Revision = revision;
			Owner = owner;
			Parent = parent;
		}
	}

	private long revision;

	private Claim? owner;

	internal void Changed()
	{
		revision++;
	}

	internal bool Controlled(int current)
	{
		if (owner != null && !owner.Released && owner.Revision == revision)
		{
			return owner.Applied == current;
		}
		return false;
	}

	internal Request Prepare(int current)
	{
		return new Request(Controlled(current) ? owner.Previous : current, revision, owner, Controlled(current) ? owner : null);
	}

	internal Claim? Capture(Request request, int applied)
	{
		if (revision == request.Revision + 1)
		{
			if (owner == request.Owner)
			{
				goto IL_003d;
			}
			if (owner == null)
			{
				Claim? claim = request.Owner;
				if (claim != null && claim.Released)
				{
					goto IL_003d;
				}
			}
		}
		return null;
		IL_003d:
		Claim claim2 = request.Parent;
		while (claim2 != null && claim2.Released)
		{
			claim2 = claim2.Parent;
		}
		if (claim2 == null || claim2.Applied != applied)
		{
			claim2 = null;
		}
		return owner = new Claim(request.Previous, applied, revision, claim2);
	}

	internal bool Release(Claim claim, int current, out int previous)
	{
		previous = claim.Previous;
		if (claim.Released)
		{
			return false;
		}
		claim.Released = true;
		if (owner != claim)
		{
			return false;
		}
		owner = null;
		if (claim.Revision != revision || current != claim.Applied)
		{
			return false;
		}
		Claim parent = claim.Parent;
		while (parent != null && parent.Released)
		{
			parent = parent.Parent;
		}
		if (parent != null)
		{
			owner = parent;
			parent.Revision = revision;
			previous = parent.Applied;
		}
		return true;
	}
}
