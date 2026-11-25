namespace Local8.Silksong.Native;

internal abstract class NailClashBackend
{
	internal abstract bool Read(object contact, out AlliedSlash slash);

	internal abstract bool Current(AlliedSlash slash);
}
