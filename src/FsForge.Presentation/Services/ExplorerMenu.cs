namespace FsForge.Presentation.Services;

/// <summary>
/// The "Open with FsForge" item of the Windows Explorer context menu. The application implements it with
/// per-user registry keys (no administrator rights needed); tests use a fake.
/// </summary>
public interface IExplorerMenu
{
    /// <summary>Extensions the item is registered for now (".img", ".sqfs"...); empty when it is off.</summary>
    IReadOnlyList<string> Registered();

    /// <summary>Adds the item (and FsForge to the "Open with" list) for exactly these extensions.</summary>
    void Register(IReadOnlyList<string> extensions);

    /// <summary>Removes everything <see cref="Register"/> wrote.</summary>
    void Unregister();
}

/// <summary>The list of extensions of the Explorer menu item: defaults, parsing and formatting.</summary>
public static class ExplorerMenuExtensions
{
    /// <summary>
    /// Files FsForge opens by their last extension. Explorer looks only at the last one, so ".tar.gz" and
    /// ".img.xz" are covered by ".gz" and ".xz". Archives as general as zip and 7z are left out: they can be added.
    /// </summary>
    public static readonly IReadOnlyList<string> Defaults = new[]
    {
        ".img", ".bin", ".squashfs", ".sqfs", ".sfs", ".erofs", ".f2fs", ".cramfs", ".romfs",
        ".ext2", ".ext3", ".ext4", ".ubi", ".ubifs", ".jffs2", ".vfat", ".fat", ".exfat", ".wic",
        ".tar", ".tgz", ".txz", ".tbz2", ".cpio", ".cpgz", ".gz", ".xz", ".zst", ".bz2", ".lz4",
        ".itb", ".fit", ".ub", ".trx", ".chk",
    };

    public static string DefaultText => Format(Defaults);

    /// <summary>"img, sqfs, ext4" — the form shown in the settings.</summary>
    public static string Format(IEnumerable<string> extensions) => string.Join(", ", extensions.Select(e => e.TrimStart('.')));

    /// <summary>
    /// Reads a list typed by the user: separated by commas, semicolons or spaces, with or without the dot or "*.".
    /// Gives lower-case extensions with a dot, without repeats, in the order typed; null with an error otherwise.
    /// </summary>
    public static IReadOnlyList<string>? Parse(string? text, out string? error)
    {
        var result = new List<string>();
        foreach (string raw in (text ?? "").Split(new[] { ',', ';', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string name = raw.StartsWith("*.", StringComparison.Ordinal) ? raw[2..] : raw.TrimStart('.');
            if (name.Length == 0 || name.Length > 32 || !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
            {
                error = L.F("«{0}» не похоже на расширение файла: нужны латинские буквы и цифры, например img или sqfs.", raw);
                return null;
            }
            string ext = "." + name.ToLowerInvariant();
            if (!result.Contains(ext)) result.Add(ext);
        }
        if (result.Count == 0)
        {
            error = L.T("Укажите хотя бы одно расширение файлов для пункта контекстного меню.");
            return null;
        }
        error = null;
        return result;
    }
}
