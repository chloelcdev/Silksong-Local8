using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Local8.Silksong.Core;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Local8.Silksong.Native;

internal sealed class LiveClothMasks
{
	private sealed class Entry
	{
		internal readonly Texture2D Source;

		internal readonly int Width;

		internal readonly int Height;

		internal Texture2D? Mask;

		internal Task<byte[]?>? Work;

		internal string State = "waiting for cloak mask";

		internal Entry(Texture2D source)
		{
			Source = source;
			Width = source.width;
			Height = source.height;
		}
	}

	private const int MaxEntries = 24;

	private const int MaxPixels = 16777216;

	private const int MaxBytes = 33554432;

	private readonly Dictionary<Texture2D, Entry> entries = new Dictionary<Texture2D, Entry>(ReferenceComparer<Texture2D>.Instance);

	private readonly Queue<Entry> waiting = new Queue<Entry>();

	private readonly List<Entry> retired = new List<Entry>();

	private Entry? active;

	private int bytes;

	private float nextCleanup;

	private bool? supported;

	internal Texture2D? Request(Texture2D source, out string state)
	{
		if (entries.TryGetValue(source, out Entry value))
		{
			state = value.State;
			return value.Mask;
		}
		bool valueOrDefault = supported == true;
		if (!supported.HasValue)
		{
			valueOrDefault = SystemInfo.supportsAsyncGPUReadback && SystemInfo.SupportsTextureFormat(TextureFormat.R8);
			supported = valueOrDefault;
		}
		if (!supported.Value)
		{
			state = "cloak readback unavailable";
			return null;
		}
		if (entries.Count >= 24 || (long)source.width * (long)source.height > 16777216)
		{
			state = "cloak mask budget";
			return null;
		}
		Entry entry = new Entry(source);
		entries.Add(source, entry);
		waiting.Enqueue(entry);
		state = entry.State;
		return null;
	}

	internal void Tick(float now)
	{
		if (now >= nextCleanup)
		{
			nextCleanup = now + 2f;
			foreach (Entry value in entries.Values)
			{
				if (!value.Source)
				{
					retired.Add(value);
				}
			}
			foreach (Entry item in retired)
			{
				entries.Remove(item.Source);
				if ((bool)item.Mask)
				{
					bytes -= item.Width * item.Height;
					UnityEngine.Object.Destroy(item.Mask);
				}
			}
			retired.Clear();
		}
		if (active != null)
		{
			Task<byte[]> work = active.Work;
			if (work == null || !work.IsCompleted)
			{
				return;
			}
			Entry entry = active;
			active = null;
			try
			{
				byte[] result = work.GetAwaiter().GetResult();
				if (!Current(entry))
				{
					return;
				}
				if (result == null)
				{
					entry.State = "no red cloak pixels";
					return;
				}
				if (bytes + result.Length > 33554432)
				{
					entry.State = "cloak mask budget";
					return;
				}
				Texture2D texture2D = null;
				try
				{
					texture2D = new Texture2D(entry.Width, entry.Height, TextureFormat.R8, mipChain: false, linear: true)
					{
						name = "Local8.LiveCloakMask",
						wrapMode = TextureWrapMode.Clamp,
						filterMode = FilterMode.Bilinear,
						hideFlags = HideFlags.HideAndDontSave
					};
					texture2D.LoadRawTextureData(result);
					texture2D.Apply(updateMipmaps: false, makeNoLongerReadable: true);
					entry.Mask = texture2D;
					entry.State = "generated cloak mask";
					bytes += result.Length;
					texture2D = null;
					return;
				}
				finally
				{
					if ((bool)texture2D)
					{
						UnityEngine.Object.Destroy(texture2D);
					}
				}
			}
			catch (Exception)
			{
				entry.State = "cloak mask upload failed";
				return;
			}
			finally
			{
				entry.Work = null;
			}
		}
		while (waiting.Count > 0)
		{
			Entry entry2 = waiting.Dequeue();
			if (!Current(entry2))
			{
				continue;
			}
			if (bytes + entry2.Width * entry2.Height > 33554432)
			{
				entry2.State = "cloak mask budget";
				continue;
			}
			active = entry2;
			try
			{
				AsyncGPUReadback.Request(entry2.Source, 0, GraphicsFormat.R8G8B8A8_SRGB, (AsyncGPUReadbackRequest request) =>
				{
					Read(entry2, request);
				});
				break;
			}
			catch (Exception)
			{
				entry2.State = "cloak readback failed";
				active = null;
				break;
			}
		}
	}

	private bool Current(Entry entry)
	{
		if ((bool)entry.Source && entries.TryGetValue(entry.Source, out Entry value))
		{
			return value == entry;
		}
		return false;
	}

	private void Read(Entry entry, AsyncGPUReadbackRequest request)
	{
		if (active != entry)
		{
			return;
		}
		if (!Current(entry))
		{
			active = null;
			return;
		}
		try
		{
			if (request.hasError || request.width != entry.Width || request.height != entry.Height)
			{
				entry.State = "cloak readback failed";
				active = null;
				return;
			}
			NativeArray<Color32> data = request.GetData<Color32>();
			if (data.Length != entry.Width * entry.Height)
			{
				entry.State = "cloak readback size mismatch";
				active = null;
				return;
			}
			Color32[] pixels = data.ToArray();
			entry.Work = Task.Run(() => Classify(pixels));
		}
		catch (Exception)
		{
			entry.State = "cloak readback failed";
			active = null;
		}
	}

	private static byte[]? Classify(Color32[] pixels)
	{
		byte[] array = new byte[pixels.Length];
		bool flag = false;
		for (int i = 0; i < pixels.Length; i++)
		{
			Color32 color = pixels[i];
			flag |= (array[i] = CloakPixel.RedWeight(color.r, color.g, color.b, color.a)) != 0;
		}
		if (!flag)
		{
			return null;
		}
		return array;
	}

	internal void Reset()
	{
		foreach (Entry value in entries.Values)
		{
			if ((bool)value.Mask)
			{
				UnityEngine.Object.Destroy(value.Mask);
			}
		}
		entries.Clear();
		waiting.Clear();
		retired.Clear();
		bytes = 0;
		nextCleanup = 0f;
	}
}
