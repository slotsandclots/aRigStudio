using System.Buffers.Binary;
using System.IO.Compression;

namespace Studio;

// RGB8, top row first, matching the portrait's glTF texture coordinates.
internal static class PortraitPng
{
    public static byte[] Encode(Surface surface)
    {
        int width = surface.W, height = surface.H;
        if (width <= 0 || height <= 0 || surface.Pixels is not { } pixels ||
            pixels.Length != (long)width * height)
            throw new InvalidDataException("Invalid portrait image dimensions.");

        using var png = new MemoryStream();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;
        header[9] = 2; // Truecolor without alpha.
        Chunk(png, "IHDR"u8, header);
        Chunk(png, "sRGB"u8, [0]);

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            var row = new byte[checked(1 + width * 3)]; // Byte zero selects the None filter.
            int i = 0;
            for (int y = 0; y < height; y++)
            {
                for (int x = 1; x < row.Length; x += 3)
                {
                    int rgb = pixels[i++];
                    row[x] = (byte)(rgb >> 16);
                    row[x + 1] = (byte)(rgb >> 8);
                    row[x + 2] = (byte)rgb;
                }
                zlib.Write(row);
            }
        }
        Chunk(png, "IDAT"u8, compressed.GetBuffer().AsSpan(0, (int)compressed.Length));
        Chunk(png, "IEND"u8, []);
        return png.ToArray();
    }

    static void Chunk(Stream stream, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
        stream.Write(word);
        stream.Write(type);
        stream.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(word, ~Crc(Crc(uint.MaxValue, type), data));
        stream.Write(word);
    }

    static uint Crc(uint crc, ReadOnlySpan<byte> bytes)
    {
        foreach (byte value in bytes)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xedb88320u);
        }
        return crc;
    }
}
