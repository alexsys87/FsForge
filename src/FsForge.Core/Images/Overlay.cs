using System.Buffers.Binary;
using System.Text;
using FsForge.Core.Ext;
using FsForge.Core.F2fs;

namespace FsForge.Core.Images;

/// <summary>
/// The writable overlay of an OpenWrt-like system that lies behind its SquashFS: an ext4 or F2FS filesystem
/// whose "upper" folder overlayfs lays over the SquashFS (the "lower" layer). See <see cref="ImageDocument.Overlay"/>.
/// </summary>
public sealed class OverlayInfo
{
    /// <summary><see cref="ImageFormat.Ext"/> or <see cref="ImageFormat.F2fs"/>.</summary>
    public ImageFormat Format { get; init; }

    /// <summary>Where the overlay filesystem starts, counted from the start of the SquashFS (64 KiB behind its end).</summary>
    public long Offset { get; init; }

    /// <summary>Size of the overlay filesystem in bytes.</summary>
    public long Length { get; init; }

    public ExtInfo? Ext { get; init; }
    public F2fsInfo? F2fs { get; init; }

    /// <summary>The overlay has an "upper" folder: the device has used it.</summary>
    public bool HasUpper { get; init; }

    /// <summary>Entries in the upper layer, whiteouts (deleted files) and opaque folders among them.</summary>
    public int UpperEntries { get; init; }
    public int Whiteouts { get; init; }
    public int OpaqueDirectories { get; init; }

    /// <summary>The value of the ".fs_state" link libfstools keeps in the overlay ("2" = ready); null when there is none.</summary>
    public string? FsState { get; init; }

    /// <summary>"ext4", "f2fs".</summary>
    public string FormatName => Format == ImageFormat.F2fs ? "F2FS" : Ext?.Kind.ToString().ToLowerInvariant() ?? "ext4";
}

/// <summary>
/// The layers behind a merged view: the SquashFS tree (lower), the overlay filesystem tree, and what is
/// needed to write the changes made in the merged tree back into the upper layer as overlayfs keeps them.
/// </summary>
internal sealed class OverlayLayers
{
    public const string UpperName = "upper";
    private const string Prefix = "trusted.overlay.";
    private const string OpaqueXattr = Prefix + "opaque";
    private const string RedirectXattr = Prefix + "redirect";
    private const string MetacopyXattr = Prefix + "metacopy";
    private const string WhiteoutXattr = Prefix + "whiteout";
    private const string WhiteoutsXattr = Prefix + "whiteouts";

    /// <summary>libfstools puts the overlay at the next 64 KiB boundary behind the SquashFS.</summary>
    public const long Align = 0x10000;

    private OverlayLayers(FsTree lower, FsTree data, OverlayInfo info)
    {
        Lower = lower;
        Data = data;
        Info = info;
    }

    public FsTree Lower { get; }

    /// <summary>The whole overlay filesystem as read: "upper", "work", ".fs_state" and whatever else is there.</summary>
    public FsTree Data { get; }

    public FsTree Merged { get; private set; } = null!;
    public OverlayInfo Info { get; private set; }

    // Merged inodes cloned from the lower layer, and the lower inode they show.
    private readonly Dictionary<FsInode, FsInode> _lowerOf = new(ReferenceEqualityComparer.Instance);
    // Merged folders that show a lower folder merged with (or without) an upper one: merged inode -> lower inode.
    private readonly Dictionary<FsInode, FsInode> _mergedWith = new(ReferenceEqualityComparer.Instance);
    // Merged inodes that came from the upper layer, with their overlayfs attributes (hidden in the merged view).
    private readonly Dictionary<FsInode, SortedDictionary<string, byte[]>?> _fromUpper = new(ReferenceEqualityComparer.Instance);
    // Whiteouts of the upper layer by merged path, to keep their attributes when they are written again.
    private readonly Dictionary<string, FsInode> _whiteouts = new(StringComparer.Ordinal);

    // ------------------------------------------------------------------ probe

