namespace Local8.Silksong.Core;

internal readonly struct PartyNotice
{
	internal readonly int Slot;

	internal readonly PartyNoticeKind Kind;

	internal PartyNotice(int slot, PartyNoticeKind kind)
	{
		Slot = slot;
		Kind = kind;
	}
}
