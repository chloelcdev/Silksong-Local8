using System;
using System.IO;
using System.Text;
using Local8.Silksong.Core;
using Newtonsoft.Json;

namespace Local8.Silksong.Diagnostics;

internal sealed class TraceJournal : IDisposable
{
	private readonly string current;

	private readonly string previous;

	private readonly long limit;

	private StreamWriter? writer;

	private long bytes;

	internal long LastSequence { get; private set; }

	internal long Missing { get; private set; }

	internal int Rotations { get; private set; }

	internal TraceJournal(string directory, long byteLimit = 8388608L, long initialSequence = 0L)
	{
		if (byteLimit < 2048 || initialSequence < 0)
		{
			throw new ArgumentOutOfRangeException("byteLimit");
		}
		limit = byteLimit;
		LastSequence = initialSequence;
		Directory.CreateDirectory(directory);
		current = Path.Combine(directory, "Local8-activity-current.jsonl");
		previous = Path.Combine(directory, "Local8-activity-previous.jsonl");
		if (File.Exists(current))
		{
			Rotate();
		}
	}

	private void Rotate()
	{
		writer?.Dispose();
		writer = null;
		if (File.Exists(current))
		{
			if (File.Exists(previous))
			{
				File.Delete(previous);
			}
			File.Move(current, previous);
			Rotations++;
		}
		bytes = 0L;
	}

	private void Line(object value)
	{
		string text = JsonConvert.SerializeObject(value, Formatting.None);
		int num = Encoding.UTF8.GetByteCount(text) + 1;
		if (num > limit)
		{
			throw new InvalidDataException("La entrada excede el límite del historial.");
		}
		if (bytes + num > limit)
		{
			Rotate();
		}
		if (writer == null)
		{
			writer = new StreamWriter(new FileStream(current, FileMode.Append, FileAccess.Write, FileShare.Read), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), 16384)
			{
				NewLine = "\n"
			};
		}
		writer.WriteLine(text);
		bytes += num;
	}

	internal void Append(TraceEntry[] entries)
	{
		foreach (TraceEntry traceEntry in entries)
		{
			if (traceEntry.Sequence > LastSequence)
			{
				if (traceEntry.Sequence > LastSequence + 1)
				{
					long num = traceEntry.Sequence - LastSequence - 1;
					Missing += num;
					Line(new
					{
						Kind = "history-gap",
						Missing = num,
						NextSequence = traceEntry.Sequence
					});
				}
				Line(traceEntry);
				LastSequence = traceEntry.Sequence;
			}
		}
	}

	internal void Flush()
	{
		writer?.Flush();
	}

	public void Dispose()
	{
		StreamWriter? streamWriter = writer;
		writer = null;
		streamWriter?.Dispose();
	}
}
