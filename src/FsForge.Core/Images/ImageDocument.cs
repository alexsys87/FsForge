using System.Security.Cryptography;
using FsForge.Core.Android;
using FsForge.Core.Archives;
using FsForge.Core.Cpio;
using FsForge.Core.Cramfs;
using FsForge.Core.Erofs;
using FsForge.Core.Ext;
using FsForge.Core.F2fs;
using FsForge.Core.Romfs;
using FsForge.Core.SquashFs;
using FsForge.Core.Tar;
using FsForge.Core.ExFat;
using FsForge.Core.Fat;
using FsForge.Core.Firmware;
using FsForge.Core.Jffs2;
using FsForge.Core.Ubifs;

namespace FsForge.Core.Images;

public enum ImageFormat
{
    SquashFs,
    Ext,
    Tar,

    /// <summary>UBIFS, the filesystem of raw NAND and NOR flash; alone or in a volume of a UBI image.</summary>
    Ubifs,

    /// <summary>JFFS2, the log-structured filesystem of NOR (and older NAND) flash; little- or big-endian.</summary>
    Jffs2,

    /// <summary>FAT12/16/32 with long names: boot partitions of SD cards, EFI system partitions, USB sticks.</summary>
    Fat,
    ExFat,

    /// <summary>EROFS, the read-only filesystem with fixed-size compressed clusters (Android, container images, live systems).</summary>
    Erofs,

    /// <summary>A cpio archive (newc): the format of the Linux initramfs; gzip, xz or zstd compressed or not.</summary>
    Cpio,

    /// <summary>CramFS: the compressed read-only filesystem of older embedded Linux (zlib, blocks of a page).</summary>
    Cramfs,

    /// <summary>romfs: the minimal read-only filesystem of uClinux and boot loaders (no compression, no owners).</summary>
    Romfs,

    /// <summary>F2FS, the Flash-Friendly File System (Android userdata, some routers and single-board computers).</summary>
    F2fs,
}

/// <summary>How thoroughly a freshly written image is checked before it replaces the old file.</summary>
public enum VerifyLevel
{
    None,

    /// <summary>Read the new image back and compare names, types, sizes, modes and owners.</summary>
    Structure,

    /// <summary>Additionally compare the content of every file.</summary>
    Content,
}

/// <summary>Everything needed to write a tree as an image file.</summary>
public sealed class SaveOptions
{
    public ImageFormat Format { get; set; } = ImageFormat.SquashFs;
    public SquashFsOptions SquashFs { get; set; } = new();
    public ExtOptions Ext { get; set; } = new();
    public TarOptions Tar { get; set; } = new();
    public CpioOptions Cpio { get; set; } = new();
    public CramfsOptions Cramfs { get; set; } = new();
    public RomfsOptions Romfs { get; set; } = new();
    public F2fsOptions F2fs { get; set; } = new();
    public UbifsOptions Ubifs { get; set; } = new();
    public Jffs2Options Jffs2 { get; set; } = new();
    public FatOptions Fat { get; set; } = new();
    public ExFatOptions ExFat { get; set; } = new();
    public ErofsOptions Erofs { get; set; } = new();

    /// <summary>Geometry and volume of the UBI image that <see cref="NewUbi"/> asks for.</summary>
    public UbiOptions Ubi { get; set; } = new();

    /// <summary>
    /// Wrap the filesystem (UBIFS or SquashFS) into a new UBI image with one volume, as ubinize does.
    /// Has no effect when the document came from a UBI image that is being kept (<see cref="KeepContainer"/>).
    /// </summary>
    public bool NewUbi { get; set; }

    public VerifyLevel Verify { get; set; } = VerifyLevel.Structure;

    /// <summary>
    /// When the filesystem was opened from a partition of a disk image, write the whole disk image
    /// again - partition table and all other partitions untouched - instead of the filesystem alone.
    /// Likewise for a volume of a UBI image: the UBI image is written again with the other volumes as they were.
    /// Has no effect on other documents and on tar archives.
    /// </summary>
    public bool KeepContainer { get; set; } = true;

    /// <summary>Keep the previous version of an overwritten file as "name.bak".</summary>
    public bool KeepBackup { get; set; }

    /// <summary>
    /// For a SquashFS shown together with its overlay (<see cref="ImageDocument.Overlay"/>): write the merged
    /// content into a new SquashFS and clear the overlay, instead of writing the changes into the overlay and
    /// keeping the SquashFS as it is.
    /// </summary>
    public bool MergeOverlay { get; set; }

    /// <summary>Folder for temporary data; null means the system temporary folder.</summary>
    public string? TempDirectory { get; set; }

    public SaveOptions Clone() => new()
    {
        Format = Format,
        SquashFs = SquashFs.Clone(),
        Ext = Ext.Clone(),
        Tar = Tar.Clone(),
        Cpio = Cpio.Clone(),
        Cramfs = Cramfs.Clone(),
        Romfs = Romfs.Clone(),
        F2fs = F2fs.Clone(),
        Ubifs = Ubifs.Clone(),
        Jffs2 = Jffs2.Clone(),
        Fat = Fat.Clone(),
        ExFat = ExFat.Clone(),
        Erofs = Erofs.Clone(),
        Ubi = Ubi.Clone(),
        NewUbi = NewUbi,
        Verify = Verify,
        KeepContainer = KeepContainer,
        KeepBackup = KeepBackup,
        MergeOverlay = MergeOverlay,
        TempDirectory = TempDirectory,
    };
}

/// <summary>The UBI image and the volume a filesystem was opened from.</summary>
public sealed record UbiContainer(UbiImage Image, UbiVolumeInfo Volume);

/// <summary>An Android container (super.img, boot.img, vendor_boot.img) and the part of it that is open.</summary>
public sealed record AndroidContainer(AndroidImage Image, AndroidPart Part);

/// <summary>A vendor firmware file (U-Boot uImage, ...) and the part of it that is open.</summary>
public sealed record FirmwareContainer(FirmwareImage Image, FirmwarePart Part);

/// <summary>
/// A place in the opened file a filesystem can be opened from: a partition of a disk image, a volume of a
/// UBI image, a logical partition or ramdisk of an Android image, a part of a firmware file (or a volume of
/// the UBI image in it). See <see cref="ImageDocument.Parts"/> and <see cref="ImageDocument.OpenPart"/>.
/// </summary>
public sealed class ImagePart
{
    internal ImagePart(int partitionNumber, string? volumeName, bool canOpen, bool isCurrent)
    {
        PartitionNumber = partitionNumber;
        VolumeName = volumeName;
        CanOpen = canOpen;
        IsCurrent = isCurrent;
    }

    /// <summary>The partition of a disk image; null for the other containers.</summary>
    public PartitionInfo? Partition { get; internal init; }

    /// <summary>The volume of a UBI image (alone or inside <see cref="FirmwarePart"/>).</summary>
    public UbiVolumeInfo? Volume { get; internal init; }

    public AndroidPart? AndroidPart { get; internal init; }
    public FirmwarePart? FirmwarePart { get; internal init; }

    /// <summary>The part holds a filesystem or archive this program reads.</summary>
    public bool CanOpen { get; }

    /// <summary>This is the part the document was opened from.</summary>
    public bool IsCurrent { get; }

    /// <summary>The SquashFS of the part together with the overlay behind it, as the device sees them.</summary>
    public bool Overlay { get; internal init; }

    /// <summary>The format of that overlay (ext4 or F2FS) when <see cref="Overlay"/> is set.</summary>
    public ImageFormat? OverlayFormat { get; internal init; }

    /// <summary>What <see cref="ImageDocument.Open"/> takes to open this part: the partition number (0 when the file has no partition table)...</summary>
    public int PartitionNumber { get; }

    /// <summary>... and the volume or part name ("rootfs:1" for a volume of the UBI image in a firmware part); null for a partition.</summary>
    public string? VolumeName { get; }

    /// <summary>Identifies the part in another document opened from the same file (after a save, for example).</summary>
    public string Key => (VolumeName is null ? PartitionNumber.ToString(System.Globalization.CultureInfo.InvariantCulture) : "vol:" + VolumeName)
                         + (Overlay ? "+overlay" : "");

    public override string ToString() => Key;
}

/// <summary>
/// An opened image: the editable tree plus what is known about the file it came from.
/// </summary>
public sealed class ImageDocument : IDisposable
{
    private readonly List<string> _warnings = new();
    private bool _disposed;

    // The whole (unpacked) file the document was opened from, to open another part of it without unpacking it again.
    private SharedBlockSource? _whole;
    private bool _searchEmbedded;
    private List<ImagePart>? _parts;

    // The SquashFS and its overlay behind the merged tree; null when the document shows one filesystem.
    private OverlayLayers? _layers;
    // Where the SquashFS lies in the unpacked file, when it may carry an overlay that is not shown.
    private (long Offset, long Length)? _overlayArea;

    private ImageDocument(FsTree tree, ImageFormat format, string? path)
    {
        Tree = tree;
        Format = format;
        FilePath = path;
        tree.Changed += OnTreeChanged;
    }

    public FsTree Tree { get; }
    public ImageFormat Format { get; }

    /// <summary>Path of the file the document was opened from; null for a new image.</summary>
    public string? FilePath { get; }

    public SquashFsInfo? SquashFs { get; private init; }
    public ExtInfo? Ext { get; private init; }
    public TarInfo? Tar { get; private init; }
    public CpioInfo? Cpio { get; private init; }
    public CramfsInfo? Cramfs { get; private init; }
    public RomfsInfo? Romfs { get; private init; }
    public F2fsInfo? F2fs { get; private init; }
    public UbifsInfo? Ubifs { get; private init; }
    public Jffs2Info? Jffs2 { get; private init; }
    public FatInfo? Fat { get; private init; }
    public ExFatInfo? ExFat { get; private init; }
    public ErofsInfo? Erofs { get; private init; }

    /// <summary>
    /// The UBI image and the volume the filesystem was opened from; null when the file is not a UBI image.
    /// Such a document is saved as the whole UBI image again, with the other volumes as they were.
    /// </summary>
    public UbiContainer? Ubi { get; private init; }

    /// <summary>The Android container the filesystem or ramdisk was opened from.</summary>
    public AndroidContainer? Android { get; private init; }

    /// <summary>
    /// The firmware file (U-Boot uImage, ...) the filesystem or ramdisk was opened from. Saving writes the whole
    /// firmware again with only that part replaced, unless the options ask for the filesystem alone.
    /// </summary>
    public FirmwareContainer? Firmware { get; private init; }

    /// <summary>
    /// The overlay that is shown merged over the SquashFS, as overlayfs on the device shows it (OpenWrt keeps its
    /// changes in an ext4 or F2FS filesystem 64 KiB behind the end of the SquashFS); null when the SquashFS is shown alone.
    /// Saving writes the changes into the overlay and keeps the SquashFS, unless <see cref="SaveOptions.MergeOverlay"/>.
    /// </summary>
    public OverlayInfo? Overlay => _layers?.Info;

    /// <summary>
    /// Offset of the filesystem inside the (unpacked) file: the start of its partition, or the place
    /// where it was found in a firmware container. 0 for plain images.
    /// </summary>
    public long EmbeddedOffset { get; private init; }

    /// <summary>
    /// The disk image and the partition the filesystem was opened from; null when the file is not a
    /// partitioned disk image. Such a document is saved as the whole disk again.
    /// </summary>
    public DiskContainer? Container { get; private init; }

    /// <summary>
    /// Compression the image file is wrapped in (sdcard.img.gz, rootfs.ext4.xz); null for a plain file.
    /// Saving under a name with the same extension compresses the image again.
    /// </summary>
    public ArchiveCompression? OuterCompression { get; private init; }

    /// <summary>The zip or 7z archive the image was taken from; null for other files.</summary>
    public ArchiveSource? Archive { get; private init; }

    /// <summary>The file is an Android sparse image (simg).</summary>
    public bool AndroidSparse { get; private init; }

    /// <summary>
    /// The file holds more than the filesystem and cannot be rebuilt around a changed one (a firmware
    /// container with its own headers and checksums, an Android sparse image). Saving writes the
    /// filesystem alone (or the UBI image alone), so it must go to a new file.
    /// </summary>
    public bool SavesFilesystemOnly => AndroidSparse && Android is null || (EmbeddedOffset > 0 && Container is null && Firmware is null)
                                       || Firmware is not null && !Firmware.Image.CanRebuild(Firmware.Part, out _);

    public long FileSize { get; private init; }

    /// <summary>Non-fatal problems found while reading.</summary>
    public IReadOnlyList<string> Warnings => _warnings;

    public bool IsModified { get; private set; }

    /// <summary>True once the document has been closed (also after a successful <see cref="Save"/>).</summary>
    public bool IsDisposed => _disposed;

    /// <summary>Raised when <see cref="IsModified"/> changes and after every change of the tree.</summary>
    public event Action? Changed;

    private void OnTreeChanged()
    {
        IsModified = true;
        Changed?.Invoke();
    }

    /// <summary>Marks the document as changed for edits made directly on inodes.</summary>
    public void Touch() => OnTreeChanged();

    public string FormatName => Format switch
    {
        ImageFormat.SquashFs => "SquashFS",
        ImageFormat.Ext => Ext?.Kind.ToString().ToLowerInvariant() ?? "ext4",
        ImageFormat.Ubifs => "UBIFS",
        ImageFormat.Jffs2 => "JFFS2",
        ImageFormat.Fat => Fat?.TypeName ?? "FAT",
        ImageFormat.ExFat => "exFAT",
        ImageFormat.Erofs => "EROFS",
        ImageFormat.Cramfs => "CramFS",
        ImageFormat.Romfs => "romfs",
        ImageFormat.F2fs => "F2FS",
        ImageFormat.Cpio => Cpio is null ? "cpio" : "cpio" + CpioFormat.DefaultExtension(Cpio.Compression)[5..],
        _ => Tar is null ? "tar" : "tar" + ArchiveCodec.DefaultExtension(Tar.Compression)[4..],
    };

    // ----------------------------------------------------------------- open

    /// <summary>How much of a compressed file <see cref="Detect"/> unpacks at most to look inside.</summary>
    private const int SniffLimit = 96 << 20;

    /// <summary>
    /// Recognises the format of a file without reading its content. For a disk image this is the
    /// format of the partition that <see cref="Open"/> picks by default; for a compressed disk image
    /// whose partitions start beyond the first megabytes it is a guess. Null when the file is not
    /// something <see cref="Open"/> is likely to accept.
    /// </summary>
    public static ImageFormat? Detect(string path)
    {
        using var file = new FileBlockSource(path, FileShare.ReadWrite | FileShare.Delete);
        IBlockSource src = file;
        if (IsAndroidSparse(file)) src = new AndroidSparseSource(file);
        if (FilesystemAt(src) is { } direct) return direct;
        if (ReferenceEquals(src, file) && FirmwareImage.IsFirmware(src))
        {
            try
            {
                return FirmwareImage.TryRead(src)?.PickDefault()?.Content switch
                {
                    null => null,
                    PartitionContent.Jffs2 => ImageFormat.Jffs2,
                    PartitionContent.Ubi or PartitionContent.Ubifs => ImageFormat.Ubifs,
                    var content => FormatOf(content.Value),
                };
            }
            catch (FsException)
            {
                return null;
            }
        }
        if (AndroidImage.IsAndroidImage(src))
        {
            try
            {
                return AndroidImage.TryRead(src, false)?.PickDefault() is { } androidPart ? FormatOf(androidPart.Content) : null;
            }
            catch (FsException)
            {
                return null;
            }
        }
        if (UbiImage.IsUbi(src))
        {
            try
            {
                return UbiImage.Read(src).PickDefault() is { } volume ? FormatOf(volume) : null;
            }
            catch (FsException)
            {
                return null;
            }
        }
        if (ReferenceEquals(src, file) && TarReader.IsTar(src, out _)) return ImageFormat.Tar;
        if (ReferenceEquals(src, file) && CpioReader.IsCpio(src, out _)) return ImageFormat.Cpio;
        if (PartitionTable.Read(src)?.PickDefault() is { } part) return FormatOf(part);
        if (!ReferenceEquals(src, file)) return null;

        byte[] magic = new byte[16];
        int n = file.Read(0, magic);
        if (ArchiveCodec.DetectCompression(magic.AsSpan(0, n)) is not { } packed) return null;
        try
        {
            return SniffCompressed(file, path, packed);
        }
        catch (Exception ex) when (ex is InvalidDataException or ZstdSharp.ZstdException or EndOfStreamException or FsException or IOException)
        {
            return null;
        }
    }

