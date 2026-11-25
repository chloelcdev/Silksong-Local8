namespace Local8.Silksong.UI;

internal abstract class TitleInputBackend
{
	internal abstract object? Current { get; }

	internal abstract bool Enabled(object target);

	internal abstract void Set(object target, bool value);
}
