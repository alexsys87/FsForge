using System.Buffers.Binary;
using System.Text;
using FsForge.Core;
using FsForge.Core.Ext;
using FsForge.Core.F2fs;
using FsForge.Core.Images;

namespace FsForge.Cli;

/// <summary>
/// Tests of a SquashFS with the overlay of an OpenWrt system behind it (ext4 64 KiB behind the end of the
/// SquashFS, its "upper" folder laid over the SquashFS by overlayfs): the merged view, changes written back
/// into the upper layer, and the overlay merged into a new SquashFS.
/// </summary>
internal static partial class SelfTest
{
    private static void OverlayTests()
    {
        Test("overlay: merged view of SquashFS + ext4 in a disk partition", OverlayDisk);
        Test("overlay: changes are written into the upper layer, the SquashFS stays", OverlaySaveUpper);
        Test("overlay: merged into a new SquashFS, the overlay is cleared", OverlayMerge);
        Test("overlay: a file holding the partition alone", OverlayPartitionFile);
        Test("overlay: F2FS overlay", OverlayF2fs);
    }

    private const long OverlaySize = 8 * MiB;

    private static FsTree OverlayLower()
    {
        var t = new FsTree(0x1ED, 1700000000);
        FsNode etc = t.CreateDirectory(t.Root, "etc", 0x1ED, 0, 0, 1700000000);
        FsNode config = t.CreateDirectory(etc, "config", 0x1ED, 0, 0, 1700000000);
        t.CreateFile(config, "network", new MemoryFileData("config interface 'lan'\n"u8.ToArray()), 0x1A4, 0, 0, 1700000000);
        t.CreateFile(config, "system", new MemoryFileData("config system\n"u8.ToArray()), 0x1A4, 0, 0, 1700000000);
        t.CreateFile(etc, "passwd", new MemoryFileData("root:x:0:0:root:/root:/bin/ash\n"u8.ToArray()), 0x1A4, 0, 0, 1700000000);
        FsNode bin = t.CreateDirectory(t.Root, "bin", 0x1ED, 0, 0, 1700000000);
        FsNode busybox = t.CreateFile(bin, "busybox", new MemoryFileData(Bytes(new Random(3), 50000)), 0x1ED, 0, 0, 1700000000);
        t.CreateHardLink(bin, "ash", busybox);
        FsNode lib = t.EnsureDirectory("/usr/lib", 0x1ED, 0, 0, 1700000000);
        t.CreateFile(lib, "a.so", new MemoryFileData(Bytes(new Random(4), 3000)), 0x1ED, 0, 0, 1700000000);
        t.CreateFile(lib, "b.so", new MemoryFileData(Bytes(new Random(5), 3000)), 0x1ED, 0, 0, 1700000000);
        FsNode www = t.CreateDirectory(t.Root, "www", 0x1ED, 0, 0, 1700000000);
        t.CreateFile(www, "index.html", new MemoryFileData("<html>lower</html>"u8.ToArray()), 0x1A4, 0, 0, 1700000000);
        t.CreateDirectory(www, "luci-static", 0x1ED, 0, 0, 1700000000);
        t.CreateDirectory(t.Root, "root", 0x1C0, 0, 0, 1700000000);
        return t;
    }

    /// <summary>The overlay as a device leaves it: changed and new files, a deleted file, a replaced folder.</summary>
    private static FsTree OverlayData()
    {
        var t = new FsTree(0x1ED, 1700001000);
        FsNode upper = t.CreateDirectory(t.Root, "upper", 0x1ED, 0, 0, 1700001000);
        t.CreateDirectory(t.Root, "work", 0x1ED, 0, 0, 1700001000);
        t.CreateSymlink(t.Root, ".fs_state", "2", 0, 0, 1700001000);
        FsNode config = t.EnsureDirectory("/upper/etc/config", 0x1ED, 0, 0, 1700001000);
        t.CreateFile(config, "network", new MemoryFileData("config interface 'wan'\n"u8.ToArray()), 0x1A4, 0, 0, 1700001100);
        t.CreateFile(config, "wireless", new MemoryFileData("config wifi-device 'radio0'\n"u8.ToArray()), 0x180, 0, 0, 1700001200);
        // /usr/lib/a.so was deleted on the device.
        FsNode lib = t.EnsureDirectory("/upper/usr/lib", 0x1ED, 0, 0, 1700001000);
        t.CreateSpecial(lib, "a.so", FsNodeType.CharDevice, 0, 0, 0, 0, 0, 1700001300);
        // /www was deleted and made again: opaque, the SquashFS content of it is hidden.
        FsNode www = t.CreateDirectory(upper, "www", 0x1ED, 0, 0, 1700001400);
        t.SetXAttr(www, "trusted.overlay.opaque", "y"u8.ToArray());
        t.CreateFile(www, "new.html", new MemoryFileData("<html>upper</html>"u8.ToArray()), 0x1A4, 0, 0, 1700001400);
        return t;
    }