    private static ImageFormat? FilesystemAt(IBlockSource src) =>
        SquashFsReader.IsSquashFs(src) ? ImageFormat.SquashFs
        : UbifsReader.IsUbifs(src) ? ImageFormat.Ubifs
        : ErofsReader.IsErofs(src) ? ImageFormat.Erofs
        : CramfsReader.IsCramfs(src) ? ImageFormat.Cramfs
        : RomfsReader.IsRomfs(src) ? ImageFormat.Romfs
        : F2fsReader.IsF2fs(src) ? ImageFormat.F2fs
        : ExtReader.IsExt(src) ? ImageFormat.Ext
        : FatReader.IsFat(src) ? ImageFormat.Fat
        : ExFatReader.IsExFat(src) ? ImageFormat.ExFat
        : Jffs2Reader.IsJffs2(src) ? ImageFormat.Jffs2 : null;

    private static ImageFormat? FormatOf(PartitionContent content) => content switch
    {
        PartitionContent.SquashFs => ImageFormat.SquashFs,
        PartitionContent.Erofs => ImageFormat.Erofs,
        PartitionContent.Cramfs => ImageFormat.Cramfs,
        PartitionContent.Romfs => ImageFormat.Romfs,
        PartitionContent.F2fs => ImageFormat.F2fs,
        PartitionContent.Fat => ImageFormat.Fat,
        PartitionContent.ExFat => ImageFormat.ExFat,
        PartitionContent.Ext => ImageFormat.Ext,
        PartitionContent.Cpio => ImageFormat.Cpio,
        _ => null,
    };

    private static ImageFormat FormatOf(UbiVolumeInfo volume) => volume.Content switch
    {
        PartitionContent.SquashFs => ImageFormat.SquashFs,
        PartitionContent.Erofs => ImageFormat.Erofs,
        PartitionContent.Cramfs => ImageFormat.Cramfs,
        PartitionContent.Romfs => ImageFormat.Romfs,
        PartitionContent.F2fs => ImageFormat.F2fs,
        PartitionContent.Ext => ImageFormat.Ext,
        _ => ImageFormat.Ubifs,
    };

    private static ImageFormat FormatOf(PartitionInfo part) => part.Content switch
    {
        PartitionContent.SquashFs => ImageFormat.SquashFs,
        PartitionContent.Erofs => ImageFormat.Erofs,
        PartitionContent.Cramfs => ImageFormat.Cramfs,
        PartitionContent.Romfs => ImageFormat.Romfs,
        PartitionContent.F2fs => ImageFormat.F2fs,
        PartitionContent.Fat => ImageFormat.Fat,
        PartitionContent.ExFat => ImageFormat.ExFat,
        _ => ImageFormat.Ext,
    };

    /// <summary>Unpacks only as much of a compressed image as it takes to see what it is.</summary>
    private static ImageFormat? SniffCompressed(FileBlockSource file, string path, ArchiveCompression compression)
    {
        ImageArchive? archive = null;
        Stream input;
        if (compression is ArchiveCompression.Zip or ArchiveCompression.SevenZip)
        {
            archive = ImageArchive.Open(path, compression);
            if (archive.DefaultImage() is not { } entry)
            {
                archive.Dispose();
                return null;
            }
            input = archive.OpenEntry(entry);
        }
        else input = ArchiveCodec.OpenDecompressor(new BlockSourceStream(file, 0, file.Length), compression);
        using var owner = archive;
        using var inputOwner = input;
        var head = new MemoryStream();
        byte[] buffer = new byte[1 << 16];

        bool Fill(long target)
        {
            while (head.Length < target)
            {
                int n = input.Read(buffer, 0, buffer.Length);
                if (n <= 0) return false;
                head.Write(buffer, 0, n);
            }
            return true;
        }

        Fill(1 << 20);
        var first = new DiskHead(head.ToArray());
        if (FilesystemAt(first) is { } direct) return direct;
        // The volumes of a UBI image are spread over the whole of it; UBIFS is the usual content.
        if (UbiImage.IsUbi(first)) return ImageFormat.Ubifs;
        if (PartitionTable.Read(first) is not { } table) return null;
        // Unpack up to the beginning of the last partition that is within reach.
        Fill(table.Partitions.Where(p => p.Offset < SniffLimit).Select(p => p.Offset + 4096).DefaultIfEmpty(0).Max());
        if (PartitionTable.Read(new DiskHead(head.ToArray()))?.PickDefault() is { } part) return FormatOf(part);
        // A root filesystem that starts further on (behind a large boot partition) is out of reach here.
        // Such a disk is still most likely an image to open; ext4 is the usual content.
        return table.Partitions.Any(p => p.Offset >= SniffLimit) ? ImageFormat.Ext : null;
    }

    /// <summary>The beginning of a disk standing in for the whole of it: everything further on reads as zeros.</summary>
    private sealed class DiskHead(byte[] data) : IBlockSource
    {
        public long Length => 1L << 46;

        public int Read(long offset, Span<byte> buffer)
        {
            if (offset < 0 || offset >= Length) return 0;
            int n = (int)Math.Min(buffer.Length, Length - offset);
            buffer = buffer[..n];
            buffer.Clear();
            if (offset < data.Length)
                data.AsSpan((int)offset, (int)Math.Min(n, data.Length - offset)).CopyTo(buffer);
            return n;
        }

        public void Dispose() { }
    }

    private static bool IsAndroidSparse(IBlockSource s)
    {
        if (s.Length < 28) return false;
        Span<byte> m = stackalloc byte[4];
        s.ReadExactly(0, m);
        return System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(m) == AndroidSparseSource.Magic;
    }

