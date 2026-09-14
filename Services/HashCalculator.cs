using System;
using System.Buffers.Binary;
using System.IO;

namespace OpenSubtitlesDownloader.Services;

public static class HashCalculator
{
    private const int ChunkSize = 65536;

    public static string ComputeHash(string filePath)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("Video file not found.", filePath);

        long fileSize = new FileInfo(filePath).Length;
        
        // OpenSubtitles hash requires the file to be at least 128 KB
        if (fileSize < ChunkSize * 2)
            return string.Empty;

        ulong hash = (ulong)fileSize;

        using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            byte[] buffer = new byte[ChunkSize];

            // Read the first 64KB
            int bytesRead = fs.Read(buffer, 0, ChunkSize);
            for (int i = 0; i < bytesRead && i + 8 <= bytesRead; i += 8)
            {
                hash += BinaryPrimitives.ReadUInt64LittleEndian(buffer.AsSpan(i, 8));
            }

            // Read the last 64KB
            fs.Seek(-ChunkSize, SeekOrigin.End);
            bytesRead = fs.Read(buffer, 0, ChunkSize);
            for (int i = 0; i < bytesRead && i + 8 <= bytesRead; i += 8)
            {
                hash += BinaryPrimitives.ReadUInt64LittleEndian(buffer.AsSpan(i, 8));
            }
        }

        // Return as 16-character hex string
        return $"{hash:x16}";
    }
}