    private static byte[] Ext4Of(FsTree tree)
    {
        var ms = new MemoryStream();
        ImageDocument.WriteTo(tree, ms, new SaveOptions
        {
            Format = ImageFormat.Ext,
            Ext = new ExtOptions { SizeBytes = OverlaySize, Label = "rootfs_data", Timestamp = 1700001000 },
        });
        return ms.ToArray();
    }

    private static byte[] F2fsOf(FsTree tree, long size)
    {
        var ms = new MemoryStream();
        ImageDocument.WriteTo(tree, ms, new SaveOptions
        {
            Format = ImageFormat.F2fs,
            F2fs = new F2fsOptions { SizeBytes = size, VolumeName = "rootfs_data" },
        });
        return ms.ToArray();
    }

    /// <summary>The partition: SquashFS, the overlay at the next 64 KiB boundary, and some free room behind it.</summary>
    private static (byte[] Partition, long OverlayAt) OverlayPartition(long f2fsSize = 0)
    {
        using FsTree lower = OverlayLower();
        using FsTree data = OverlayData();
        byte[] sq = SquashImage(lower);
        long at = Align(sq.Length, Kib64);
        byte[] fs = f2fsSize > 0 ? F2fsOf(data, f2fsSize) : Ext4Of(data);
        byte[] part = new byte[at + fs.Length + MiB];
        sq.CopyTo(part, 0);
        fs.CopyTo(part, at);
        return (part, at);
    }

    private static string ReadText(FsTree tree, string path) => Encoding.ASCII.GetString(ContentOf(tree.Resolve(path) ?? throw new TestFailure($"{path} is missing")));

    /// <summary>What the device shows over the overlay of <see cref="OverlayData"/>.</summary>
    private static void CheckMerged(FsTree t, string what)
    {
        Check(ReadText(t, "/etc/config/network") == "config interface 'wan'\n", what + ": the changed file shows the SquashFS version");
        Check(ReadText(t, "/etc/config/system") == "config system\n", what + ": a file of the SquashFS is missing");
        Check(t.Resolve("/etc/config/wireless") is { Inode.Mode: 0x180 }, what + ": the new file is missing");
        Check(t.Resolve("/usr/lib/a.so") is null, what + ": the deleted file is still shown");
        Check(t.Resolve("/usr/lib/b.so") is { Type: FsNodeType.File }, what + ": the file next to the deleted one is missing");
        Check(t.Resolve("/www")!.Children.Select(c => c.Name).SequenceEqual(new[] { "new.html" }), what + ": the opaque folder shows the SquashFS content");
        Check(t.Resolve("/www")!.Inode.XAttrs is null, what + ": overlayfs attributes are shown");
        Check(ReferenceEquals(t.Resolve("/bin/ash")!.Inode, t.Resolve("/bin/busybox")!.Inode), what + ": the hard link of the SquashFS is lost");
    }

    private static FsTree ReadOverlay(byte[] disk, long at)
    {
        var src = new MemoryBlockSource(disk.AsSpan((int)at, (int)OverlaySize).ToArray());
        ExtReader r = ExtReader.Open(src);
        FsTree t = r.ReadTree();
        t.AttachResource(r);
        return t;
    }

