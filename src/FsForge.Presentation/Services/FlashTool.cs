using FsForge.Core.Images;
using FsForge.Core.Tar;

namespace FsForge.Presentation.Services;

/// <summary>
/// FlashTool (https://github.com/alexsys87/FlashTool), the program that writes images to SD cards, USB sticks and
/// disks sector by sector. FsForge hands it the file of the open image: "FlashTool.exe &lt;image&gt;" opens the image on
/// its "Write image" page. The application finds and starts it; tests use a fake.
/// </summary>
public interface IFlashTool
{
    /// <summary>
    /// FlashTool.exe: the configured file (or FlashTool.exe in the configured folder) when it exists, otherwise an
    /// installed copy; null when there is none.
    /// </summary>
    string? Find(string? configuredPath);

    /// <summary>Starts FlashTool with the image (it asks for administrator rights itself).</summary>
    void Open(string executable, string imagePath);
}

/// <summary>Which images FlashTool can write.</summary>
public static class FlashToolSupport
{
    public static Uri ReleasesPage => new("https://github.com/alexsys87/FlashTool/releases");

    /// <summary>
    /// A whole disk image (partition table and partitions), or an image of a filesystem that lives on a block device
    /// (SD card, USB stick, partition), as a plain file or compressed in a way FlashTool unpacks (gz, xz, zst, bz2,
    /// zip, 7z). Archives of files (tar, cpio), flash filesystems for raw NAND and NOR (UBI, UBIFS, JFFS2), Android
    /// containers and router firmware are not images of a block device.
    /// </summary>
    public static bool CanWrite(ImageDocument doc)
    {
        if (doc.OuterCompression == ArchiveCompression.Lz4 || doc.Archive?.Kind == ArchiveCompression.Lz4) return false;
        if (doc.Container is not null) return true;
        if (doc.Android is not null || doc.AndroidSparse || doc.Firmware is not null || doc.Ubi is not null || doc.EmbeddedOffset > 0) return false;
        return doc.Format is ImageFormat.Ext or ImageFormat.SquashFs or ImageFormat.Erofs or ImageFormat.F2fs
            or ImageFormat.Fat or ImageFormat.ExFat or ImageFormat.Cramfs or ImageFormat.Romfs;
    }
}