    /// <summary>Opens an image or archive and reads its directory tree. File contents are read on demand.</summary>
    /// <param name="searchEmbedded">Look for a SquashFS inside a firmware container when the file itself is not an image.</param>
    /// <param name="partition">Number of the partition to open in a disk image; 0 lets the image or <paramref name="choosePartition"/> decide.</param>
    /// <param name="choosePartition">
    /// Called when a disk image has several partitions with an editable filesystem. Returning null cancels the
    /// operation. Without it the largest such partition is opened.
    /// </param>
    /// <param name="volume">Name or number of the volume to open in a UBI image; null lets the image or <paramref name="chooseVolume"/> decide.</param>
    /// <param name="chooseVolume">
    /// Called when a UBI image has several volumes with a readable filesystem. Returning null cancels the
    /// operation. Without it the volume that holds the most data is opened.
    /// </param>
    public static ImageDocument Open(string path, string? tempDirectory = null, bool searchEmbedded = true,
        IProgress<ProgressInfo>? progress = null, CancellationToken ct = default,
        int partition = 0, Func<PartitionTable, PartitionInfo?>? choosePartition = null,
        string? volume = null, Func<UbiImage, UbiVolumeInfo?>? chooseVolume = null,
        Func<AndroidImage, AndroidPart?>? chooseAndroidPart = null,
        string? archiveEntry = null, Func<ImageArchive, ArchiveEntry?>? chooseArchiveEntry = null,
        Func<FirmwareImage, FirmwarePart?>? chooseFirmwarePart = null, bool? overlay = null)
    {
        path = Path.GetFullPath(path);
        FileBlockSource file;
        try
        {
            file = new FileBlockSource(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new FsException($"The file cannot be opened: {ex.Message}", ex);
        }

        // The whole (unpacked) file. It is shared, so that another partition of the same file can be opened
        // from it without unpacking the file again (see OpenPart).
        IBlockSource unpacked = file;
        ArchiveCompression? outer = null;
        ArchiveSource? archive = null;
        try
        {
            // A compressed file that is not a tar archive is taken for a compressed image
            // (sdcard.img.gz, rootfs.ext4.gz): unpack it to a temporary file and go on with that.
            byte[] magic = new byte[16];
            int magicLength = file.Read(0, magic);
            if (ArchiveCodec.DetectCompression(magic.AsSpan(0, magicLength)) is { } packed && !TarReader.IsTar(file, out _) && !CpioReader.IsCpio(file, out _))
            {
                if (packed is ArchiveCompression.Zip or ArchiveCompression.SevenZip)
                    (unpacked, archive) = UnpackEntry(file, path, packed, tempDirectory, archiveEntry, chooseArchiveEntry, progress, ct);
                else
                    unpacked = Unpack(file, packed, tempDirectory, progress, ct);
                outer = packed;
            }
            else if (archiveEntry is not null)
            {
                throw new FsException($"The file is not a zip or 7z archive, so there is no file '{archiveEntry}' in it to open.");
            }
        }
        catch (Exception ex)
        {
            unpacked.Dispose();
            if (IsDamage(ex)) throw Damaged(ex);
            throw;
        }

        var whole = new SharedBlockSource(unpacked);
        return OpenUnpacked(path, file.Length, whole, whole.Share(), outer, archive, searchEmbedded, tempDirectory, progress, ct,
            partition, choosePartition, volume, chooseVolume, chooseAndroidPart, chooseFirmwarePart, overlay);
    }

    /// <summary>
    /// Opens the image in the (already unpacked) content of a file. <paramref name="src"/> is a handle of
    /// <paramref name="whole"/>; it is taken over by the document, and closed on failure.
    /// </summary>
    private static ImageDocument OpenUnpacked(string path, long fileSize, SharedBlockSource whole, IBlockSource src,
        ArchiveCompression? outer, ArchiveSource? archive, bool searchEmbedded, string? tempDirectory,
        IProgress<ProgressInfo>? progress, CancellationToken ct,
        int partition, Func<PartitionTable, PartitionInfo?>? choosePartition,
        string? volume, Func<UbiImage, UbiVolumeInfo?>? chooseVolume,
        Func<AndroidImage, AndroidPart?>? chooseAndroidPart, Func<FirmwareImage, FirmwarePart?>? chooseFirmwarePart, bool? overlay = null)
    {
        // "src" is the whole (unpacked) file and is what gets closed on failure; "fs" is the filesystem in it.
        // A firmware part unpacked into a temporary file; the reader takes it over, a failure deletes it.
        IBlockSource? unpackedPart = null;
        try
        {
            bool sparse = IsAndroidSparse(src);
            if (sparse) src = new AndroidSparseSource(src);
            long offset = 0;
            IBlockSource fs = src;
            DiskContainer? container = null;
            PartitionTable? table = null;
            UbiContainer? ubi = null;
            AndroidContainer? android = null;
            FirmwareContainer? firmware = null;

            if (!sparse && FilesystemAt(src) is null && FirmwareImage.IsFirmware(src))
            {
                if (partition > 0) throw new FsException($"The file is a firmware image and has no partition table, so there is no partition {partition} to open; use the part name.");
                FirmwareImage image = FirmwareImage.TryRead(src, ct)!;
                // "rootfs:rootfs_data" names a part of the firmware and a volume of the UBI image it holds.
                string? partWanted = volume, volumeWanted = null;
                if (volume is not null && image.Find(volume) is null && volume.IndexOf(':') is var colon and > 0)
                    (partWanted, volumeWanted) = (volume[..colon], volume[(colon + 1)..]);
                FirmwarePart part = ChooseFirmwarePart(image, partWanted, chooseFirmwarePart, out bool volumeUsed);
                firmware = new FirmwareContainer(image, part);
                offset = part.Offset;
                fs = image.Open(part);
                if (part.Packed is { } partPacking) fs = unpackedPart = UnpackPart(fs, partPacking, tempDirectory, progress, ct);
                if (part.Content == PartitionContent.Ubi)
                {
                    (fs, ubi) = OpenUbi(fs, volumeWanted ?? (volumeUsed ? null : volume), chooseVolume, ct);
                }
                else if (volumeWanted is not null)
                    throw new FsException($"'{part.Name}' of the {image.Description} is not a UBI image, so there is no volume '{volumeWanted}' in it to open.");
                else if (volume is not null && !volumeUsed)
                    throw new FsException($"The {image.Description} has no part '{volume}'. It holds: {string.Join("; ", image.Parts.Select(p => p.ToString()))}.");
            }
            else if (FilesystemAt(src) is null && AndroidImage.IsAndroidImage(src))
            {
                if (partition > 0) throw new FsException($"The file is an Android image and has no partition table, so there is no partition {partition} to open; use the partition name.");
                (fs, android) = OpenAndroid(src, sparse, volume, chooseAndroidPart);
            }
            else if (FilesystemAt(src) is null && UbiImage.IsUbi(src))
            {
                if (partition > 0) throw new FsException($"The file is a UBI image and has no partition table, so there is no partition {partition} to open.");
                (fs, ubi) = OpenUbi(src, volume, chooseVolume, ct);
            }
            else if (FilesystemAt(src) is null)
            {
                if (!sparse && outer is null && CpioReader.IsCpio(src, out _))
                {
                    CpioReader.Result res = CpioReader.Read(src, tempDirectory, progress, ct);
                    var cpioDoc = new ImageDocument(res.Tree, ImageFormat.Cpio, path) { Cpio = res.Info, FileSize = fileSize };
                    cpioDoc._warnings.AddRange(res.Warnings);
                    return cpioDoc;
                }
                if (!sparse && outer is null && TarReader.IsTar(src, out _))
                {
                    TarReader.Result res = TarReader.Read(src, tempDirectory, progress, ct);
                    var tarDoc = new ImageDocument(res.Tree, ImageFormat.Tar, path) { Tar = res.Info, FileSize = fileSize };
                    tarDoc._warnings.AddRange(res.Warnings);
                    return tarDoc;
                }

                table = PartitionTable.Read(src);
                PartitionInfo? chosen = table is null ? null : ChoosePartition(table, partition, choosePartition);
                if (chosen is not null)
                {
                    offset = chosen.Offset;
                    fs = new SubBlockSource(src, offset, chosen.StoredLength, ownsInner: false);
                    // An Android sparse file cannot be written back, so there it is just an offset.
                    if (!sparse) container = new DiskContainer(src, table!, chosen);
                }
                else
                {
                    if (partition > 0) throw new FsException($"The file has no partition table, so there is no partition {partition} to open.");
                    long found = searchEmbedded ? SquashFsReader.FindEmbedded(src, 0, 256L << 20, ct) : -1;
                    // A SquashFS that lies inside a UBI image is cut into erase blocks there: the UBI image has to be opened instead.
                    long foundUbi = searchEmbedded ? UbiImage.FindEmbedded(src, 0, found > 0 ? found : 256L << 20, ct) : -1;
                    if (foundUbi > 0)
                    {
                        offset = foundUbi;
                        (fs, ubi) = OpenUbi(new SubBlockSource(src, offset, src.Length - offset, ownsInner: false), volume, chooseVolume, ct);
                    }
                    else
                    {
                        if (found <= 0) throw new FsException(DescribeUnknown(src, outer, table));
                        offset = found;
                        fs = new SubBlockSource(src, offset, src.Length - offset, ownsInner: false);
                    }
                }
            }
            if (volume is not null && ubi is null && android is null && firmware is null)
                throw new FsException($"The file is neither a UBI image nor an Android image, so there is no volume or partition '{volume}' to open.");

            ImageDocument doc;
            if (UbifsReader.IsUbifs(fs))
            {
                UbifsReader r = UbifsReader.Open(fs);
                FsTree tree = r.ReadTree(progress, ct);
                tree.AttachResource(r);
                doc = new ImageDocument(tree, ImageFormat.Ubifs, path)
                {
                    Ubifs = r.Info, EmbeddedOffset = offset, AndroidSparse = sparse, FileSize = fileSize,
                    OuterCompression = outer, Archive = archive, Container = container, Ubi = ubi, Android = android, Firmware = firmware,
                };
                doc._warnings.AddRange(r.Warnings);
                if (r.Info.ReplayedNodes > 0)
                    doc._warnings.Add($"The filesystem was not cleanly unmounted: {r.Info.ReplayedNodes} journal node(s) were applied while reading. " +
                                      "The file itself was not changed.");
            }
            else if (SquashFsReader.IsSquashFs(fs))
            {
                SquashFsReader r = SquashFsReader.Open(fs);
                FsTree tree = r.ReadTree(progress, ct);
                tree.AttachResource(r);

                // An OpenWrt system keeps its changes in an overlay behind the SquashFS: in the partition of a disk
                // image, or in a file that holds the partition alone.
                bool overlayPlace = container is not null || offset == 0 && ubi is null && android is null && firmware is null && !sparse;
                if (overlay == true && !overlayPlace)
                    throw new FsException("Only a SquashFS in a partition of a disk image, or at the start of a file, can carry an overlay.");
                var overlayWarnings = new List<string>();
                OverlayLayers? layers = null;
                if (overlayPlace && overlay != false)
                {
                    try
                    {
                        layers = OverlayLayers.Open(fs, tree, overlayWarnings, progress, ct);
                    }
                    catch (Exception ex) when (overlay is null && ex is FsException or IndexOutOfRangeException or ArgumentException or OverflowException
                                                   or InvalidDataException or EndOfStreamException or KeyNotFoundException or InvalidOperationException)
                    {
                        overlayWarnings.Clear();
                        overlayWarnings.Add($"The overlay behind the SquashFS could not be read ({ex.Message}). Only the SquashFS is shown.");
                    }
                    if (overlay == true && layers is null)
                        throw new FsException("There is no overlay (ext4 or F2FS) behind the SquashFS, where OpenWrt keeps it (at the next 64 KiB boundary).");
                }
                doc = new ImageDocument(layers?.Merged ?? tree, ImageFormat.SquashFs, path)
                {
                    SquashFs = r.Info, EmbeddedOffset = offset, AndroidSparse = sparse, FileSize = fileSize,
                    OuterCompression = outer, Archive = archive, Container = container, Ubi = ubi, Android = android, Firmware = firmware,
                };
                doc._layers = layers;
                if (overlayPlace) doc._overlayArea = (offset, fs.Length);
                doc._warnings.AddRange(r.Warnings);
                doc._warnings.AddRange(overlayWarnings);
                if (r.Info.Compression is SquashCompression.Lzo or SquashCompression.Lzma)
                    doc._warnings.Add($"The image is compressed with {r.Info.Compression.ToString().ToUpperInvariant()}, which can be read but not written. " +
                                      $"Saving uses {SquashFsOptions.FromInfo(r.Info).Compression.ToString().ToLowerInvariant()} unless another method is chosen.");
            }
            else if (ErofsReader.IsErofs(fs))
            {
                ErofsReader r = ErofsReader.Open(fs);
                FsTree tree = r.ReadTree(progress, ct);
                tree.AttachResource(r);
                doc = new ImageDocument(tree, ImageFormat.Erofs, path)
                {
                    Erofs = r.Info, EmbeddedOffset = offset, AndroidSparse = sparse, FileSize = fileSize,
                    OuterCompression = outer, Archive = archive, Container = container, Ubi = ubi, Android = android, Firmware = firmware,
                };
                doc._warnings.AddRange(r.Warnings);
            }
            else if (CramfsReader.IsCramfs(fs))
            {
                CramfsReader r = CramfsReader.Open(fs);
                FsTree tree = r.ReadTree(progress, ct);
                tree.AttachResource(r);
                doc = new ImageDocument(tree, ImageFormat.Cramfs, path)
                {
                    Cramfs = r.Info, EmbeddedOffset = offset, AndroidSparse = sparse, FileSize = fileSize,
                    OuterCompression = outer, Archive = archive, Container = container, Ubi = ubi, Android = android, Firmware = firmware,
                };
                doc._warnings.AddRange(r.Warnings);
            }
            else if (F2fsReader.IsF2fs(fs))
            {
                F2fsReader r = F2fsReader.Open(fs);
                FsTree tree = r.ReadTree(progress, ct);
                tree.AttachResource(r);
                doc = new ImageDocument(tree, ImageFormat.F2fs, path)
                {
                    F2fs = r.Info, EmbeddedOffset = offset, AndroidSparse = sparse, FileSize = fileSize,
                    OuterCompression = outer, Archive = archive, Container = container, Ubi = ubi, Android = android, Firmware = firmware,
                };
                doc._warnings.AddRange(r.Warnings);
            }
            else if (RomfsReader.IsRomfs(fs))
            {
                RomfsReader r = RomfsReader.Open(fs);
                FsTree tree = r.ReadTree(progress, ct);
                tree.AttachResource(r);
                doc = new ImageDocument(tree, ImageFormat.Romfs, path)
                {
                    Romfs = r.Info, EmbeddedOffset = offset, AndroidSparse = sparse, FileSize = fileSize,
                    OuterCompression = outer, Archive = archive, Container = container, Ubi = ubi, Android = android, Firmware = firmware,
                };
                doc._warnings.AddRange(r.Warnings);
            }
            else if ((android is not null || firmware is not null) && !ExtReader.IsExt(fs) && CpioReader.IsCpio(fs, out _))
            {
                // The ramdisk of a boot image or a uInitrd: a (compressed) cpio archive.
                CpioReader.Result res = CpioReader.Read(fs, tempDirectory, progress, ct);
                doc = new ImageDocument(res.Tree, ImageFormat.Cpio, path)
                {
                    Cpio = res.Info, FileSize = fileSize, Android = android, AndroidSparse = sparse, Firmware = firmware, EmbeddedOffset = firmware is null ? 0 : offset,
                };
                doc._warnings.AddRange(res.Warnings);
            }
            else if (!ExtReader.IsExt(fs) && FatReader.IsFat(fs))
            {
                FatReader r = FatReader.Open(fs);
                FsTree tree = r.ReadTree(progress, ct);
                tree.AttachResource(r);
                doc = new ImageDocument(tree, ImageFormat.Fat, path)
                {
                    Fat = r.Info, EmbeddedOffset = offset, AndroidSparse = sparse, FileSize = fileSize,
                    OuterCompression = outer, Archive = archive, Container = container, Ubi = ubi, Android = android, Firmware = firmware,
                };
                doc._warnings.AddRange(r.Warnings);
            }
            else if (!ExtReader.IsExt(fs) && ExFatReader.IsExFat(fs))
            {
                ExFatReader r = ExFatReader.Open(fs);
                FsTree tree = r.ReadTree(progress, ct);
                tree.AttachResource(r);
                doc = new ImageDocument(tree, ImageFormat.ExFat, path)
                {
                    ExFat = r.Info, EmbeddedOffset = offset, AndroidSparse = sparse, FileSize = fileSize,
                    OuterCompression = outer, Archive = archive, Container = container, Ubi = ubi, Android = android, Firmware = firmware,
                };
                doc._warnings.AddRange(r.Warnings);
            }
            else if (!ExtReader.IsExt(fs) && Jffs2Reader.IsJffs2(fs))
            {
                Jffs2Reader r = Jffs2Reader.Open(fs, ownsSource: true, progress, ct);
                FsTree tree = r.ReadTree(progress, ct);
                tree.AttachResource(r);
                doc = new ImageDocument(tree, ImageFormat.Jffs2, path)
                {
                    Jffs2 = r.Info, EmbeddedOffset = offset, AndroidSparse = sparse, FileSize = fileSize,
                    OuterCompression = outer, Archive = archive, Container = container, Ubi = ubi, Android = android, Firmware = firmware,
                };
                doc._warnings.AddRange(r.Warnings);
            }
            else
            {
                ExtReader r = ExtReader.Open(fs);
                FsTree tree = r.ReadTree(progress, ct);
                tree.AttachResource(r);
                doc = new ImageDocument(tree, ImageFormat.Ext, path)
                {
                    Ext = r.Info, EmbeddedOffset = offset, AndroidSparse = sparse, FileSize = fileSize,
                    OuterCompression = outer, Archive = archive, Container = container, Ubi = ubi, Android = android, Firmware = firmware,
                };
                doc._warnings.AddRange(r.Warnings);
            }
            // The readers look through a window that does not own the file: the tree keeps it open.
            if (!ReferenceEquals(fs, src)) doc.Tree.AttachResource(src);
            doc._whole = whole;
            doc._searchEmbedded = searchEmbedded;
            if (unpackedPart is not null && ubi is not null) doc.Tree.AttachResource(unpackedPart);

            if (ubi is not null) doc._warnings.AddRange(ubi.Image.Warnings);
            if (android is not null) doc._warnings.AddRange(android.Image.Warnings);
            if (firmware is not null)
            {
                doc._warnings.AddRange(firmware.Image.Warnings);
                if (!firmware.Image.CanRebuild(firmware.Part, out string why))
                    doc._warnings.Add($"The {(ubi is not null ? "UBI image" : doc.FormatName)} was opened from '{firmware.Part.Name}' of the {firmware.Image.Description} " +
                                      $"(offset 0x{firmware.Part.Offset:X}), but the firmware cannot be rebuilt around it: {why} Saving writes the " +
                                      $"{(ubi is not null ? "UBI image" : "filesystem")} alone to a new file, and the firmware file stays as it is.");
            }
            else if (sparse && android is null)
                doc._warnings.Add("The file is an Android sparse image. Saving writes an ordinary (raw) image of the filesystem.");
            else if (offset > 0 && container is null && ubi is not null)
                doc._warnings.Add($"The UBI image was found inside the file at offset 0x{offset:X}. " +
                                  "Saving writes the UBI image alone, without the data in front of it.");
            else if (offset > 0 && container is null)
                doc._warnings.Add($"The {doc.FormatName} filesystem was found inside the file at offset 0x{offset:X}, and the file has no " +
                                  "partition table that would tell how to rebuild it. Saving writes the filesystem alone, without the surrounding container.");
            return doc;
        }
        catch (Exception ex)
        {
            unpackedPart?.Dispose();
            src.Dispose();
            if (IsDamage(ex)) throw Damaged(ex);
            throw;
        }
    }

    // Safety net: a damaged image must never take the application down with it.
    private static bool IsDamage(Exception ex) =>
        ex is IndexOutOfRangeException or ArgumentException or OverflowException or InvalidCastException
            or NullReferenceException or OutOfMemoryException or InvalidDataException or EndOfStreamException
            or KeyNotFoundException or InvalidOperationException or NotSupportedException or DivideByZeroException;

    private static FsUnexpectedException Damaged(Exception ex) =>
        new("The image is damaged or uses a layout that is not supported (" + ex.Message + ").", ex);

    // ----------------------------------------------------------- other parts

    /// <summary>
    /// The places of the same file a filesystem can be opened from - the partitions of a disk image, the volumes
    /// of a UBI image, the partitions or ramdisks of an Android image, the parts of a firmware file - with the
    /// one that is open marked; empty when the file has no such choice. <see cref="OpenPart"/> opens another one.
    /// </summary>
    public IReadOnlyList<ImagePart> Parts => _parts ??= ListParts();

    /// <summary>The file has another part that <see cref="OpenPart"/> can open.</summary>
    public bool CanOpenOtherPart => Parts.Any(p => p.CanOpen && !p.IsCurrent);

    private List<ImagePart> ListParts()
    {
        var list = new List<ImagePart>();
        if (_whole is null || FilePath is null) return list;
        if (Container is { } disk)
        {
            foreach (PartitionInfo p in disk.Table.Partitions)
            {
                bool current = ReferenceEquals(p, disk.Partition);
                list.Add(new ImagePart(p.Number, null, p.IsEditable, current && _layers is null) { Partition = p });
                // The SquashFS of the partition with the overlay behind it, as the device sees them.
                ImageFormat? overlay = current && _layers is not null ? _layers.Info.Format
                    : p.Content == PartitionContent.SquashFs ? ProbeOverlay(disk.Disk, p.Offset, p.StoredLength) : null;
                if (overlay is not null)
                    list.Add(new ImagePart(p.Number, null, true, current && _layers is not null) { Partition = p, Overlay = true, OverlayFormat = overlay });
            }
        }
        else if (_overlayArea is { } area && (_layers?.Info.Format ?? ProbeWhole(area.Offset, area.Length)) is { } overlayFormat)
        {
            // A file that holds the partition alone: the SquashFS by itself, or with its overlay.
            list.Add(new ImagePart(0, null, true, _layers is null));
            list.Add(new ImagePart(0, null, true, _layers is not null) { Overlay = true, OverlayFormat = overlayFormat });
        }
        else if (Android is { } android)
        {
            foreach (AndroidPart p in android.Image.Parts)
                list.Add(new ImagePart(0, PartName(android.Image.Parts.Select(x => x.Name), p.Name, p.Index), p.IsReadable,
                    ReferenceEquals(p, android.Part)) { AndroidPart = p });
        }
        else if (Firmware is { } firmware)
        {
            foreach (FirmwarePart p in firmware.Image.Parts)
            {
                string name = PartName(firmware.Image.Parts.Select(x => x.Name), p.Name, p.Index);
                if (ReferenceEquals(p, firmware.Part) && Ubi is { } inner)
                {
                    // The volumes of the UBI image in the open part; another UBI part asks for its volume when opened.
                    foreach (UbiVolumeInfo v in inner.Image.Volumes)
                        list.Add(new ImagePart(0, $"{name}:{v.Id}", v.IsReadable, ReferenceEquals(v, inner.Volume)) { FirmwarePart = p, Volume = v });
                }
                else
                {
                    list.Add(new ImagePart(0, name, p.IsReadable, ReferenceEquals(p, firmware.Part)) { FirmwarePart = p });
                }
            }
        }
        else if (Ubi is { } ubi)
        {
            foreach (UbiVolumeInfo v in ubi.Image.Volumes)
                list.Add(new ImagePart(0, v.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), v.IsReadable,
                    ReferenceEquals(v, ubi.Volume)) { Volume = v });
        }
        return list.Count > 1 ? list : new List<ImagePart>();
    }

    private static ImageFormat? ProbeOverlay(IBlockSource source, long offset, long length)
    {
        try
        {
            using var window = new SubBlockSource(source, offset, length, ownsInner: false);
            return OverlayLayers.Probe(window)?.Format;
        }
        catch (Exception ex) when (ex is FsException or IOException)
        {
            return null;
        }
    }

    private ImageFormat? ProbeWhole(long offset, long length)
    {
        if (_whole is null) return null;
        using IBlockSource whole = _whole.Share();
        return ProbeOverlay(whole, offset, length);
    }