    /// <summary>The used size of a SquashFS 4 superblock at the start of <paramref name="area"/>; -1 when there is none.</summary>
    public static long SquashBytesUsed(IBlockSource area)
    {
        if (area.Length < 96) return -1;
        Span<byte> sb = stackalloc byte[96];
        if (area.Read(0, sb) < 96) return -1;
        if (BinaryPrimitives.ReadUInt32LittleEndian(sb) != 0x73717368) return -1;          // "hsqs"
        if (BinaryPrimitives.ReadUInt16LittleEndian(sb[28..]) != 4) return -1;
        long used = (long)BinaryPrimitives.ReadUInt64LittleEndian(sb[40..]);
        return used > 0 && used <= area.Length ? used : -1;
    }

    /// <summary>
    /// Looks for an overlay filesystem behind the SquashFS at the start of <paramref name="area"/>, where
    /// libfstools looks for it; returns its offset and format, or null.
    /// </summary>
    public static (long Offset, ImageFormat Format)? Probe(IBlockSource area)
    {
        long used = SquashBytesUsed(area);
        if (used < 0) return null;
        long offset = (used + Align - 1) / Align * Align;
        if (offset + 0x1000 > area.Length) return null;
        Span<byte> head = stackalloc byte[0x440];
        if (area.Read(offset, head) < head.Length) return null;
        // The same two checks as rootdisk_volume_identify() of libfstools.
        if ((BinaryPrimitives.ReadUInt32LittleEndian(head[0x438..]) & 0xFFFF) == 0xEF53) return (offset, ImageFormat.Ext);
        if (BinaryPrimitives.ReadUInt32LittleEndian(head[0x400..]) == 0xF2F52010) return (offset, ImageFormat.F2fs);
        return null;
    }

    /// <summary>
    /// Reads the overlay behind the SquashFS of <paramref name="area"/> and builds the merged view over
    /// <paramref name="lower"/>. Returns null when there is no overlay. The merged tree owns both layers.
    /// </summary>
    public static OverlayLayers? Open(IBlockSource area, FsTree lower, List<string> warnings, IProgress<ProgressInfo>? progress, CancellationToken ct)
    {
        if (Probe(area) is not { } found) return null;
        var window = new SubBlockSource(area, found.Offset, area.Length - found.Offset, ownsInner: false);
        FsTree data;
        ExtInfo? ext = null;
        F2fsInfo? f2fs = null;
        long length;
        try
        {
            if (found.Format == ImageFormat.Ext)
            {
                ExtReader r = ExtReader.Open(window);
                data = r.ReadTree(progress, ct);
                data.AttachResource(r);
                ext = r.Info;
                length = r.Info.SizeBytes;
                warnings.AddRange(r.Warnings.Select(w => "Overlay: " + w));
            }
            else
            {
                F2fsReader r = F2fsReader.Open(window);
                data = r.ReadTree(progress, ct);
                data.AttachResource(r);
                f2fs = r.Info;
                length = r.Info.BlockCount * r.Info.BlockSize;
                warnings.AddRange(r.Warnings.Select(w => "Overlay: " + w));
            }
        }
        catch
        {
            window.Dispose();
            throw;
        }

        var layers = new OverlayLayers(lower, data, new OverlayInfo());
        string? state = data.Root.Find(".fs_state") is { Type: FsNodeType.Symlink } s ? s.Inode.LinkTarget : null;
        FsNode? upper = data.Root.Find(UpperName) is { IsDirectory: true } u ? u : null;
        (int entries, int whiteouts, int opaque) = layers.Merge(upper, warnings, ct);
        layers.Info = new OverlayInfo
        {
            Format = found.Format, Offset = found.Offset, Length = length, Ext = ext, F2fs = f2fs,
            HasUpper = upper is not null, UpperEntries = entries, Whiteouts = whiteouts, OpaqueDirectories = opaque, FsState = state,
        };
        if (state == "1")
            warnings.Add("The overlay is marked as not fully set up (.fs_state is 1): OpenWrt clears it on the next boot.");
        if (data.Root.Find(UpperName) is { IsDirectory: false })
            warnings.Add("The overlay holds an 'upper' that is not a folder: only the SquashFS is shown.");
        return layers;
    }

    // ------------------------------------------------------------------ merge

    private static bool IsWhiteout(FsNode n) =>
        n.Type == FsNodeType.CharDevice && n.Inode.DevMajor == 0 && n.Inode.DevMinor == 0
        || n.Type == FsNodeType.File && n.Inode.Size == 0 && n.Inode.XAttrs?.ContainsKey(WhiteoutXattr) == true;