    private static string OverlayDiskFile(string name, out byte[] disk, out long partOffset, out long overlayAt)
    {
        (byte[] part, overlayAt) = OverlayPartition();
        partOffset = 5 * MiB;
        disk = MbrDisk(partOffset + part.Length,
            new Part(0x0C, MiB, 4 * MiB, FakeFat(1, (int)(4 * MiB), "BOOT"), Boot: true),
            new Part(0x83, partOffset, part.Length, part));
        string path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, disk);
        return path;
    }

    private static void OverlayDisk()
    {
        string path = OverlayDiskFile("overlay-disk.img", out _, out _, out long at);
        using (ImageDocument doc = ImageDocument.Open(path, _dir))
        {
            Check(doc.Overlay is { Format: ImageFormat.Ext, HasUpper: true, Whiteouts: 1, OpaqueDirectories: 1, FsState: "2" } o && o.Offset == at && o.Length == OverlaySize,
                "the overlay was not found: " + doc.Overlay?.Offset);
            Check(doc.Warnings.Count == 0, "unexpected warning: " + doc.Warnings.FirstOrDefault());
            CheckMerged(doc.Tree, "merged view");
            Check(doc.Parts.Select(p => p.Key).SequenceEqual(new[] { "1", "2", "2+overlay" }), "parts: " + string.Join(", ", doc.Parts));
            Check(doc.Parts.Single(p => p.IsCurrent).Overlay, "the merged view is not the current part");

            // The SquashFS alone, as it was flashed.
            using ImageDocument plain = doc.OpenPart(doc.Parts.Single(p => p.Key == "2"), _dir);
            Check(plain.Overlay is null && plain.Tree.Resolve("/usr/lib/a.so") is not null && ReadText(plain.Tree, "/etc/config/network") == "config interface 'lan'\n",
                "the SquashFS alone shows the overlay");
            Check(plain.Parts.Single(p => p.IsCurrent).Key == "2", "the plain SquashFS is not the current part");
            using ImageDocument back = plain.OpenPart(plain.Parts.Single(p => p.Overlay), _dir);
            CheckMerged(back.Tree, "merged view opened again");
        }
        using (ImageDocument plain = ImageDocument.Open(path, _dir, overlay: false))
            Check(plain.Overlay is null && plain.Tree.Resolve("/www/index.html") is not null, "overlay: false still merges");
    }

    private static void OverlaySaveUpper()
    {
        string path = OverlayDiskFile("overlay-save.img", out byte[] disk, out long p2, out long at);
        ImageDocument doc = ImageDocument.Open(path, _dir);
        try
        {
            FsTree t = doc.Tree;
            t.Remove(t.Resolve("/bin/ash")!);                                       // lower file deleted: whiteout
            t.ChangeMode(new[] { t.Resolve("/etc/passwd")! }, 0, 0x24);             // lower file changed: copied up
            t.Remove(t.Resolve("/etc/config/wireless")!);                           // upper-only file deleted: just gone
            t.CreateFile(t.Resolve("/root")!, ".profile", new MemoryFileData("export PS1\n"u8.ToArray()), 0x1A4, 0, 0, 1700002000);
            t.Move(t.Resolve("/usr/lib/b.so")!, t.Resolve("/usr")!);                // moved: whiteout + new entry
            t.Remove(t.Resolve("/www")!);                                           // replaced folder deleted: whiteout of the lower one
            string expected = Program.DumpToString(t);

            SaveOptions o = DiskSave(doc);
            Check(doc.WritesOverlay(o), "the save options do not write the overlay");
            doc = doc.Save(path, o).Document;
            Check(doc.Overlay is { HasUpper: true }, "the saved file was not opened with its overlay");
            Same(expected, Program.DumpToString(doc.Tree), "merged tree after saving into the overlay");

            byte[] after = File.ReadAllBytes(path);
            SameBytes(disk.AsSpan(0, (int)(p2 + at)), after.AsSpan(0, (int)(p2 + at)), "disk and SquashFS in front of the overlay");
            SameBytes(disk.AsSpan((int)(p2 + at + OverlaySize)), after.AsSpan((int)(p2 + at + OverlaySize)), "room behind the overlay");

            using FsTree data = ReadOverlay(after, p2 + at);
            static bool Whiteout(FsNode? n) => n is { Type: FsNodeType.CharDevice, Inode.DevMajor: 0, Inode.DevMinor: 0 };
            Check(Whiteout(data.Resolve("/upper/bin/ash")) && data.Resolve("/upper/bin/busybox") is null, "no whiteout for the deleted hard link");
            Check(data.Resolve("/upper/etc/passwd") is { Inode.Mode: 0x180 } && data.Resolve("/upper/etc/config/system") is null, "copy-up of the changed file");
            Check(data.Resolve("/upper/etc/config/wireless") is null, "the deleted upper file is still there");
            Check(Whiteout(data.Resolve("/upper/usr/lib/b.so")) && data.Resolve("/upper/usr/b.so") is { Type: FsNodeType.File }, "move of a lower file");
            Check(Whiteout(data.Resolve("/upper/usr/lib/a.so")), "the old whiteout is lost");
            Check(Whiteout(data.Resolve("/upper/www")), "no whiteout for the deleted folder");
            Check(data.Resolve("/upper/lib") is null && data.Resolve("/upper/bin/busybox") is null, "unchanged lower entries were copied up");
            Check(data.Resolve("/work") is { IsDirectory: true } && data.Resolve("/.fs_state") is { Inode.LinkTarget: "2" }, "the rest of the overlay is lost");

            // A folder made anew where the SquashFS has one is opaque.
            doc.Tree.Remove(doc.Tree.Resolve("/etc/config")!);
            FsNode cfg = doc.Tree.CreateDirectory(doc.Tree.Resolve("/etc")!, "config", 0x1ED, 0, 0, 1700003000);
            doc.Tree.CreateFile(cfg, "only", new MemoryFileData("x"u8.ToArray()), 0x1A4, 0, 0, 1700003000);
            expected = Program.DumpToString(doc.Tree);
            doc = doc.Save(path, DiskSave(doc)).Document;
            Same(expected, Program.DumpToString(doc.Tree), "merged tree with an opaque folder");
            using FsTree data2 = ReadOverlay(File.ReadAllBytes(path), p2 + at);
            Check(data2.Resolve("/upper/etc/config") is { } oc && oc.Inode.XAttrs?.ContainsKey("trusted.overlay.opaque") == true
                  && oc.Children.Select(c => c.Name).SequenceEqual(new[] { "only" }), "the new folder is not opaque");

            // Too much for the overlay.
            doc.Tree.CreateFile(doc.Tree.Root, "big", new MemoryFileData(Bytes(new Random(9), (int)(OverlaySize + MiB))), 0x1A4, 0, 0, 1700003000);
            ExpectFs(() => doc.Save(path, DiskSave(doc)));
        }
        finally
        {
            doc.Dispose();
        }
    }

    private static void OverlayMerge()
    {
        string path = OverlayDiskFile("overlay-merge.img", out byte[] disk, out long p2, out long at);
        ImageDocument doc = ImageDocument.Open(path, _dir);
        try
        {
            string expected = Program.DumpToString(doc.Tree);
            SaveOptions o = DiskSave(doc);
            o.MergeOverlay = true;
            Check(!doc.WritesOverlay(o) && doc.WritesContainer(o), "merging must write the disk image with a new SquashFS");
            ImageDocument.SaveResult r = doc.Save(path, o);
            doc = r.Document;
            Check(doc.Overlay is null, "the overlay is still there after merging it");
            Check(r.Warnings.Any(w => w.Contains("now part of the SquashFS")), "merging the overlay was not reported");
            Same(expected, Program.DumpToString(doc.Tree), "SquashFS with the merged overlay");
            Check(doc.Tree.Resolve("/www/index.html") is null && doc.Tree.Resolve("/usr/lib/a.so") is null, "whiteouts or opaque folders were not applied");
            byte[] after = File.ReadAllBytes(path);
            long used = (long)BinaryPrimitives.ReadUInt64LittleEndian(after.AsSpan((int)p2 + 40));
            Check(AllZero(after.AsSpan((int)(p2 + Align(used, 4096)), (int)Kib64)), "the overlay was not cleared");
            Check(!doc.Parts.Any(p => p.Overlay), "an overlay part is offered after merging");
        }
        finally
        {
            doc.Dispose();
        }

        // Another format takes the merged content as well.
        string ext = OverlayDiskFile("overlay-merge-ext.img", out _, out _, out _);
        using ImageDocument d2 = ImageDocument.Open(ext, _dir);
        string merged = Program.DumpToString(d2.Tree);
        SaveOptions e = d2.CreateSaveOptions(ImageFormat.Ext, new SaveOptions { Verify = VerifyLevel.Content, TempDirectory = _dir, KeepContainer = false });
        e.Ext = new ExtOptions { Timestamp = 1700000000 };
        Check(!d2.WritesOverlay(e), "a filesystem of its own must not write the overlay");
        using ImageDocument alone = d2.Save(Path.Combine(_dir, "overlay-merged.ext4"), e).Document;
        CheckMerged(alone.Tree, "merged view saved as ext4");
    }

    private static void OverlayPartitionFile()
    {
        (byte[] part, long at) = OverlayPartition();
        string path = Path.Combine(_dir, "rootfs-partition.bin");
        File.WriteAllBytes(path, part);
        ImageDocument doc = ImageDocument.Open(path, _dir);
        try
        {
            Check(doc.Container is null && doc.Overlay is { Offset: var off } && off == at, "the overlay of a partition file was not found");
            CheckMerged(doc.Tree, "partition file");
            Check(doc.Parts.Select(p => p.Key).SequenceEqual(new[] { "0", "0+overlay" }), "parts: " + string.Join(", ", doc.Parts));

            doc.Tree.CreateFile(doc.Tree.Resolve("/etc")!, "banner", new MemoryFileData("hello\n"u8.ToArray()), 0x1A4, 0, 0, 1700004000);
            string expected = Program.DumpToString(doc.Tree);
            doc = doc.Save(path, DiskSave(doc)).Document;
            Same(expected, Program.DumpToString(doc.Tree), "partition file saved into the overlay");
            byte[] after = File.ReadAllBytes(path);
            Check(after.Length == part.Length, "the partition file changed its size");
            SameBytes(part.AsSpan(0, (int)at), after.AsSpan(0, (int)at), "SquashFS of the partition file");

            SaveOptions o = DiskSave(doc);
            o.MergeOverlay = true;
            doc = doc.Save(path, o).Document;
            Check(doc.Overlay is null && new FileInfo(path).Length == part.Length, "merging the overlay of a partition file");
            Same(expected, Program.DumpToString(doc.Tree), "partition file with the overlay merged");
        }
        finally
        {
            doc.Dispose();
        }
    }

    private static void OverlayF2fs()
    {
        const long size = 64 * MiB;
        (byte[] part, long at) = OverlayPartition(size);
        string path = Path.Combine(_dir, "rootfs-f2fs.bin");
        File.WriteAllBytes(path, part);
        ImageDocument doc = ImageDocument.Open(path, _dir);
        try
        {
            Check(doc.Overlay is { Format: ImageFormat.F2fs, Length: size, Whiteouts: 1 }, "the F2FS overlay was not found");
            CheckMerged(doc.Tree, "F2FS overlay");
            doc.Tree.Remove(doc.Tree.Resolve("/etc/config/system")!);
            doc.Tree.CreateFile(doc.Tree.Resolve("/root")!, "notes", new MemoryFileData("f2fs\n"u8.ToArray()), 0x1A4, 0, 0, 1700005000);
            string expected = Program.DumpToString(doc.Tree);
            doc = doc.Save(path, DiskSave(doc)).Document;
            Check(doc.Overlay is { Format: ImageFormat.F2fs }, "the saved F2FS overlay is not found");
            Same(expected, Program.DumpToString(doc.Tree), "merged tree after saving into the F2FS overlay");
            byte[] after = File.ReadAllBytes(path);
            SameBytes(part.AsSpan(0, (int)at), after.AsSpan(0, (int)at), "SquashFS in front of the F2FS overlay");
            using var src = new MemoryBlockSource(after.AsSpan((int)at, (int)size).ToArray());
            using F2fsReader r = F2fsReader.Open(src, ownsSource: false);
            using FsTree data = r.ReadTree();
            Check(data.Resolve("/upper/etc/config/system") is { Type: FsNodeType.CharDevice, Inode.DevMajor: 0 }, "no whiteout in the F2FS overlay");
        }
        finally
        {
            doc.Dispose();
        }
    }
}