    /// <summary>The name a part is found by: its own, or its index when another part has the same name.</summary>
    private static string PartName(IEnumerable<string> names, string name, int index) =>
        name.Length > 0 && !name.Contains(':') && names.Count(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) == 1
            ? name
            : index.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Opens another part of the same file (one of <see cref="Parts"/>) as a new document. The file is not read
    /// or unpacked again: both documents share its content, and this one stays usable until it is disposed.
    /// Unsaved changes of this document are not carried over.
    /// </summary>
    /// <param name="chooseVolume">Called when the part is a UBI image with several volumes; null opens the largest one.</param>
    public ImageDocument OpenPart(ImagePart part, string? tempDirectory = null, IProgress<ProgressInfo>? progress = null,
        CancellationToken ct = default, Func<UbiImage, UbiVolumeInfo?>? chooseVolume = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_whole is null || FilePath is null || !Parts.Contains(part))
            throw new ArgumentException("The part does not belong to this document.", nameof(part));
        if (!part.CanOpen)
            throw new FsException($"'{part.Key}' holds no filesystem or archive this program reads and cannot be opened.");
        return OpenUnpacked(FilePath, FileSize, _whole, _whole.Share(), OuterCompression, Archive, _searchEmbedded, tempDirectory, progress, ct,
            part.PartitionNumber, null, part.VolumeName, chooseVolume, null, null,
            overlay: part.Overlay);
    }

    /// <summary>Selects the partition of a disk image to open; null when none of them can be edited.</summary>
    private static PartitionInfo? ChoosePartition(PartitionTable table, int wanted, Func<PartitionTable, PartitionInfo?>? ask)
    {
        if (wanted > 0)
        {
            PartitionInfo p = table.Find(wanted)
                ?? throw new FsException($"The disk image has no partition {wanted}. Its partitions: {ListPartitions(table)}.");
            if (!p.IsEditable)
                throw new FsException($"Partition {wanted} holds {(p.ContentName.Length > 0 ? p.ContentName : "an unknown format")}, " +
                                      "not SquashFS, EROFS, ext2/3/4 or FAT, and cannot be edited.");
            return p;
        }
        IReadOnlyList<PartitionInfo> editable = table.Editable;
        if (editable.Count == 0) return null;
        if (editable.Count == 1 || ask is null) return table.PickDefault();
        PartitionInfo? answer = ask(table) ?? throw new OperationCanceledException();
        if (!answer.IsEditable || !table.Partitions.Contains(answer))
            throw new FsException("The selected partition does not hold SquashFS, EROFS, ext2/3/4 or FAT.");
        return answer;
    }

    /// <summary>Reads an Android container and selects the part to open.</summary>
    private static (IBlockSource Fs, AndroidContainer Container) OpenAndroid(IBlockSource source, bool sparse, string? wanted,
        Func<AndroidImage, AndroidPart?>? ask)
    {
        AndroidImage image = AndroidImage.TryRead(source, sparse) ?? throw new FsException("Not an Android image.");
        string what = image.Kind == AndroidImageKind.Super ? "partition" : "ramdisk";
        string list = string.Join("; ", image.Parts.Select(p => p.ToString()));
        AndroidPart chosen;
        if (wanted is not null)
        {
            chosen = image.Find(wanted) ?? throw new FsException($"The {image.Description} image has no {what} '{wanted}'. It holds: {list}.");
            if (!chosen.IsReadable)
                throw new FsException($"'{chosen.Name}' holds {(chosen.Length == 0 || chosen.Content == PartitionContent.Empty ? "nothing" : chosen.ContentName.Length > 0 ? chosen.ContentName : "an unknown format")} and cannot be opened.");
        }
        else
        {
            IReadOnlyList<AndroidPart> readable = image.Readable;
            if (readable.Count == 0)
                throw new FsException(image.Kind == AndroidImageKind.Super
                    ? "None of the partitions of this super image holds ext4, EROFS or another filesystem this program reads. It holds: " + list + "."
                    : "The boot image has no ramdisk this program can read (a cpio archive, uncompressed or compressed with gzip, lz4, xz or zstd). It holds: " + list + ".");
            if (readable.Count == 1 || ask is null) chosen = image.PickDefault()!;
            else
            {
                chosen = ask(image) ?? throw new OperationCanceledException();
                if (!chosen.IsReadable || !image.Parts.Contains(chosen)) throw new FsException($"The selected {what} cannot be opened.");
            }
        }
        return (image.Open(chosen), new AndroidContainer(image, chosen));
    }

    /// <summary>
    /// Selects the part of a firmware file to open: the one named by <paramref name="wanted"/> (then
    /// <paramref name="used"/> is set), the one the caller picks when there are several, or else the largest one.
    /// A name that is no part is left for the UBI image the default part may hold.
    /// </summary>
    private static FirmwarePart ChooseFirmwarePart(FirmwareImage image, string? wanted, Func<FirmwareImage, FirmwarePart?>? ask, out bool used)
    {
        string list = string.Join("; ", image.Parts.Select(p => p.ToString()));
        used = false;
        if (wanted is not null && image.Find(wanted) is { } named)
        {
            used = true;
            if (!named.IsReadable)
                throw new FsException($"'{named.Name}' of the {image.Description} holds {(named.ContentName.Length > 0 ? named.ContentName : "an unknown format")} and cannot be opened.");
            return named;
        }
        IReadOnlyList<FirmwarePart> readable = image.Readable;
        if (readable.Count == 0)
            throw new FsException($"The {image.Description} holds no filesystem, UBI image or cpio archive this program can read. It holds: {list}.");
        if (wanted is not null || readable.Count == 1 || ask is null) return image.PickDefault()!;
        FirmwarePart chosen = ask(image) ?? throw new OperationCanceledException();
        if (!chosen.IsReadable || !image.Parts.Contains(chosen)) throw new FsException("The selected part of the firmware cannot be opened.");
        return chosen;
    }

    /// <summary>Unpacks a compressed part of a firmware file (a gzipped ext2 ramdisk) into a temporary file.</summary>
    private static IBlockSource UnpackPart(IBlockSource data, ArchiveCompression compression, string? tempDirectory,
        IProgress<ProgressInfo>? progress, CancellationToken ct)
    {
        string tmp = NewTempFile(tempDirectory);
        try
        {
            var raw = new BlockSourceStream(data, 0, data.Length);
            using (Stream input = ArchiveCodec.OpenDecompressor(raw, compression))
            using (var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20))
            {
                byte[] buffer = new byte[1 << 17];
                int n;
                while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    output.Write(buffer, 0, n);
                    progress?.Report(new ProgressInfo("unpack", raw.Position, data.Length));
                }
            }
            return new TempFileSource(tmp);
        }
        catch (Exception ex)
        {
            TryDelete(tmp);
            if (ex is InvalidDataException or ZstdSharp.ZstdException or EndOfStreamException)
                throw new FsException($"The {ArchiveCodec.DisplayName(compression)} data of the firmware part is damaged: {ex.Message}", ex);
            if (ex is IOException io && IsDiskFull(io)) throw NoTempSpace(tmp, -1, ex);
            throw;
        }
        finally
        {
            data.Dispose();
        }
    }

    /// <summary>Reads the volumes of a UBI image and selects the one to open.</summary>
    private static (IBlockSource Fs, UbiContainer Container) OpenUbi(IBlockSource source, string? wanted,
        Func<UbiImage, UbiVolumeInfo?>? ask, CancellationToken ct)
    {
        UbiImage image = UbiImage.Read(source, ct);
        UbiVolumeInfo chosen;
        if (wanted is not null)
        {
            chosen = image.Find(wanted)
                ?? throw new FsException($"The UBI image has no volume '{wanted}'. Its volumes: {ListVolumes(image)}.");
            if (!chosen.IsReadable)
                throw new FsException($"Volume {VolumeText(chosen)} holds {(chosen.ContentName.Length > 0 ? chosen.ContentName : "an unknown format")}, " +
                                      "not UBIFS, SquashFS or EROFS, and cannot be opened.");
        }
        else
        {
            IReadOnlyList<UbiVolumeInfo> readable = image.Readable;
            if (readable.Count == 0)
                throw new FsException(image.Volumes.Count == 0
                    ? "The UBI image holds no volumes."
                    : "None of the volumes of this UBI image holds UBIFS, SquashFS or EROFS. Its volumes: " + ListVolumes(image) + ".");
            if (readable.Count == 1 || ask is null) chosen = image.PickDefault()!;
            else
            {
                chosen = ask(image) ?? throw new OperationCanceledException();
                if (!chosen.IsReadable || !image.Volumes.Contains(chosen))
                    throw new FsException("The selected volume does not hold UBIFS, SquashFS or EROFS.");
            }
        }
        return (image.OpenVolume(chosen), new UbiContainer(image, chosen));
    }

    private static string VolumeText(UbiVolumeInfo v) => v.Name.Length > 0 ? $"'{v.Name}' ({v.Id})" : v.Id.ToString();

    private static string ListVolumes(UbiImage image) => string.Join("; ", image.Volumes.Select(v => v.ToString()));

    private static string ListPartitions(PartitionTable table) => string.Join("; ", table.Partitions.Select(p => p.ToString()));

    private static string DescribeUnknown(IBlockSource src, ArchiveCompression? outer, PartitionTable? table)
    {
        if (table is not null)
            return "None of the partitions of this disk image holds SquashFS, EROFS, F2FS, CramFS, romfs, ext2/3/4, FAT or exFAT. Its partitions: " + ListPartitions(table) + ".";
        byte[] head = new byte[8];
        int n = src.Read(0, head);
        string hint = ArchiveCodec.DetectUnsupported(head.AsSpan(0, n)) is { } c ? $" It looks like {c} compressed data." : "";
        if (CpioFormat.IsBinary(head.AsSpan(0, n))) hint = " It looks like a cpio archive in the old binary format, which is not supported (only newc, crc and odc).";
        if (outer is not null) hint = $" It was unpacked from a {ArchiveCodec.DisplayName(outer.Value)} file, but the content is not a known image.";
        return "The file is not a SquashFS, EROFS, CramFS, romfs, ext2/3/4, F2FS, FAT, UBIFS or JFFS2 image, UBI image, disk image with such a partition, tar or cpio archive." + hint;
    }

    /// <summary>Decompresses a whole file into a temporary one that is deleted when the source is disposed.</summary>
    private static IBlockSource Unpack(FileBlockSource file, ArchiveCompression compression, string? tempDirectory,
        IProgress<ProgressInfo>? progress, CancellationToken ct)
    {
        string tmp = NewTempFile(tempDirectory);
        try
        {
            var raw = new BlockSourceStream(file, 0, file.Length);
            using (Stream input = ArchiveCodec.OpenDecompressor(raw, compression))
            using (var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20))
            {
                byte[] buffer = new byte[1 << 17];
                int n;
                while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    output.Write(buffer, 0, n);
                    progress?.Report(new ProgressInfo("unpack", raw.Position, file.Length));
                }
            }
            var unpacked = new TempFileSource(tmp);
            file.Dispose();
            return unpacked;
        }
        catch (Exception ex)
        {
            TryDelete(tmp);
            if (ex is InvalidDataException or ZstdSharp.ZstdException or EndOfStreamException)
                throw new FsException($"The {ArchiveCodec.DisplayName(compression)} data is damaged: {ex.Message}", ex);
            if (ex is IOException io && IsDiskFull(io)) throw NoTempSpace(tmp, -1, ex);
            throw;
        }
    }

    /// <summary>
    /// Unpacks the image file of a zip or 7z archive into a temporary file: the one given by name, the one the
    /// caller picks when there are several, or else the most likely one.
    /// </summary>
    private static (IBlockSource Source, ArchiveSource Info) UnpackEntry(FileBlockSource file, string path, ArchiveCompression kind,
        string? tempDirectory, string? wanted, Func<ImageArchive, ArchiveEntry?>? ask, IProgress<ProgressInfo>? progress, CancellationToken ct)
    {
        using ImageArchive archive = ImageArchive.Open(path, kind);
        string what = ArchiveCodec.DisplayName(kind);
        var files = archive.Candidates.ToList();
        string list = string.Join("; ", files.Select(e => $"{e.Name} ({DiskText.Size(e.Size)})"));
        ArchiveEntry entry;
        if (wanted is not null)
        {
            entry = archive.Find(wanted) ?? throw new FsException($"The {what} archive has no file '{wanted}'. It holds: {(list.Length > 0 ? list : "no files")}.");
            if (entry.Size == 0) throw new FsException($"'{entry.Name}' in the {what} archive is empty.");
        }
        else if (files.Count == 0)
        {
            throw new FsException($"The {what} archive holds no files.");
        }
        else if (files.Count > 1 && files.Count(e => ImageArchive.LooksLikeImage(e.Name)) != 1 && ask is not null)
        {
            // Several images, or several files none of which is named like one: the user decides.
            entry = ask(archive) ?? throw new OperationCanceledException();
        }
        else
        {
            entry = archive.DefaultImage()!;
        }

        string dir = tempDirectory ?? Path.GetTempPath();
        EnsureTempSpace(dir, entry.Size);
        string tmp = NewTempFile(tempDirectory);
        try
        {
            using (Stream input = archive.OpenEntry(entry))
            using (var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20))
            {
                byte[] buffer = new byte[1 << 17];
                long done = 0;
                int n;
                while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    output.Write(buffer, 0, n);
                    done += n;
                    progress?.Report(new ProgressInfo("unpack", done, entry.Size));
                }
            }
            var info = new ArchiveSource(kind, entry.Name, archive.Methods,
                archive.Entries.Where(e => e.Index != entry.Index).Select(e => e.IsDirectory ? e.Name + "/" : e.Name).ToList());
            var unpacked = new TempFileSource(tmp);
            file.Dispose();
            return (unpacked, info);
        }
        catch (Exception ex)
        {
            TryDelete(tmp);
            if (ex is InvalidDataException or ZstdSharp.ZstdException or EndOfStreamException)
                throw new FsException($"The {what} archive is damaged: {ex.Message}", ex);
            if (ex is IOException io && IsDiskFull(io)) throw NoTempSpace(tmp, entry.Size, ex);
            throw;
        }
    }

    /// <summary>Free bytes on the disk that holds <paramref name="path"/>, or null when it cannot be told.</summary>
    public static long? FreeSpace(string path)
    {
        try
        {
            string full = Path.GetFullPath(path);
            DriveInfo? best = null;
            foreach (DriveInfo d in DriveInfo.GetDrives())
            {
                string root = d.RootDirectory.FullName;
                if (!full.StartsWith(root, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) continue;
                if (best is null || root.Length > best.RootDirectory.FullName.Length) best = d;
            }
            return best is { IsReady: true } ? best.AvailableFreeSpace : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
            return null;
        }
    }

    private static void EnsureTempSpace(string dir, long needed)
    {
        if (FreeSpace(dir) is { } free && free < needed + (64L << 20))
            throw new FsException(
                $"There is not enough free space in the folder for temporary files ('{dir}') to unpack the image: it needs {DiskText.Size(needed)}, " +
                $"{DiskText.Size(free)} are free. Choose a folder on another disk in Settings (folder for temporary files).");
    }

    private static bool IsDiskFull(IOException ex) =>
        ex.HResult is unchecked((int)0x80070070) or unchecked((int)0x80070027) or 28
        || ex.Message.Contains("No space left", StringComparison.OrdinalIgnoreCase);

    private static FsException NoTempSpace(string tmp, long needed, Exception inner) => new FsException(
        $"The disk with the folder for temporary files ('{Path.GetDirectoryName(tmp)}') ran out of space while the image was unpacked" +
        (needed > 0 ? $" (it needs {DiskText.Size(needed)})" : " (the unpacked image is several times larger than the compressed file)") +
        ". Choose a folder on another disk in Settings (folder for temporary files).", inner);

    private static string NewTempFile(string? tempDirectory)
    {
        string dir = tempDirectory ?? Path.GetTempPath();
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "fsforge-" + Guid.NewGuid().ToString("N") + ".img");
    }

    /// <summary>
    /// The content of a file shared by the documents opened from it: every <see cref="Share"/> gives a handle,
    /// and the content is closed (a temporary file deleted) when the last handle is.
    /// </summary>
    private sealed class SharedBlockSource(IBlockSource inner)
    {
        private int _handles;
        private bool _closed;

        public IBlockSource Share()
        {
            lock (this)
            {
                ObjectDisposedException.ThrowIf(_closed, this);
                _handles++;
            }
            return new Handle(this);
        }

        private void Release()
        {
            lock (this)
            {
                if (--_handles > 0) return;
                _closed = true;
            }
            inner.Dispose();
        }

        private sealed class Handle(SharedBlockSource owner) : IBlockSource
        {
            private int _disposed;

            public long Length => owner.Length;
            public int Read(long offset, Span<byte> buffer) => owner.Read(offset, buffer);

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) == 0) owner.Release();
            }
        }

        private long Length => inner.Length;
        private int Read(long offset, Span<byte> buffer) => inner.Read(offset, buffer);
    }

    /// <summary>A temporary file that disappears together with the source reading it.</summary>
    private sealed class TempFileSource(string path) : IBlockSource
    {
        private readonly FileBlockSource _inner = new(path);

        public long Length => _inner.Length;
        public int Read(long offset, Span<byte> buffer) => _inner.Read(offset, buffer);

        public void Dispose()
        {
            _inner.Dispose();
            TryDelete(path);
        }
    }

    /// <summary>Creates an empty image that exists only in memory until it is saved.</summary>
    public static ImageDocument CreateNew(ImageFormat format)
    {
        var tree = new FsTree(0x1ED, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        return new ImageDocument(tree, format, null);
    }

    // ----------------------------------------------------------------- save

    /// <summary>
    /// Save parameters that reproduce the source image as closely as possible when the format is kept,
    /// and sensible defaults when it is converted.
    /// </summary>
    public SaveOptions CreateSaveOptions(ImageFormat? format = null, SaveOptions? defaults = null)
    {
        SaveOptions o = defaults?.Clone() ?? new SaveOptions();
        o.Format = format ?? Format;
        if (Ubifs is not null) o.Ubifs = UbifsOptions.FromInfo(Ubifs);
        if (Jffs2 is not null) o.Jffs2 = Jffs2Options.FromInfo(Jffs2);
        if (Fat is not null) o.Fat = FatOptions.FromInfo(Fat);
        if (ExFat is not null) o.ExFat = ExFatOptions.FromInfo(ExFat);
        if (Erofs is not null)
        {
            // The method, the cluster size and the identity of the image are kept; the effort stays as configured.
            ErofsOptions e = ErofsOptions.FromInfo(Erofs);
            (e.Lz4Level, e.LzmaEffort, e.ZstdLevel, e.DeflateLevel, e.Threads) = (o.Erofs.Lz4Level, o.Erofs.LzmaEffort, o.Erofs.ZstdLevel, o.Erofs.DeflateLevel, o.Erofs.Threads);
            o.Erofs = e;
        }
        // A filesystem that goes into a UBI image is made for the erase blocks of that image.
        if (Ubifs is null && Ubi is not null)
        {
            o.Ubifs.LebSize = Ubi.Volume.LebSize;
            o.Ubifs.MinIoSize = Ubi.Image.GuessMinIoSize();
        }
        if (SquashFs is not null) o.SquashFs = SquashFsOptions.FromInfo(SquashFs);
        if (Ext is not null) o.Ext = ExtOptions.FromInfo(Ext);
        if (Tar is not null) o.Tar = TarOptions.FromInfo(Tar);
        if (Cramfs is not null)
        {
            // The layout of the source; the compression level stays as configured.
            CramfsOptions c = CramfsOptions.FromInfo(Cramfs);
            (c.Level, c.Threads) = (o.Cramfs.Level, o.Cramfs.Threads);
            o.Cramfs = c;
        }
        if (Romfs is not null) o.Romfs = RomfsOptions.FromInfo(Romfs);
        if (F2fs is not null)
        {
            // The size and the identity of the source; the free space stays as configured.
            F2fsOptions f = F2fsOptions.FromInfo(F2fs);
            (f.ExtraFreeBytes, f.StoreXattrs) = (o.F2fs.ExtraFreeBytes, o.F2fs.StoreXattrs);
            o.F2fs = f;
        }
        if (Cpio is not null)
        {
            // The layout of the source; the compression levels stay as configured.
            CpioOptions c = CpioOptions.FromInfo(Cpio);
            (c.GzipLevel, c.ZstdLevel, c.XzEffort, c.Lz4Level, c.Threads) = (o.Cpio.GzipLevel, o.Cpio.ZstdLevel, o.Cpio.XzEffort, o.Cpio.Lz4Level, o.Cpio.Threads);
            o.Cpio = c;
        }
        return o;
    }

    /// <summary>True when saving with these options writes the whole disk image, UBI image or firmware and not the filesystem alone.</summary>
    public bool WritesContainer(SaveOptions options) =>
        options.KeepContainer && (
            FirmwareTakes(options)
            || (Container is not null || Ubi is not null) && options.Format is not (ImageFormat.Tar or ImageFormat.Cpio or ImageFormat.Jffs2)
            && !(Ubi is not null && options.Format is ImageFormat.Fat or ImageFormat.ExFat or ImageFormat.F2fs)
            // A logical partition holds a filesystem image; a boot image holds a cpio ramdisk.
            || Android is not null && (Android.Image.Kind == AndroidImageKind.Super
                ? options.Format is not (ImageFormat.Tar or ImageFormat.Cpio or ImageFormat.Jffs2 or ImageFormat.Ubifs)
                : options.Format == ImageFormat.Cpio));

    /// <summary>True when saving with these options writes the firmware file again around the new content.</summary>
    public bool WritesFirmware(SaveOptions options) => options.KeepContainer && FirmwareTakes(options);

    /// <summary>The firmware can be rebuilt, and the format fits the part that was opened.</summary>
    private bool FirmwareTakes(SaveOptions options) =>
        Firmware is { } fw && fw.Image.CanRebuild(fw.Part, out _) && fw.Part.Content switch
        {
            PartitionContent.Cpio => options.Format == ImageFormat.Cpio,
            PartitionContent.Ubi => options.Format is ImageFormat.Ubifs or ImageFormat.SquashFs or ImageFormat.Erofs or ImageFormat.Ext or ImageFormat.Cramfs or ImageFormat.Romfs,
            PartitionContent.Ubifs => options.Format == ImageFormat.Ubifs,
            _ => options.Format is not (ImageFormat.Tar or ImageFormat.Cpio or ImageFormat.Ubifs),
        };

    /// <summary>True when saving with these options writes a UBI image: the one the document came from, or a new one.</summary>
    public bool WritesUbi(SaveOptions options) =>
        Ubi is not null && WritesContainer(options) ||
        Container is null && options.NewUbi && options.Format is ImageFormat.Ubifs or ImageFormat.SquashFs;

    /// <summary>
    /// True when saving with these options writes the changes into the overlay (<see cref="Overlay"/>) and keeps the
    /// SquashFS byte for byte; false when the merged content is written as one filesystem.
    /// </summary>
    public bool WritesOverlay(SaveOptions options) =>
        _layers is not null && options.KeepContainer && !options.MergeOverlay && !options.NewUbi && options.Format == ImageFormat.SquashFs;

    /// <summary>Writes a tree to a stream in the selected format; returns the writer's warnings.</summary>
    public static IReadOnlyList<string> WriteTo(FsTree tree, Stream output, SaveOptions options,
        IProgress<ProgressInfo>? progress = null, CancellationToken ct = default) => options.Format switch
    {
        ImageFormat.SquashFs => SquashFsWriter.Write(tree, output, options.SquashFs, progress, ct),
        ImageFormat.Ext => ExtWriter.Write(tree, output, options.Ext, progress, ct),
        ImageFormat.Ubifs => UbifsWriter.Write(tree, output, options.Ubifs, progress, ct),
        ImageFormat.Jffs2 => Jffs2Writer.Write(tree, output, options.Jffs2, progress, ct),
        ImageFormat.Fat => FatWriter.Write(tree, output, options.Fat, progress, ct),
        ImageFormat.ExFat => ExFatWriter.Write(tree, output, options.ExFat, progress, ct),
        ImageFormat.Erofs => ErofsWriter.Write(tree, output, options.Erofs, progress, ct, options.TempDirectory),
        ImageFormat.Cpio => CpioWriter.Write(tree, output, options.Cpio, null, progress, ct),
        ImageFormat.Cramfs => CramfsWriter.Write(tree, output, options.Cramfs, progress, ct, options.TempDirectory),
        ImageFormat.Romfs => RomfsWriter.Write(tree, output, options.Romfs, progress, ct),
        ImageFormat.F2fs => F2fsWriter.Write(tree, output, options.F2fs, progress, ct),
        _ => TarWriter.Write(tree, output, options.Tar, null, progress, ct),
    };

    /// <summary>Outcome of <see cref="Save"/>.</summary>
    /// <param name="UpdatedFiles">Files next to the image that were brought up to date: checksum files, block maps.</param>
    public sealed record SaveResult(ImageDocument Document, IReadOnlyList<string> Warnings, long BytesWritten, IReadOnlyList<string>? UpdatedFiles = null);

    /// <summary>
    /// Writes the image to <paramref name="path"/> and reopens it. The data goes to a temporary file
    /// first and is verified there, so a failure never damages an existing file. On success this
    /// document is disposed and the returned one takes its place.
    /// <para>
    /// A filesystem opened from a partition of a disk image is written back as the whole disk image
    /// (see <see cref="SaveOptions.KeepContainer"/>). A name ending in .gz, .xz or .zst makes the
    /// image compressed.
    /// </para>
    /// </summary>
    public SaveResult Save(string path, SaveOptions options, IProgress<ProgressInfo>? progress = null, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        path = Path.GetFullPath(path);
        var warnings = new List<string>();
        bool samePath = FilePath is not null && string.Equals(FilePath, path,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

        // Fail early, before the long write, when the target obviously cannot be replaced.
        if (Directory.Exists(path)) throw new FsException($"'{path}' is a folder.");
        if (samePath && Firmware is not null && !WritesFirmware(options))
            throw new FsException($"The file is a firmware image ({Firmware.Image.Description}), and these options write the " +
                                  $"{(options.Format is ImageFormat.Tar or ImageFormat.Cpio ? "archive" : "filesystem")} alone: saving over it would replace the whole firmware. Save under another name.");
        if (File.Exists(path))
        {
            if ((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
                throw new FsException($"'{path}' is read-only. Remove the attribute or choose another name.");
            if (!samePath) EnsureNotLocked(path);
        }

        bool overlayOut = WritesOverlay(options);
        // What the saved file is opened with again: the overlay as before, or the SquashFS alone when it was shown alone.
        bool? reopenOverlay = overlayOut ? true : _layers is null && _overlayArea is not null ? false : null;
        DiskContainer? container = WritesContainer(options) ? Container : null;
        AndroidContainer? android = WritesContainer(options) ? Android : null;
        FirmwareContainer? firmwareOut = WritesFirmware(options) ? Firmware : null;
        int partition = container?.Partition.Number ?? 0;
        bool ubiOut = WritesUbi(options);
        if (options.NewUbi && !ubiOut && Ubi is null && options.Format is ImageFormat.Ext or ImageFormat.Tar or ImageFormat.Cpio or ImageFormat.Jffs2 or ImageFormat.Fat or ImageFormat.ExFat or ImageFormat.Erofs
            or ImageFormat.Cramfs or ImageFormat.Romfs)
            throw new FsException("Only UBIFS and SquashFS can be wrapped into a UBI image.");
        // The volume to look into when the written UBI image is read back.
        string? volume = android is not null ? android.Part.Name
            : firmwareOut is not null ? (Ubi is null ? firmwareOut.Part.Name : $"{firmwareOut.Part.Name}:{Ubi.Volume.Id}")
            : !ubiOut ? null : Ubi is not null && WritesContainer(options) ? Ubi.Volume.Id.ToString() : options.Ubi.VolumeId.ToString();
        // A tar archive carries its compression in its own options; an image gets it from the file name.
        ArchiveCompression outer = options.Format is ImageFormat.Tar or ImageFormat.Cpio ? ArchiveCompression.None : ArchiveCodec.ImageCompressionFromFileName(path);

        // "tmp" becomes the target file. A compressed image is first written raw to "raw" and verified there.
        string tmp = path + ".fsforge-tmp";
        string raw = tmp;
        byte[]? bmap = null;
        try
        {
            if (outer != ArchiveCompression.None) raw = NewTempFile(options.TempDirectory);
            using (var fs = new FileStream(raw, FileMode.Create, FileAccess.ReadWrite, FileShare.Read, 1 << 20))
            {
                if (overlayOut) WriteOverlay(fs, warnings, progress, ct);
                else if (container is not null) WriteDisk(fs, container, options, warnings, progress, ct);
                else if (android is not null) WriteAndroid(fs, android, options, warnings, progress, ct);
                else if (firmwareOut is not null) WriteFirmware(fs, firmwareOut, ubiOut, options, warnings, progress, ct);
                else if (ubiOut) WriteUbi(fs, options, warnings, progress, ct);
                else
                {
                    warnings.AddRange(WriteTo(Tree, fs, options, progress, ct));
                    if (_layers is not null && Container is null && options.KeepContainer && options.Format == ImageFormat.SquashFs)
                    {
                        // A file that holds the partition: zeros where the overlay was, so that writing it to the partition
                        // clears the old overlay instead of laying it over the new SquashFS again.
                        long overlayAt = AlignUp(fs.Length, OverlayAlign);
                        fs.SetLength(Math.Max(overlayAt + OverlayAlign, _overlayArea!.Value.Length));
                        warnings.Add("The content of the overlay (the changes made on the device) is now part of the SquashFS. Behind it the file " +
                                     "is filled with zeros up to its old size, so that the device creates a new, empty overlay on first boot.");
                    }
                }
                fs.Flush(flushToDisk: true);
            }

            if (options.Verify != VerifyLevel.None)
            {
                ct.ThrowIfCancellationRequested();
                using ImageDocument check = Open(raw, options.TempDirectory, searchEmbedded: false, null, ct, partition, volume: volume, overlay: overlayOut);
                List<string> problems = TreeComparer.Compare(Tree, check.Tree, TreeComparer.RulesFor(options),
                    options.Verify == VerifyLevel.Content, progress, ct);
                if (container is not null) problems.AddRange(CompareSurroundings(container, check.Container, ct));
                if (overlayOut) problems.AddRange(CompareLowerLayer(raw, ct));
                if (ubiOut && Ubi is not null && WritesContainer(options)) problems.AddRange(CompareVolumes(Ubi, check.Ubi, ct));
                if (android is not null) problems.AddRange(CompareAndroid(android, check.Android, ct));
                if (firmwareOut is not null) problems.AddRange(CompareFirmware(firmwareOut, check.Firmware, ct));
                if (problems.Count > 0)
                {
                    string list = string.Join(Environment.NewLine, problems.Take(10));
                    throw new FsException(
                        "The written image does not match the source and was discarded; the original file is untouched." +
                        Environment.NewLine + list + (problems.Count > 10 ? Environment.NewLine + $"... and {problems.Count - 10} more." : ""));
                }
            }

            bmap = Sidecars.FindBmap(path) is not null ? Sidecars.BuildBmap(raw, progress, ct) : null;
            if (outer != ArchiveCompression.None)
                Compress(raw, tmp, outer, options, progress, ct, Archive?.EntryName ?? ArchiveCodec.InnerImageName(path), Archive, FilePath);
        }
        catch (Exception ex)
        {
            TryDelete(tmp);
            if (ex is IOException io && IsDiskFull(io))
                throw new FsException(raw != tmp
                    ? $"There is not enough free space. The new image is first written uncompressed to the folder for temporary files ('{Path.GetDirectoryName(raw)}'), " +
                      $"then compressed into '{Path.GetDirectoryName(path)}'. Free some space or choose a folder for temporary files on another disk in Settings."
                    : $"There is not enough free space in '{Path.GetDirectoryName(path)}' for the new image.", ex);
            if (ex is IOException or UnauthorizedAccessException)
                throw new FsException($"The image could not be written: {ex.Message}", ex);
            throw;
        }
        finally
        {
            if (raw != tmp) TryDelete(raw);
        }

        long written = new FileInfo(tmp).Length;
        if (samePath)
        {
            // The file being replaced is our own source: it has to be closed first. Everything the new
            // image needs is already in the verified temporary file.
            Dispose();
            try
            {
                Swap(tmp, path, options.KeepBackup);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new FsException(
                    $"The new image was written to '{tmp}' but could not replace '{path}': {ex.Message} " +
                    "Rename the temporary file manually.", ex);
            }
        }
        else
        {
            try
            {
                Swap(tmp, path, options.KeepBackup);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                TryDelete(tmp);
                throw new FsException($"The image could not be saved as '{path}': {ex.Message}", ex);
            }
            Dispose();
        }

        // Files next to the image that describe its old contents: checksums are recomputed, a block map rebuilt.
        var updated = new List<string>();
        warnings.AddRange(Sidecars.Update(path, bmap, updated));

        ImageDocument reopened = Open(path, options.TempDirectory, searchEmbedded: false, null, CancellationToken.None, partition, volume: volume,
            archiveEntry: outer is ArchiveCompression.Zip or ArchiveCompression.SevenZip ? Archive?.EntryName ?? ArchiveCodec.InnerImageName(path) : null,
            overlay: reopenOverlay);
        return new SaveResult(reopened, warnings, written, updated);
    }

    // ------------------------------------------------------------- overlay

    /// <summary>The SquashFS with the overlay behind it, in the unpacked file: where it starts, and the source to read it from.</summary>
    private (long Start, IBlockSource Source, bool Shared) OverlaySource()
    {
        if (Container is { } disk) return (disk.Partition.Offset, disk.Disk, false);
        if (_whole is null || _overlayArea is null) throw new InvalidOperationException("The document has no overlay.");
        return (_overlayArea.Value.Offset, _whole.Share(), true);
    }

    /// <summary>
    /// Writes the file again with a new overlay filesystem: its "upper" folder holds what differs from the
    /// SquashFS. Everything else - the SquashFS, the rest of the partition, other partitions - is copied as it is.
    /// </summary>
    private void WriteOverlay(FileStream fs, List<string> warnings, IProgress<ProgressInfo>? progress, CancellationToken ct)
    {
        OverlayInfo info = _layers!.Info;
        (long start, IBlockSource source, bool shared) = OverlaySource();
        try
        {
            long overlayStart = start + info.Offset, overlayEnd = overlayStart + info.Length;
            (FsTree data, _) = _layers.BuildData(ct);
            using (data)
            {
                CopyRange(source, 0, overlayStart, fs, progress, ct);
                var o = new SaveOptions { Format = info.Format, Verify = VerifyLevel.None };
                if (info.Ext is { } ext) o.Ext = ExtOptions.FromInfo(ext);
                if (info.F2fs is { } f2) o.F2fs = F2fsOptions.FromInfo(f2);
                fs.Position = overlayStart;
                try
                {
                    warnings.AddRange(WriteTo(data, fs, o, progress, ct).Select(w => "Overlay: " + w));
                }
                catch (FsNoSpaceException)
                {
                    throw new FsException($"The changes do not fit into the overlay ({DiskText.Size(info.Length)}). Remove some files, " +
                                          "or save with the overlay merged into the SquashFS.");
                }
                if (fs.Length > overlayEnd)
                    throw new FsException($"The new overlay takes {DiskText.Size(fs.Length - overlayStart)}, more than the {DiskText.Size(info.Length)} of the old one.");
            }
            if (source.Length > overlayEnd) CopyRange(source, overlayEnd, source.Length - overlayEnd, fs, progress, ct);
            if (fs.Length < source.Length) fs.SetLength(source.Length);
        }
        finally
        {
            if (shared) source.Dispose();
        }
    }

    /// <summary>Checks that the written file has the SquashFS and everything in front of it unchanged.</summary>
    private List<string> CompareLowerLayer(string raw, CancellationToken ct)
    {
        var problems = new List<string>();
        (long start, IBlockSource source, bool shared) = OverlaySource();
        try
        {
            using var written = new FileBlockSource(raw);
            long end = start + _layers!.Info.Offset;
            byte[] x = new byte[1 << 20], y = new byte[1 << 20];
            for (long offset = 0; offset < end;)
            {
                ct.ThrowIfCancellationRequested();
                int n = (int)Math.Min(x.Length, end - offset);
                source.ReadExactly(offset, x.AsSpan(0, n));
                written.ReadExactly(offset, y.AsSpan(0, n));
                if (!x.AsSpan(0, n).SequenceEqual(y.AsSpan(0, n)))
                {
                    problems.Add("The SquashFS or the data in front of it differs from the source, although only the overlay was to be written.");
                    break;
                }
                offset += n;
            }
        }
        catch (FsException ex)
        {
            problems.Add("The written file is shorter than expected: " + ex.Message);
        }
        finally
        {
            if (shared) source.Dispose();
        }
        return problems;
    }

    // ------------------------------------------------------ Android image

    /// <summary>Writes the Android container again with the new filesystem or ramdisk in the part that was open.</summary>
    private void WriteAndroid(FileStream output, AndroidContainer c, SaveOptions options, List<string> warnings,
        IProgress<ProgressInfo>? progress, CancellationToken ct)
    {
        string tmp = NewTempFile(options.TempDirectory);
        try
        {
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.ReadWrite, FileShare.Read, 1 << 20))
                warnings.AddRange(WriteTo(Tree, fs, options, progress, ct));
            using var data = new FileBlockSource(tmp);
            c.Image.Write(output, c.Part, data, warnings, progress, ct);
        }
        finally
        {
            TryDelete(tmp);
        }
    }

    /// <summary>Checks that everything the container holds besides the rewritten part reads the same.</summary>
    private static List<string> CompareAndroid(AndroidContainer source, AndroidContainer? written, CancellationToken ct)
    {
        var problems = new List<string>();
        if (written is null)
        {
            problems.Add("The written file is not an Android image.");
            return problems;
        }
        var after = written.Image.FixedSections().ToDictionary(s => s.Name, s => s.Data);
        byte[] x = new byte[1 << 20], y = new byte[1 << 20];
        foreach ((string name, IBlockSource a) in source.Image.FixedSections())
        {
            if (name == source.Part.Name || name == "ramdisk:" + source.Part.Name) continue;
            if (!after.TryGetValue(name, out IBlockSource? b) || b.Length != a.Length)
            {
                problems.Add($"'{name}' of the Android image is missing or differs in the written image.");
                continue;
            }
            for (long offset = 0; offset < a.Length; offset += x.Length)
            {
                ct.ThrowIfCancellationRequested();
                int n = (int)Math.Min(x.Length, a.Length - offset);
                a.ReadExactly(offset, x.AsSpan(0, n));
                b.ReadExactly(offset, y.AsSpan(0, n));
                if (x.AsSpan(0, n).SequenceEqual(y.AsSpan(0, n))) continue;
                problems.Add($"The content of '{name}' differs from the source Android image.");
                break;
            }
        }
        return problems;
    }

    // ------------------------------------------------------------ firmware

    /// <summary>
    /// Writes the firmware again with the new filesystem, ramdisk or UBI image in the part that was open. A part
    /// that was stored compressed (a gzipped ext2 initrd) is compressed the same way again.
    /// </summary>
    private void WriteFirmware(FileStream output, FirmwareContainer c, bool ubi, SaveOptions options, List<string> warnings,
        IProgress<ProgressInfo>? progress, CancellationToken ct)
    {
        string tmp = NewTempFile(options.TempDirectory), packed = "";
        try
        {
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.ReadWrite, FileShare.Read, 1 << 20))
            {
                if (ubi) WriteUbi(fs, options, warnings, progress, ct);
                else warnings.AddRange(WriteTo(Tree, fs, options, progress, ct));
            }
            string content = tmp;
            if (c.Part.Packed is { } compression)
            {
                packed = NewTempFile(options.TempDirectory);
                var o = new TarOptions { Compression = compression, GzipLevel = 9, XzEffort = 1, ZstdLevel = 19, Lz4Level = 12, Threads = options.Tar.Threads };
                using (var input = new FileStream(tmp, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
                using (var file = new FileStream(packed, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                using (Stream z = ArchiveCodec.OpenCompressor(file, o))
                    input.CopyTo(z, 1 << 20);
                content = packed;
            }
            using var data = new FileBlockSource(content);
            c.Image.Write(output, c.Part, data, warnings, progress, ct);
        }
        finally
        {
            TryDelete(tmp);
            if (packed.Length > 0) TryDelete(packed);
        }
    }

    /// <summary>Checks that the written firmware is intact and that everything besides the rewritten part reads the same.</summary>
    private static List<string> CompareFirmware(FirmwareContainer source, FirmwareContainer? written, CancellationToken ct)
    {
        var problems = new List<string>();
        if (written is null || written.Image.Kind != source.Image.Kind)
        {
            problems.Add($"The written file is not a {source.Image.Kind} with the part '{source.Part.Name}'.");
            return problems;
        }
        if (!written.Image.ChecksumsValid)
            problems.Add($"The checksums of the written {written.Image.Kind} do not match its data.");
        if (source.Image.FwtoolChecksumsValid == true && written.Image.FwtoolChecksumsValid != true)
            problems.Add("The checksums of the OpenWrt metadata (fwtool) blocks of the written firmware are wrong.");
        var after = written.Image.FixedSections(written.Part).ToDictionary(s => s.Name, s => s.Data);
        byte[] x = new byte[1 << 20], y = new byte[1 << 20];
        foreach ((string name, IBlockSource a) in source.Image.FixedSections(source.Part))
        {
            if (!after.TryGetValue(name, out IBlockSource? b) || b.Length != a.Length)
            {
                problems.Add($"'{name}' of the firmware is missing or differs in the written image.");
                continue;
            }
            for (long offset = 0; offset < a.Length; offset += x.Length)
            {
                ct.ThrowIfCancellationRequested();
                int n = (int)Math.Min(x.Length, a.Length - offset);
                a.ReadExactly(offset, x.AsSpan(0, n));
                b.ReadExactly(offset, y.AsSpan(0, n));
                if (x.AsSpan(0, n).SequenceEqual(y.AsSpan(0, n))) continue;
                problems.Add($"The content of '{name}' differs from the source firmware.");
                break;
            }
        }
        return problems;
    }

    // ---------------------------------------------------------- UBI image

    /// <summary>
    /// Writes a UBI image around the filesystem: the image the document was opened from, with the
    /// other volumes copied as they are, or a new image with a single volume.
    /// </summary>
    private void WriteUbi(FileStream output, SaveOptions options, List<string> warnings, IProgress<ProgressInfo>? progress, CancellationToken ct)
    {
        UbiContainer? source = Ubi is not null && WritesContainer(options) ? Ubi : null;
        int pebSize, vidOffset, dataOffset, lebSize, reserved;
        uint sequence;
        if (source is not null)
        {
            (pebSize, vidOffset, dataOffset, sequence) = (source.Image.PebSize, source.Image.VidHeaderOffset, source.Image.DataOffset, source.Image.ImageSequence);
            lebSize = source.Volume.LebSize;
            reserved = source.Volume.ReservedLebs;
        }
        else
        {
            UbiOptions u = options.Ubi;
            u.Validate();
            (pebSize, vidOffset, dataOffset, lebSize) = (u.PebSize, u.VidHeaderOffset, u.DataOffset, u.LebSize);
            sequence = (uint)Random.Shared.NextInt64(1, uint.MaxValue);
            reserved = (int)Math.Min(int.MaxValue, u.VolumeBytes / lebSize);
        }

        SaveOptions o = options;
        if (options.Format == ImageFormat.Ubifs)
        {
            o = options.Clone();
            // The kernel refuses a filesystem whose erase block or I/O unit differs from that of its volume.
            if (o.Ubifs.LebSize != lebSize)
            {
                if (source is not null && Format == ImageFormat.Ubifs)
                    throw new FsException($"The UBIFS erase block size ({o.Ubifs.LebSize}) must stay the erase block size of the UBI volume ({lebSize}).");
                o.Ubifs.LebSize = lebSize;
            }
            if (source is null) o.Ubifs.MinIoSize = options.Ubi.MinIoSize;
            if (o.Ubifs.VolumeLebCount == 0) o.Ubifs.VolumeLebCount = reserved;
        }

        string tmp = NewTempFile(options.TempDirectory);
        try
        {
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.ReadWrite, FileShare.Read, 1 << 20))
                warnings.AddRange(WriteTo(Tree, fs, o, progress, ct));
            using var data = new FileBlockSource(tmp);

            // What the volume table has to reserve: the image, and for UBIFS a main area that holds its journal.
            int needed = Math.Max((int)((data.Length + lebSize - 1) / lebSize), UbifsReader.MinimumVolumeLebs(data));
            var volumes = new List<UbiVolumeSpec>();
            if (source is null)
            {
                volumes.Add(new UbiVolumeSpec
                {
                    Id = options.Ubi.VolumeId, Name = options.Ubi.VolumeName, Data = data,
                    ReservedLebs = Math.Max(reserved, needed), AutoResize = options.Ubi.AutoResize,
                });
            }
            else
            {
                UbiVolumeInfo opened = source.Volume;
                if (reserved > 0 && needed > reserved)
                    warnings.Add($"The filesystem no longer fits into volume {VolumeText(opened)} ({reserved} erase blocks): the volume was enlarged to " +
                                 $"{needed} erase blocks. The flash must have room for it.");
                foreach (UbiVolumeInfo v in source.Image.Volumes)
                {
                    bool replaced = ReferenceEquals(v, opened);
                    volumes.Add(new UbiVolumeSpec
                    {
                        Id = v.Id, Name = v.Name, IsStatic = v.IsStatic, AutoResize = v.AutoResize, Alignment = v.Alignment, ExtraFlags = v.Flags,
                        Data = replaced ? data : source.Image.OpenVolume(v),
                        ReservedLebs = replaced ? Math.Max(reserved, needed) : v.ReservedLebs,
                        IsStored = replaced ? null : lnum => source.Image.IsStored(v, lnum),
                    });
                }
            }
            UbiWriter.Write(output, pebSize, vidOffset, dataOffset, sequence, volumes, progress, ct);
        }
        finally
        {
            TryDelete(tmp);
        }
    }

    /// <summary>Checks that the volumes that were not rewritten read the same in the written UBI image.</summary>
    private static List<string> CompareVolumes(UbiContainer source, UbiContainer? written, CancellationToken ct)
    {
        var problems = new List<string>();
        if (written is null)
        {
            problems.Add("The written file is not a UBI image.");
            return problems;
        }
        byte[] x = new byte[1 << 20], y = new byte[1 << 20];
        foreach (UbiVolumeInfo a in source.Image.Volumes)
        {
            if (ReferenceEquals(a, source.Volume)) continue;
            UbiVolumeInfo? b = written.Image.Volumes.FirstOrDefault(v => v.Id == a.Id);
            if (b is null || b.Name != a.Name || b.IsStatic != a.IsStatic || b.Length != a.Length)
            {
                problems.Add($"Volume {VolumeText(a)} of the UBI image is missing or differs in the written image.");
                continue;
            }
            IBlockSource sa = source.Image.OpenVolume(a), sb = written.Image.OpenVolume(b);
            for (long offset = 0; offset < a.Length; offset += x.Length)
            {
                ct.ThrowIfCancellationRequested();
                int n = (int)Math.Min(x.Length, a.Length - offset);
                sa.ReadExactly(offset, x.AsSpan(0, n));
                sb.ReadExactly(offset, y.AsSpan(0, n));
                if (x.AsSpan(0, n).SequenceEqual(y.AsSpan(0, n))) continue;
                problems.Add($"The content of volume {VolumeText(a)} differs from the source UBI image.");
                break;
            }
        }
        return problems;
    }

    // ------------------------------------------------------ disk container

    /// <summary>libfstools puts the writable overlay of an OpenWrt image at the next 64 KiB boundary after the SquashFS.</summary>
    private const long OverlayAlign = 0x10000;

    private const long Mebibyte = 1L << 20;

    private static long AlignUp(long value, long step) => (value + step - 1) / step * step;

    /// <summary>
    /// Writes the disk image with a new filesystem in the partition the document was opened from.
    /// Everything outside that partition is copied as it is.
    /// </summary>
    private void WriteDisk(FileStream fs, DiskContainer c, SaveOptions options, List<string> warnings,
        IProgress<ProgressInfo>? progress, CancellationToken ct)
    {
        PartitionInfo part = c.Partition;
        IBlockSource disk = c.Disk;
        long slot = part.Length;                    // room according to the partition table
        long stored = part.StoredLength;            // how much of it the file actually had
        bool canGrow = c.CanGrow;
        bool squash = options.Format == ImageFormat.SquashFs;
        // Like SquashFS, EROFS, CramFS and romfs are as large as their content: they are written to the start of the partition.
        bool packed = squash || options.Format is ImageFormat.Erofs or ImageFormat.Cramfs or ImageFormat.Romfs;
        string partName = $"partition {part.Number}";

        // Everything in front of the partition: the partition table, the boot loader, the boot partition.
        CopyRange(disk, 0, part.Offset, fs, progress, ct);

        SaveOptions o = options;
        bool fat = options.Format == ImageFormat.Fat;
        if (fat)
        {
            o = options.Clone();
            // FAT fills its partition and knows where the partition starts (the "hidden sectors" of its boot sector).
            if (o.Fat.SizeBytes == 0) o.Fat.SizeBytes = slot / o.Fat.SectorSize * o.Fat.SectorSize;
            else if (o.Fat.SizeBytes > slot && !canGrow)
                throw new FsException($"The requested filesystem size of {DiskText.Size(o.Fat.SizeBytes)} exceeds {partName} " +
                                      $"({DiskText.Size(slot)}), which cannot be enlarged{WhyNoGrow(c)}.");
            o.Fat.HiddenSectors = (uint)Math.Min(uint.MaxValue, part.Offset / o.Fat.SectorSize);
        }
        else if (options.Format == ImageFormat.ExFat)
        {
            o = options.Clone();
            // exFAT fills its partition and records where the partition starts (PartitionOffset).
            if (o.ExFat.SizeBytes == 0) o.ExFat.SizeBytes = slot / o.ExFat.SectorSize * o.ExFat.SectorSize;
            else if (o.ExFat.SizeBytes > slot && !canGrow)
                throw new FsException($"The requested filesystem size of {DiskText.Size(o.ExFat.SizeBytes)} exceeds {partName} " +
                                      $"({DiskText.Size(slot)}), which cannot be enlarged{WhyNoGrow(c)}.");
            o.ExFat.PartitionOffset = part.Offset / o.ExFat.SectorSize;
        }
        else if (options.Format == ImageFormat.F2fs)
        {
            o = options.Clone();
            // Like ext, F2FS fills its partition unless a size was asked for.
            if (o.F2fs.SizeBytes == 0) o.F2fs.SizeBytes = slot / 4096 * 4096;
            else if (o.F2fs.SizeBytes > slot && !canGrow)
                throw new FsException($"The requested filesystem size of {DiskText.Size(o.F2fs.SizeBytes)} exceeds {partName} " +
                                      $"({DiskText.Size(slot)}), which cannot be enlarged{WhyNoGrow(c)}.");
        }
        else if (!packed)
        {
            o = options.Clone();
            long bs = o.Ext.BlockSize;
            if (o.Ext.SizeBytes == 0) o.Ext.SizeBytes = slot / bs * bs;         // "automatic" means: fill the partition
            else if (o.Ext.SizeBytes > slot && !canGrow)
                throw new FsException($"The requested filesystem size of {DiskText.Size(o.Ext.SizeBytes)} exceeds {partName} " +
                                      $"({DiskText.Size(slot)}), which cannot be enlarged{WhyNoGrow(c)}.");
        }

        fs.Position = part.Offset;
        try
        {
            warnings.AddRange(WriteTo(Tree, fs, o, progress, ct));
        }
        catch (FsNoSpaceException) when (fat && canGrow)
        {
            o.Fat.SizeBytes = 0;
            o.Fat.ExtraFreeBytes = Math.Max(o.Fat.ExtraFreeBytes, slot / 10);
            fs.SetLength(part.Offset);
            fs.Position = part.Offset;
            warnings.AddRange(WriteTo(Tree, fs, o, progress, ct));
        }
        catch (FsNoSpaceException) when (options.Format == ImageFormat.ExFat && canGrow)
        {
            o.ExFat.SizeBytes = 0;
            o.ExFat.ExtraFreeBytes = Math.Max(o.ExFat.ExtraFreeBytes, slot / 10);
            fs.SetLength(part.Offset);
            fs.Position = part.Offset;
            warnings.AddRange(WriteTo(Tree, fs, o, progress, ct));
        }
        catch (FsNoSpaceException) when (!packed && canGrow)
        {
            // Let the writer find the size the content needs; the partition follows below.
            o.Ext.SizeBytes = 0;
            o.Ext.InodeCount = 0;
            o.Ext.ExtraFreeBytes = Math.Max(o.Ext.ExtraFreeBytes, slot / 10);
            o.F2fs.SizeBytes = 0;
            o.F2fs.ExtraFreeBytes = Math.Max(o.F2fs.ExtraFreeBytes, slot / 10);
            fs.SetLength(part.Offset);
            fs.Position = part.Offset;
            warnings.AddRange(WriteTo(Tree, fs, o, progress, ct));
        }
        catch (FsNoSpaceException)
        {
            throw new FsException($"The content does not fit into {partName} ({DiskText.Size(slot)}), which cannot be enlarged{WhyNoGrow(c)}. " +
                                  "Remove some files or save the filesystem alone.");
        }
        long fsLength = fs.Length - part.Offset;

        // Where the overlay of an OpenWrt system starts, before and after.
        long oldOverlay = Format == ImageFormat.SquashFs ? AlignUp(SquashFs!.BytesUsed, OverlayAlign) : -1;
        long newOverlay = AlignUp(fsLength, OverlayAlign);

        long newSlot = slot;
        if (fsLength > slot)
        {
            if (!canGrow)
                throw new FsException($"The filesystem takes {DiskText.Size(fsLength)}, but {partName} holds only {DiskText.Size(slot)} " +
                                      $"and cannot be enlarged{WhyNoGrow(c)}. Remove some files, choose a stronger compression " +
                                      "or save the filesystem alone.");
            // Keep as much room behind the filesystem as there was (the overlay lives there).
            long room = squash && oldOverlay >= 0 ? Math.Max(0, slot - oldOverlay) : 0;
            newSlot = AlignUp((squash ? newOverlay : fsLength) + room, Mebibyte);
            long sectors = newSlot / c.Table.SectorSize;
            if (part.Offset / c.Table.SectorSize + sectors > uint.MaxValue)
                throw new FsException($"The filesystem takes {DiskText.Size(fsLength)}; {partName} cannot be made that large in an MBR partition table.");
            Span<byte> field = stackalloc byte[4];
            Le.W32(field, 0, (uint)sectors);
            fs.Position = part.SizeFieldOffset;
            fs.Write(field);
            warnings.Add($"The filesystem no longer fits into {partName} ({DiskText.Size(slot)}): the partition was enlarged to " +
                         $"{DiskText.Size(newSlot)}. The card must hold at least {DiskText.Size(part.Offset + newSlot)}.");
        }

        // What follows the filesystem inside the partition.
        long end = Math.Max(fsLength, stored);      // the file never gets shorter: stale data on a card would show through
        if (squash)
        {
            // The content of a merged overlay is now in the filesystem: the overlay must not be applied over it again.
            bool overlayStays = oldOverlay == newOverlay && newSlot == slot && _layers is null;
            if (overlayStays)
            {
                if (stored > newOverlay) CopyRange(disk, part.Offset + newOverlay, stored - newOverlay, fs, progress, ct);
            }
            else
            {
                if (_layers is not null)
                    warnings.Add("The content of the overlay (the changes made on the device) is now part of the SquashFS, and the overlay " +
                                 "was cleared: the device creates a new, empty overlay on first boot.");
                else if (oldOverlay >= 0 && oldOverlay < stored && HoldsData(disk, part.Offset + oldOverlay, stored - oldOverlay))
                    warnings.Add("The data that followed the old filesystem in the partition (the writable overlay of the system) " +
                                 "was cleared, because the size of the filesystem changed. The device creates a new, empty overlay on first boot.");
                // Zeros where the overlay starts now make the device format it instead of trusting leftovers on the card.
                end = Math.Max(end, Math.Min(newSlot, newOverlay + OverlayAlign));
            }
            if (oldOverlay >= 0 && slot - oldOverlay >= Mebibyte && newSlot - newOverlay < Mebibyte)
                warnings.Add($"Less than 1 MiB is left in {partName} behind the filesystem. An OpenWrt system keeps its settings there; " +
                             "without that room it runs with a temporary overlay in memory.");
        }

        // An image that covered the whole partition keeps doing so after the partition has grown.
        if (newSlot != slot && stored == slot) end = newSlot;

        // Everything behind the partition: further partitions, a backup GPT.
        long after = part.Offset + slot;
        if (disk.Length > after) CopyRange(disk, after, disk.Length - after, fs, progress, ct);
        long total = Math.Max(part.Offset + end, newSlot == slot ? disk.Length : 0);
        if (fs.Length < total) fs.SetLength(total);
    }

    private static string WhyNoGrow(DiskContainer c)
    {
        PartitionInfo p = c.Partition;
        if (!p.IsLast) return " because other partitions follow it";
        if (c.Table.Scheme == PartitionScheme.Gpt) return " in a GPT disk image";
        if (p.SizeFieldOffset < 0) return " because it is a logical partition";
        return " because other data follows it in the file";
    }

    /// <summary>True when a region of the disk holds anything but zeros (only its first megabyte is examined).</summary>
    private static bool HoldsData(IBlockSource disk, long offset, long length)
    {
        byte[] buffer = new byte[1 << 16];
        long left = Math.Min(length, Mebibyte);
        while (left > 0)
        {
            int n = disk.Read(offset, buffer.AsSpan(0, (int)Math.Min(buffer.Length, left)));
            if (n <= 0) break;
            if (buffer.AsSpan(0, n).IndexOfAnyExcept((byte)0) >= 0) return true;
            offset += n;
            left -= n;
        }
        return false;
    }

    /// <summary>Copies a range of the disk to the same position of the output. Runs of zeros are skipped, which keeps the file sparse.</summary>
    private static void CopyRange(IBlockSource disk, long offset, long length, FileStream output,
        IProgress<ProgressInfo>? progress, CancellationToken ct)
    {
        byte[] buffer = new byte[1 << 20];
        long end = offset + length, total = length;
        while (offset < end)
        {
            ct.ThrowIfCancellationRequested();
            int n = disk.Read(offset, buffer.AsSpan(0, (int)Math.Min(buffer.Length, end - offset)));
            if (n <= 0) throw new FsException("The disk image is truncated: its end cannot be read.");
            if (buffer.AsSpan(0, n).IndexOfAnyExcept((byte)0) >= 0)
            {
                output.Position = offset;
                output.Write(buffer, 0, n);
            }
            offset += n;
            progress?.Report(new ProgressInfo("copy", total - (end - offset), total));
        }
        if (output.Length < end) output.SetLength(end);
    }

    /// <summary>Checks that nothing outside the rewritten partition differs from the source disk.</summary>
    private static List<string> CompareSurroundings(DiskContainer source, DiskContainer? written, CancellationToken ct)
    {
        var problems = new List<string>();
        if (written is null)
        {
            problems.Add("The written file is not a disk image with a partition table.");
            return problems;
        }
        PartitionInfo a = source.Partition, b = written.Partition;
        if (a.Offset != b.Offset) problems.Add($"Partition {a.Number} moved from offset {a.Offset} to {b.Offset}.");
        if (written.Table.Partitions.Count != source.Table.Partitions.Count)
            problems.Add("The number of partitions changed.");
        bool grown = b.Length != a.Length;

        byte[] x = new byte[1 << 20], y = new byte[1 << 20];
        void Range(long offset, long length, string what)
        {
            long end = offset + length;
            while (offset < end)
            {
                ct.ThrowIfCancellationRequested();
                int n = (int)Math.Min(x.Length, end - offset);
                source.Disk.ReadExactly(offset, x.AsSpan(0, n));
                written.Disk.ReadExactly(offset, y.AsSpan(0, n));
                // The size of an enlarged partition is the one field of the table that may change.
                if (grown && a.SizeFieldOffset >= offset && a.SizeFieldOffset + 4 <= offset + n)
                    x.AsSpan((int)(a.SizeFieldOffset - offset), 4).CopyTo(y.AsSpan((int)(a.SizeFieldOffset - offset), 4));
                if (!x.AsSpan(0, n).SequenceEqual(y.AsSpan(0, n)))
                {
                    problems.Add($"The data {what} partition {a.Number} differs from the source disk image.");
                    return;
                }
                offset += n;
            }
        }

        try
        {
            Range(0, a.Offset, "in front of");
            long after = a.Offset + a.Length;
            if (source.Disk.Length > after) Range(after, source.Disk.Length - after, "behind");
        }
        catch (FsException ex)
        {
            problems.Add("The written disk image is shorter than expected: " + ex.Message);
        }
        return problems;
    }

    /// <summary>
    /// Compresses a verified raw image into the file that replaces the target, then reads it back. A zip or 7z
    /// archive gets the image under <paramref name="imageName"/>, plus the other files of the archive the image
    /// came from (<paramref name="source"/>, read from <paramref name="sourcePath"/>).
    /// </summary>
    private static void Compress(string raw, string target, ArchiveCompression compression, SaveOptions options,
        IProgress<ProgressInfo>? progress, CancellationToken ct, string imageName, ArchiveSource? source, string? sourcePath)
    {
        TarOptions codec = options.Tar.Clone();
        codec.Compression = compression;
        byte[] buffer = new byte[1 << 20];
        byte[] expected;
        long length = new FileInfo(raw).Length;
        bool archive = compression is ArchiveCompression.Zip or ArchiveCompression.SevenZip;

        byte[] CopyRaw(Stream destination)
        {
            using var input = new FileStream(raw, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            int n;
            long done = 0;
            while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                sha.AppendData(buffer, 0, n);
                destination.Write(buffer, 0, n);
                done += n;
                if (!archive) progress?.Report(new ProgressInfo("compress", done, length));
            }
            return sha.GetHashAndReset();
        }

        if (archive)
        {
            byte[]? hash = null;
            ImageArchive? old = source is not null && source.Kind is ArchiveCompression.Zip or ArchiveCompression.SevenZip
                                && sourcePath is not null && File.Exists(sourcePath)
                ? ImageArchive.Open(sourcePath, source.Kind) : null;
            try
            {
                ArchiveEntry? replaced = old?.Find(source!.EntryName);
                ImageArchive.Write(target, compression, imageName, length, s => hash = CopyRaw(s), old, replaced, codec,
                    options.TempDirectory, progress, ct);
            }
            finally
            {
                old?.Dispose();
            }
            expected = hash!;
        }
        else
        {
            using var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 20);
            using (Stream packer = ArchiveCodec.OpenCompressor(output, codec)) expected = CopyRaw(packer);
            output.Flush(flushToDisk: true);
        }
        if (options.Verify == VerifyLevel.None) return;

        // The compressors are our own code paths too: make sure the file unpacks to exactly what went in.
        ImageArchive? written = null;
        FileStream? packedFile = null;      // closed here: some decompressors (zstd) leave their input open
        try
        {
            Stream unpacker;
            if (archive)
            {
                written = ImageArchive.Open(target, compression);
                ArchiveEntry entry = written.Find(imageName) ?? throw new FsException($"The written archive does not hold '{imageName}'.");
                unpacker = written.OpenEntry(entry);
            }
            else
            {
                packedFile = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
                unpacker = ArchiveCodec.OpenDecompressor(packedFile, compression);
            }
            using (unpacker)
            using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                long done = 0;
                int n;
                while ((n = unpacker.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    sha.AppendData(buffer, 0, n);
                    done += n;
                    progress?.Report(new ProgressInfo("verify", done, length));
                }
                if (done != length || !sha.GetHashAndReset().AsSpan().SequenceEqual(expected))
                    throw new FsException("The compressed image does not unpack to the data that was written and was discarded; the original file is untouched.");
            }
            // The carried-over files are checked against their CRCs.
            if (written is not null && written.Entries.Count > 1)
                written.ReadAll((e, data) => { }, ct);
        }
        catch (Exception ex) when (ex is InvalidDataException or ZstdSharp.ZstdException or EndOfStreamException
                                   || (ex is FsException && !ex.Message.StartsWith("The compressed image", StringComparison.Ordinal)))
        {
            throw new FsException($"The compressed image cannot be unpacked again ({ex.Message}) and was discarded; the original file is untouched.");
        }
        finally
        {
            written?.Dispose();
            packedFile?.Dispose();
        }
    }

    private static void Swap(string tmp, string path, bool keepBackup)
    {
        if (keepBackup && File.Exists(path)) File.Move(path, path + ".bak", overwrite: true);
        File.Move(tmp, path, overwrite: true);
    }

    private static void EnsureNotLocked(string path)
    {
        try
        {
            using var probe = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new FsException($"'{path}' cannot be replaced: {ex.Message}", ex);
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* nothing else to do */ }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Tree.Changed -= OnTreeChanged;
        Tree.Dispose();
    }
}

