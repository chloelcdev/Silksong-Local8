namespace Local8.Silksong.Native;

internal static class EquipmentRestrictions
{
	internal static bool Forced(string? crest)
	{
		if (crest == "Cursed" || crest == "Cloakless")
		{
			return true;
		}
		return false;
	}

	internal static bool ProtectProfile(PlayerData data)
	{
		if (!Forced(data.CurrentCrestID))
		{
			return data.IsCurrentCrestTemp;
		}
		return true;
	}

	internal static string Reason(PlayerData data, ToolsActiveStates state, bool cursed)
	{
		if (cursed || data.CurrentCrestID == "Cursed")
		{
			return "El blasón maldito mantiene sus restricciones.";
		}
		if (data.CurrentCrestID == "Cloakless")
		{
			return "Recupera tus pertenencias para cambiar o reponer el equipo.";
		}
		if (data.IsCurrentCrestTemp || state != ToolsActiveStates.Active)
		{
			return "El equipo está reservado por una secuencia del juego.";
		}
		return "";
	}
}
