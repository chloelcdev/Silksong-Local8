namespace Local8.Silksong.Diagnostics;

internal sealed class FrameSummary
{
	public int count { get; }

	public float medianFrameDeltaMs { get; }

	public float p95FrameDeltaMs { get; }

	public float maxFrameDeltaMs { get; }

	public string note => "Recent frame deltas before capture; no claim about Local8 cooperative performance.";

	internal FrameSummary(int count, float median, float p95, float max)
	{
		this.count = count;
		medianFrameDeltaMs = median;
		p95FrameDeltaMs = p95;
		maxFrameDeltaMs = max;
	}
}
