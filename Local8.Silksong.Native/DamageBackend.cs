namespace Local8.Silksong.Native;

internal abstract class DamageBackend
{
	internal abstract bool Active { get; }

	internal abstract LocalSettings Settings { get; }

	internal abstract int Living { get; }

	internal virtual bool DiagnosticEnabled => false;

	internal abstract bool Owned(object? source);

	internal abstract bool Retired(object? source);

	internal virtual void RecordCombat(string detail)
	{
	}

	internal virtual string TargetName(HealthManager target)
	{
		return target.GetType().Name;
	}

	internal virtual int SourcePlayer(object? source)
	{
		return 0;
	}

	internal virtual void AddTag(TagDamageTaker target, DamageTag tag, int amount)
	{
		target.AddDamageTagToStack(tag, amount);
	}
}