/// <summary>Compares two trees; used to verify a written image against its source.</summary>
public static class TreeComparer
{
    /// <summary>Differences that are expected for a given target format.</summary>
    public sealed class Rules
    {
        public bool IgnoreOwners, IgnoreXattrs, IgnoreSockets, IgnoreLostFound, IgnoreRootAttributes;

        /// <summary>Permissions are not stored (FAT): only the type is compared.</summary>
        public bool IgnoreModes;

        /// <summary>Only files and directories exist in the target (FAT): other objects are not looked for, hard links become copies.</summary>
        public bool FilesAndDirectoriesOnly;

        /// <summary>Times are stored in steps of this many seconds (2 in FAT) and compared rounded down to them.</summary>
        public long TimeStep = 1;

        /// <summary>Timestamps outside this range cannot be represented and are not compared.</summary>
        public long MinTime = long.MinValue, MaxTime = long.MaxValue;

        /// <summary>No times are stored (CramFS, romfs).</summary>
        public bool IgnoreTimes;

        /// <summary>Hard links become separate names that share the data (CramFS).</summary>
        public bool IgnoreHardLinks;

        /// <summary>Only whether a file is executable is stored (romfs): the permissions are compared as the kernel shows them.</summary>
        public bool ExecOnly;

        /// <summary>Bits of the owner, the group and the device numbers that are stored (CramFS: 16, 8 and 8).</summary>
        public uint UidMask = uint.MaxValue, GidMask = uint.MaxValue, DevMask = uint.MaxValue;
    }

