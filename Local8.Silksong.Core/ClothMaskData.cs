using System.IO;
using System.IO.Compression;
using System.Text;

namespace Local8.Silksong.Core;

internal sealed class ClothMaskData
{
	internal readonly int Width;

	internal readonly int Height;

	internal readonly byte[] Blocks;

	internal readonly bool IsBc4;

	private ClothMaskData(int width, int height, byte[] blocks, bool bc4)
	{
		Width = width;
		Height = height;
		Blocks = blocks;
		IsBc4 = bc4;
	}

	internal static ClothMaskData Read(Stream stream)
	{
		using BinaryReader binaryReader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
		uint num = binaryReader.ReadUInt32();
		bool flag = num == 827147084;
		if (!flag && num != 843924300)
		{
			throw new InvalidDataException("Cloth mask header changed.");
		}
		int num2 = binaryReader.ReadInt32();
		int num3 = binaryReader.ReadInt32();
		int num4 = binaryReader.ReadInt32();
		if (num2 < 1 || num3 < 1 || num2 > 4096 || num3 > 4096 || (flag && (num2 % 4 != 0 || num3 % 4 != 0)) || num4 != (long)num2 * (long)num3 / ((!flag) ? 1 : 2))
		{
			throw new InvalidDataException("Cloth mask size is invalid.");
		}
		byte[] array = new byte[num4];
		using DeflateStream deflateStream = new DeflateStream(stream, CompressionMode.Decompress, leaveOpen: true);
		int num5;
		for (int i = 0; i < num4; i += num5)
		{
			num5 = deflateStream.Read(array, i, num4 - i);
			if (num5 == 0)
			{
				throw new InvalidDataException("Cloth mask is incomplete.");
			}
		}
		if (deflateStream.ReadByte() != -1)
		{
			throw new InvalidDataException("Cloth mask exceeds its declared size.");
		}
		return new ClothMaskData(num2, num3, array, flag);
	}

	internal byte[] Expand()
	{
		if (!IsBc4)
		{
			return (byte[])Blocks.Clone();
		}
		byte[] array = new byte[Width * Height];
		byte[] array2 = new byte[8];
		int num = 0;
		for (int i = 0; i < Height; i += 4)
		{
			for (int j = 0; j < Width; j += 4)
			{
				array2[0] = Blocks[num];
				array2[1] = Blocks[num + 1];
				if (array2[0] > array2[1])
				{
					for (int k = 1; k < 7; k++)
					{
						array2[k + 1] = (byte)(((7 - k) * array2[0] + k * array2[1]) / 7);
					}
				}
				else
				{
					for (int l = 1; l < 5; l++)
					{
						array2[l + 1] = (byte)(((5 - l) * array2[0] + l * array2[1]) / 5);
					}
					array2[6] = 0;
					array2[7] = byte.MaxValue;
				}
				ulong num2 = 0uL;
				for (int m = 0; m < 6; m++)
				{
					num2 |= (ulong)Blocks[num + 2 + m] << 8 * m;
				}
				for (int n = 0; n < 4; n++)
				{
					for (int num3 = 0; num3 < 4; num3++)
					{
						array[(i + n) * Width + j + num3] = array2[(uint)(num2 & 7)];
						num2 >>= 3;
					}
				}
				num += 8;
			}
		}
		return array;
	}
}
