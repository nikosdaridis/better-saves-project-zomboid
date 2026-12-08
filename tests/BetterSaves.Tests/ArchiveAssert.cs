using System.IO.Compression;
using BetterSaves.Domain;

namespace BetterSaves.Tests;

internal static class ArchiveAssert
{
    public static void HoldsExactlyTheFolder(string archivePath, string directoryPath)
    {
        Dictionary<string, byte[]> folderContentMap = TestWorkspace.ReadTree(directoryPath);
        using ZipArchive archive = ZipFile.OpenRead(archivePath);
        int archivedFileCount = 0;

        foreach (ZipArchiveEntry archiveEntry in archive.Entries)
        {
            if (archiveEntry.FullName.EndsWith('/') || archiveEntry.FullName.StartsWith(BackupManifest.ARCHIVE_METADATA_PREFIX, StringComparison.Ordinal))
            {
                continue;
            }

            Assert.True(folderContentMap.TryGetValue(archiveEntry.FullName, out byte[]? folderContent), $"The archive holds {archiveEntry.FullName}, which the folder does not.");
            Assert.Equal(folderContent, ReadContent(archiveEntry));
            archivedFileCount++;
        }

        Assert.Equal(folderContentMap.Count, archivedFileCount);
    }

    public static byte[] ReadContent(ZipArchiveEntry? archiveEntry)
    {
        Assert.NotNull(archiveEntry);

        using Stream entryStream = archiveEntry.Open();
        using MemoryStream content = new();
        entryStream.CopyTo(content);
        return content.ToArray();
    }

    public static void FlipByte(string filePath, long position)
    {
        using FileStream file = new(filePath, FileMode.Open, FileAccess.ReadWrite);
        file.Position = position;
        int original = file.ReadByte();
        file.Position = position;
        file.WriteByte((byte)~original);
    }
}
