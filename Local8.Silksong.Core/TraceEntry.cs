namespace Local8.Silksong.Core;

internal sealed class TraceEntry
{
	public long Sequence { get; }

	public double Seconds { get; }

	public int Player { get; }

	public string Kind { get; }

	public string Detail { get; }

	internal int Cost => Kind.Length + Detail.Length + 80;

	internal TraceEntry(long sequence, double seconds, int player, string kind, string detail)
	{
		Sequence = sequence;
		Seconds = seconds;
		Player = player;
		Kind = kind;
		Detail = detail;
	}
}