    private static bool IsOpaque(FsNode n) =>
        n.Inode.XAttrs is { } x && x.TryGetValue(OpaqueXattr, out byte[]? v) && v.Length > 0 && v[0] == (byte)'y';

    /// <summary>Splits off the overlayfs attributes, which the device never shows.</summary>
    private static (SortedDictionary<string, byte[]>? Visible, SortedDictionary<string, byte[]>? Private) SplitXattrs(SortedDictionary<string, byte[]>? all)
    {
        if (all is null || !all.Keys.Any(k => k.StartsWith(Prefix, StringComparison.Ordinal))) return (all, null);
        var visible = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        var hidden = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach ((string k, byte[] v) in all) (k.StartsWith(Prefix, StringComparison.Ordinal) ? hidden : visible)[k] = v;
        return (visible.Count > 0 ? visible : null, hidden);
    }

    private (int Entries, int Whiteouts, int Opaque) Merge(FsNode? upper, List<string> warnings, CancellationToken ct)
    {
        var merged = new FsTree();
        Merged = merged;
        int entries = 0, whiteouts = 0, opaque = 0;
        bool redirects = false, metacopy = false;
        var lowerMap = new Dictionary<FsInode, FsInode>(ReferenceEqualityComparer.Instance);
        var upperMap = new Dictionary<FsInode, FsInode>(ReferenceEqualityComparer.Instance);

        FsInode FromLower(FsInode l)
        {
            if (lowerMap.TryGetValue(l, out FsInode? m)) return m;
            m = l.Clone();
            lowerMap.Add(l, m);
            _lowerOf.Add(m, l);
            return m;
        }

        FsInode FromUpper(FsInode u)
        {
            if (upperMap.TryGetValue(u, out FsInode? m)) return m;
            m = u.Clone();
            (m.XAttrs, SortedDictionary<string, byte[]>? hidden) = SplitXattrs(u.XAttrs);
            upperMap.Add(u, m);
            _fromUpper.Add(m, hidden);
            return m;
        }

        static void CopyAttributes(FsInode from, FsInode to)
        {
            (to.Mode, to.Uid, to.Gid, to.MTime, to.XAttrs) = (from.Mode, from.Uid, from.Gid, from.MTime,
                from.XAttrs is null ? null : new SortedDictionary<string, byte[]>(from.XAttrs, StringComparer.Ordinal));
        }

        // The lower folder an upper folder with a redirect shows (overlayfs with redirect_dir=on).
        FsNode? Redirected(FsNode u, FsNode? lowerParent)
        {
            if (u.Inode.XAttrs?.TryGetValue(RedirectXattr, out byte[]? r) != true || r!.Length == 0) return null;
            redirects = true;
            string target = Encoding.UTF8.GetString(r);
            FsNode? l = target.StartsWith('/') ? Lower.Resolve(target) : lowerParent?.Find(target);
            return l is { IsDirectory: true } ? l : null;
        }

        void Dir(FsNode m, FsNode? l, FsNode? u, string path)
        {
            ct.ThrowIfCancellationRequested();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (u is not null)
            {
                foreach (FsNode uc in u.SortedChildren())
                {
                    seen.Add(uc.Name);
                    string childPath = path + "/" + uc.Name;
                    if (IsWhiteout(uc))
                    {
                        whiteouts++;
                        _whiteouts[childPath] = uc.Inode;
                        continue;
                    }
                    entries++;
                    FsNode? lc = l?.Find(uc.Name);
                    if (uc.IsDirectory)
                    {
                        FsNode? lowerDir = null;
                        if (IsOpaque(uc)) opaque++;
                        else lowerDir = Redirected(uc, l) ?? (lc is { IsDirectory: true } ? lc : null);
                        FsNode md = merged.Add(m, uc.Name, FromUpper(uc.Inode));
                        if (lowerDir is not null) _mergedWith[md.Inode] = lowerDir.Inode;
                        Dir(md, lowerDir, uc, childPath);
                    }
                    else
                    {
                        FsInode mi = FromUpper(uc.Inode);
                        if (uc.Inode.XAttrs?.ContainsKey(MetacopyXattr) == true && uc.Type == FsNodeType.File)
                        {
                            // Only the attributes were copied up; the data is still that of the lower file.
                            metacopy = true;
                            FsNode? origin = uc.Inode.XAttrs.TryGetValue(RedirectXattr, out byte[]? r) && r.Length > 0
                                ? Lower.Resolve(Encoding.UTF8.GetString(r)) : lc;
                            if (origin is { Type: FsNodeType.File }) mi.Data = origin.Inode.Data;
                        }
                        merged.Add(m, uc.Name, mi);
                    }
                }
            }
            if (l is null) return;
            foreach (FsNode lc in l.SortedChildren())
            {
                if (seen.Contains(lc.Name)) continue;
                FsNode mc = merged.Add(m, lc.Name, FromLower(lc.Inode));
                if (lc.IsDirectory)
                {
                    _mergedWith[mc.Inode] = lc.Inode;
                    Dir(mc, lc, null, path + "/" + lc.Name);
                }
            }
        }

        using (merged.SuspendNotifications())
        {
            // The root of the merged view has the attributes of the upper folder, as overlayfs shows them.
            FsInode root = merged.Root.Inode;
            CopyAttributes(upper?.Inode ?? Lower.Root.Inode, root);
            if (upper is not null)
            {
                (root.XAttrs, SortedDictionary<string, byte[]>? hidden) = SplitXattrs(root.XAttrs);
                _fromUpper.Add(root, hidden);
            }
            else _lowerOf.Add(root, Lower.Root.Inode);
            _mergedWith[root] = Lower.Root.Inode;
            Dir(merged.Root, Lower.Root, upper, "");
        }
        merged.AttachResource(Lower);
        merged.AttachResource(Data);

        if (redirects)
            warnings.Add("The overlay has renamed folders (overlayfs redirect_dir). They are shown as the device sees them; " +
                         "saving writes them into the overlay in full, without redirects.");
        if (metacopy)
            warnings.Add("The overlay has files with copied-up attributes only (overlayfs metacopy). They are shown with the data of the SquashFS; " +
                         "saving writes their data into the overlay.");
        return (entries, whiteouts, opaque);
    }

