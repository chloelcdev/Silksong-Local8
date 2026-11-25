using System;

namespace Local8.Silksong.Core;

internal static class ReviewedBuilds
{
	private static readonly GameBuildProfile[] Profiles = new GameBuildProfile[1]
	{
		new GameBuildProfile("1.0.30000", "70713bb2b1f1b0c4c6b7007fa6a8446cf79818cb5e308c48c094c4d1de7114bb", "steam-1.0.30000", 1)
	};

	internal static GameBuildProfile Select(string version, string hash)
	{
		GameBuildProfile[] profiles = Profiles;
		for (int i = 0; i < profiles.Length; i++)
		{
			GameBuildProfile result = profiles[i];
			if (string.Equals(version, result.Version, StringComparison.Ordinal) && string.Equals(hash, result.AssemblyHash, StringComparison.OrdinalIgnoreCase))
			{
				return result;
			}
		}
		throw new NotSupportedException("Silksong " + version + ": la DLL del juego no coincide con una base revisada. Hace falta adaptar esta actualización; F8 permite capturar el diagnóstico.");
	}
}
