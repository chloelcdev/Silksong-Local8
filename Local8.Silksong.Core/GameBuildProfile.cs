namespace Local8.Silksong.Core;

internal readonly struct GameBuildProfile
{
	internal readonly string Version;

	internal readonly string AssemblyHash;

	internal readonly string Adapter;

	internal readonly int SaveSchema;

	internal GameBuildProfile(string version, string hash, string adapter, int saveSchema)
	{
		Version = version;
		AssemblyHash = hash;
		Adapter = adapter;
		SaveSchema = saveSchema;
	}
}