    // ------------------------------------------------------------------ split

    private static bool SameAttributes(FsInode a, FsInode b) =>
        a.Type == b.Type && a.Mode == b.Mode && a.Uid == b.Uid && a.Gid == b.Gid && a.MTime == b.MTime
        && a.LinkTarget == b.LinkTarget && a.DevMajor == b.DevMajor && a.DevMinor == b.DevMinor
        && SameXattrs(a.XAttrs, b.XAttrs);

    private static bool SameXattrs(SortedDictionary<string, byte[]>? a, SortedDictionary<string, byte[]>? b)
    {
        if ((a?.Count ?? 0) != (b?.Count ?? 0)) return false;
        if (a is null || b is null) return true;
        foreach ((string k, byte[] v) in a)
            if (!b.TryGetValue(k, out byte[]? w) || !v.AsSpan().SequenceEqual(w)) return false;
        return true;
    }

    /// <summary>The merged inode still shows the lower inode as it was: not changed, not replaced.</summary>
    private bool Unchanged(FsInode m, FsNode? lower) =>
        lower is not null && !_fromUpper.ContainsKey(m) && _lowerOf.TryGetValue(m, out FsInode? l) && ReferenceEquals(l, lower.Inode)
        && SameAttributes(m, l) && ReferenceEquals(m.Data, l.Data);

