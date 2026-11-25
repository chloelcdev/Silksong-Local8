namespace Local8.Silksong.Native;

internal abstract class StoryEquipmentBackend
{
	internal abstract void Apply(PlayerSlot player, string crest, bool temporary, bool removeTools);
}