    public static Rules RulesFor(SaveOptions o) => o.Format switch
    {
        ImageFormat.SquashFs => new Rules
        {
            IgnoreOwners = o.SquashFs.AllRoot,
            IgnoreXattrs = true,                    // only the user/trusted/security namespaces exist in SquashFS
            MinTime = 0,
            MaxTime = uint.MaxValue,
        },
        ImageFormat.Ubifs => new Rules
        {
            IgnoreOwners = o.Ubifs.AllRoot,
            IgnoreXattrs = true,                    // only the user/trusted/security namespaces exist in UBIFS
        },
        ImageFormat.Erofs => new Rules
        {
            IgnoreOwners = o.Erofs.AllRoot,
            IgnoreXattrs = true,                    // only the user/trusted/security namespaces and ACLs exist in EROFS
        },
        ImageFormat.Fat => new Rules
        {
            // Only files and directories, without owners, permissions or attributes; times in 2-second steps.
            IgnoreOwners = true,
            IgnoreModes = true,
            IgnoreXattrs = true,
            IgnoreRootAttributes = true,
            FilesAndDirectoriesOnly = true,
            TimeStep = 2,
            MinTime = FatFormat.MinTime,
            MaxTime = FatFormat.MaxTime,
        },
        ImageFormat.ExFat => new Rules
        {
            // Only files and directories, without owners, permissions or attributes; times to the second.
            IgnoreOwners = true,
            IgnoreModes = true,
            IgnoreXattrs = true,
            IgnoreRootAttributes = true,
            FilesAndDirectoriesOnly = true,
            MinTime = ExFatFormat.MinTime,
            MaxTime = ExFatFormat.MaxTime,
        },
        ImageFormat.Jffs2 => new Rules
        {
            IgnoreOwners = o.Jffs2.AllRoot,
            IgnoreXattrs = true,                    // written only on request, and only the user/security/trusted/ACL ones
            MinTime = 0,
            MaxTime = uint.MaxValue,
        },
        ImageFormat.Ext => new Rules
        {
            IgnoreOwners = o.Ext.AllRoot,
            IgnoreXattrs = true,                    // attributes that do not fit a block are dropped with a warning
            IgnoreLostFound = true,
            MinTime = o.Ext.InodeSize >= 256 ? -0x80000000L : int.MinValue,
            MaxTime = o.Ext.InodeSize >= 256 ? 0x37FFFFFFFL : int.MaxValue,
        },
        ImageFormat.Cramfs => new Rules
        {
            IgnoreOwners = o.Cramfs.AllRoot,
            IgnoreXattrs = true,
            IgnoreTimes = true,
            IgnoreHardLinks = true,
            UidMask = 0xFFFF,
            GidMask = 0xFF,
            DevMask = 0xFF,
        },
        ImageFormat.F2fs => new Rules
        {
            IgnoreOwners = o.F2fs.AllRoot,
            IgnoreXattrs = true,                    // only the user/trusted/security/lustre namespaces and ACLs exist in F2FS
        },
        ImageFormat.Romfs => new Rules
        {
            IgnoreOwners = true,
            IgnoreXattrs = true,
            IgnoreTimes = true,
            ExecOnly = true,
            DevMask = 0xFFFF,
        },
        ImageFormat.Cpio => new Rules
        {
            IgnoreOwners = o.Cpio.AllRoot,
            IgnoreXattrs = true,                    // cpio has no extended attributes
            IgnoreRootAttributes = !o.Cpio.IncludeRootEntry,
            MinTime = 0,
            MaxTime = uint.MaxValue,
        },
        _ => new Rules
        {
            IgnoreOwners = o.Tar.AllRoot,
            IgnoreXattrs = true,
            IgnoreSockets = true,
            IgnoreRootAttributes = !o.Tar.IncludeRootEntry,
        },
    };