    /// <summary>
    /// The overlay filesystem with the upper layer made from the current merged tree: what differs from the
    /// SquashFS goes into "upper", deleted entries become whiteouts (character devices 0:0), folders that
    /// replace a SquashFS folder are opaque. Everything else of the overlay ("work", ".fs_state") is kept.
    /// Returns the tree and the number of entries in the upper layer.
    /// </summary>
    public (FsTree Tree, int Entries) BuildData(CancellationToken ct)
    {
        var tree = new FsTree();
        var copied = new Dictionary<FsInode, FsInode>(ReferenceEqualityComparer.Instance);
        FsInode root = tree.Root.Inode;
        FsInode dataRoot = Data.Root.Inode;
        (root.Mode, root.Uid, root.Gid, root.MTime, root.XAttrs) = (dataRoot.Mode, dataRoot.Uid, dataRoot.Gid, dataRoot.MTime, dataRoot.XAttrs);

        void CopyTree(FsNode src, FsNode parent)
        {
            if (!copied.TryGetValue(src.Inode, out FsInode? inode)) copied.Add(src.Inode, inode = src.Inode.Clone());
            FsNode n = tree.Add(parent, src.Name, inode);
            if (src.IsDirectory) foreach (FsNode c in src.SortedChildren()) CopyTree(c, n);
        }

        foreach (FsNode c in Data.Root.SortedChildren())
            if (c.Name != UpperName || !c.IsDirectory) CopyTree(c, tree.Root);
        if (tree.Root.Find(UpperName) is not null) return (tree, 0);       // an 'upper' that is no folder: left alone

        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var upperInodes = new Dictionary<FsInode, FsInode>(ReferenceEqualityComparer.Instance);
        int entries = 0;

        FsInode ToUpper(FsInode m, bool opaque)
        {
            if (m.Type != FsNodeType.Directory && upperInodes.TryGetValue(m, out FsInode? linked)) return linked;
            FsInode u = m.Clone();
            // overlayfs attributes the entry had are kept, except those that describe how it relates to the lower layer.
            if (_fromUpper.TryGetValue(m, out SortedDictionary<string, byte[]>? hidden) && hidden is not null)
                foreach ((string k, byte[] v) in hidden)
                    if (k is not (OpaqueXattr or RedirectXattr or MetacopyXattr or WhiteoutXattr or WhiteoutsXattr))
                        (u.XAttrs ??= new(StringComparer.Ordinal))[k] = v;
            if (opaque) (u.XAttrs ??= new(StringComparer.Ordinal))[OpaqueXattr] = "y"u8.ToArray();
            if (m.Type != FsNodeType.Directory) upperInodes[m] = u;
            return u;
        }

        // Writes what the merged folder m needs into the upper folder u; returns true when anything was written.
        bool Emit(FsNode m, FsNode? lowerDir, FsNode u, string path)
        {
            ct.ThrowIfCancellationRequested();
            bool any = false;
            foreach (FsNode c in m.SortedChildren())
            {
                FsNode? l = lowerDir?.Find(c.Name);
                string childPath = path + "/" + c.Name;
                if (c.IsDirectory)
                {
                    FsNode? ld = l is { IsDirectory: true } ? l : null;
                    // A folder that does not show this lower folder (new, moved here, opaque before) hides it entirely.
                    bool opaque = ld is not null && !(_mergedWith.TryGetValue(c.Inode, out FsInode? with) && ReferenceEquals(with, ld.Inode));
                    FsNode ud = tree.Add(u, c.Name, ToUpper(c.Inode, opaque));
                    bool inside = Emit(c, opaque ? null : ld, ud, childPath);
                    bool needed = inside || ld is null || opaque || _fromUpper.ContainsKey(c.Inode) || !Unchanged(c.Inode, ld);
                    if (needed) { any = true; entries++; }
                    else tree.Remove(ud);
                }
                else if (!Unchanged(c.Inode, l))
                {
                    tree.Add(u, c.Name, ToUpper(c.Inode, false));
                    any = true;
                    entries++;
                }
            }
            if (lowerDir is not null)
                foreach (FsNode lc in lowerDir.SortedChildren())
                {
                    if (m.Find(lc.Name) is not null) continue;
                    FsInode w = _whiteouts.TryGetValue(path + "/" + lc.Name, out FsInode? old) && old.Type == FsNodeType.CharDevice
                        ? old.Clone()
                        : new FsInode { Type = FsNodeType.CharDevice, Mode = 0, MTime = now };
                    w.XAttrs = null;
                    tree.Add(u, lc.Name, w);
                    any = true;
                    entries++;
                }
            return any;
        }

        using (tree.SuspendNotifications())
        {
            FsNode upper = tree.Add(tree.Root, UpperName, ToUpper(Merged.Root.Inode, false));
            bool any = Emit(Merged.Root, Lower.Root, upper, "");
            // No upper folder before and nothing to put there: the overlay stays as it was.
            if (!any && !Info.HasUpper && Unchanged(Merged.Root.Inode, Lower.Root)) tree.Remove(upper);
        }
        return (tree, entries);
    }
}