    /// <summary>Returns a description of every difference (empty when the trees match).</summary>
    public static List<string> Compare(FsTree expected, FsTree actual, Rules rules, bool content,
        IProgress<ProgressInfo>? progress = null, CancellationToken ct = default)
    {
        var problems = new List<string>();
        long total = 0, done = 0;
        if (content) total = expected.GetStats().DataBytes;
        var compared = new HashSet<FsInode>(ReferenceEqualityComparer.Instance);
        var linkMap = new Dictionary<FsInode, FsInode>(ReferenceEqualityComparer.Instance);
        byte[] bufA = new byte[1 << 16], bufB = new byte[1 << 16];

        void Visit(FsNode a, FsNode b)
        {
            ct.ThrowIfCancellationRequested();
            if (problems.Count > 200) return;
            FsInode x = a.Inode, y = b.Inode;
            string path = a.Path;
            bool root = a.IsRoot;
            if (x.Type != y.Type)
            {
                problems.Add($"{path}: type is {y.Type}, expected {x.Type}.");
                return;
            }
            if (!(root && rules.IgnoreRootAttributes))
            {
                if (rules.ExecOnly)
                {
                    if (x.Type is FsNodeType.File or FsNodeType.Directory && ((x.Mode & 0x49) != 0) != ((y.Mode & 0x49) != 0))
                        problems.Add($"{path}: mode is {UnixMode.ToOctal(y.Mode)}, expected an executable bit as in {UnixMode.ToOctal(x.Mode)}.");
                }
                else if (!rules.IgnoreModes && x.Type != FsNodeType.Symlink && (x.Mode & 0xFFF) != (y.Mode & 0xFFF))
                    problems.Add($"{path}: mode is {UnixMode.ToOctal(y.Mode)}, expected {UnixMode.ToOctal(x.Mode)}.");
                if (!rules.IgnoreOwners && ((x.Uid & rules.UidMask) != y.Uid || (x.Gid & rules.GidMask) != y.Gid))
                    problems.Add($"{path}: owner is {y.Uid}:{y.Gid}, expected {x.Uid & rules.UidMask}:{x.Gid & rules.GidMask}.");
                if (!rules.IgnoreTimes && x.MTime - (x.MTime % rules.TimeStep + rules.TimeStep) % rules.TimeStep != y.MTime && x.MTime >= rules.MinTime && x.MTime <= rules.MaxTime)
                    problems.Add($"{path}: modification time is {y.MTime}, expected {x.MTime}.");
            }
            if (!rules.IgnoreXattrs && !XattrsEqual(x.XAttrs, y.XAttrs)) problems.Add($"{path}: extended attributes differ.");

            switch (x.Type)
            {
                case FsNodeType.Symlink:
                    if (x.LinkTarget != y.LinkTarget) problems.Add($"{path}: link target differs.");
                    break;
                case FsNodeType.CharDevice or FsNodeType.BlockDevice:
                    if ((x.DevMajor & rules.DevMask) != y.DevMajor || (x.DevMinor & rules.DevMask) != y.DevMinor)
                        problems.Add($"{path}: device is {y.DevMajor}:{y.DevMinor}, expected {x.DevMajor}:{x.DevMinor}.");
                    break;
                case FsNodeType.File:
                    if (x.Size != y.Size)
                    {
                        problems.Add($"{path}: size is {y.Size}, expected {x.Size}.");
                        break;
                    }
                    // Hard links must stay hard links of the same group.
                    if (x.LinkCount > 1 && !rules.FilesAndDirectoriesOnly && !rules.IgnoreHardLinks)
                    {
                        if (linkMap.TryGetValue(x, out FsInode? mapped))
                        {
                            if (!ReferenceEquals(mapped, y)) problems.Add($"{path}: the hard link was not preserved.");
                        }
                        else
                        {
                            linkMap[x] = y;
                        }
                    }
                    if (content && compared.Add(x) && x.Size > 0)
                    {
                        if (!SameContent(x, y, bufA, bufB, ref done, total, path, progress, ct))
                            problems.Add($"{path}: the file content differs.");
                    }
                    break;
                case FsNodeType.Directory:
                    foreach (FsNode ca in a.SortedChildren())
                    {
                        if (rules.IgnoreSockets && ca.Type == FsNodeType.Socket) continue;
                        if (rules.FilesAndDirectoriesOnly && ca.Type is not (FsNodeType.File or FsNodeType.Directory)) continue;
                        FsNode? cb = b.Find(ca.Name);
                        if (cb is null) problems.Add($"{ca.Path}: missing in the written image.");
                        else Visit(ca, cb);
                    }
                    foreach (FsNode cb in b.Children)
                    {
                        if (a.Find(cb.Name) is not null) continue;
                        if (rules.IgnoreLostFound && root && cb.Name == "lost+found" && cb.IsDirectory) continue;
                        problems.Add($"{cb.Path}: unexpected entry in the written image.");
                    }
                    break;
            }
        }

        Visit(expected.Root, actual.Root);
        return problems;
    }

    private static bool XattrsEqual(SortedDictionary<string, byte[]>? a, SortedDictionary<string, byte[]>? b)
    {
        int ca = a?.Count ?? 0, cb = b?.Count ?? 0;
        if (ca != cb) return false;
        if (ca == 0) return true;
        foreach ((string k, byte[] v) in a!)
            if (!b!.TryGetValue(k, out byte[]? w) || !v.AsSpan().SequenceEqual(w)) return false;
        return true;
    }

    private static bool SameContent(FsInode x, FsInode y, byte[] bufA, byte[] bufB, ref long done, long total, string path,
        IProgress<ProgressInfo>? progress, CancellationToken ct)
    {
        using Stream sa = x.Data!.OpenRead();
        using Stream sb = y.Data!.OpenRead();
        long left = x.Size;
        while (left > 0)
        {
            ct.ThrowIfCancellationRequested();
            int n = (int)Math.Min(bufA.Length, left);
            sa.ReadExactly(bufA, 0, n);
            sb.ReadExactly(bufB, 0, n);
            if (!bufA.AsSpan(0, n).SequenceEqual(bufB.AsSpan(0, n))) return false;
            left -= n;
            done += n;
            progress?.Report(new ProgressInfo("verify", done, total, path));
        }
        return true;
    }

    /// <summary>SHA-256 of a file's content as lower-case hex.</summary>
    public static string Hash(FsInode inode)
    {
        if (inode.Data is null) return Convert.ToHexString(SHA256.HashData(ReadOnlySpan<byte>.Empty)).ToLowerInvariant();
        using Stream s = inode.Data.OpenRead();
        return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }
}
