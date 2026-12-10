// The native DLLs beside an app's default.xex (adkmedia.dll, an app's own: its *.dll files that are XEX files) and where
// they load. The console's loader maps a XEX only at its own base (STATUS_CONFLICTING_ADDRESSES otherwise; docs/media.md),
// so their ranges can't overlap the host's image, each other, or the pages the system maps while an ADK app runs.
//
// Place, after the package is made and again once adk360 aot has put its host in: a DLL whose range is taken moves if
// it can, which is when its relocations are beside it (<name>.relocs, tools/xex-relocs.py: adkmedia.dll from 0.2.1
// on, and any DLL that ships one; docs/native-libraries.md), to the highest free range below 0x8C000000, leaving the
// range after the host to the AOT images; one that can't stops the build, saying what it overlaps. The .ni.dll images are laid out after this, around the DLLs (NiDll.cs).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

static class NativeDlls
{
    const uint Page = 0x10000;
    // A title DLL's region, and where moved DLLs end: the devkit maps pages at 0x8C000000 while an ADK app runs.
    const uint RegionStart = 0x82000000, MovedLimit = 0x8C000000;
    // Pages the system maps while an ADK app runs on the devkit (XBDM's walkmem, docs/media.md), and the 64 KB at
    // 0x84000000, where xenia-edge runs no code (HostXex.XeniaHole), which a moved DLL keeps clear of.
    static readonly (uint Base, uint End, string What)[] SystemPages =
    {
        (0x8C000000, 0x8C010000, "the system's pages at 0x8C000000"),
        (0x8E000000, 0x8E060000, "the system's pages at 0x8E000000"),
        (0x8F040000, 0x8F050000, "the system's page at 0x8F040000"),
    };

    public static void Place(string package)
    {
        var host = HostXex.ImageRange(Path.Combine(package, "default.xex"));
        var taken = new List<(uint Base, uint End, string What)> { (host.Base, host.End, "the host's image (default.xex)") };
        taken.AddRange(SystemPages);
        var dlls = NiDll.NativeDllRanges(package)
            .Select(d => (d.File, d.Base, d.End, Relocs: Path.Combine(package, Path.GetFileNameWithoutExtension(d.File) + ".relocs")))
            .Select(d => (d.File, d.Base, d.End, Relocs: File.Exists(d.Relocs) ? d.Relocs : null))
            .ToList();
        // Those that can't move first: they keep their bases, and those that can move go around them.
        foreach (var dll in dlls.Where(d => d.Relocs == null).OrderBy(d => d.Base))
        {
            var clash = taken.FirstOrDefault(t => dll.Base < t.End && dll.End > t.Base);
            if (clash != default)
                throw new InvalidOperationException($"{dll.File} ({dll.Base:X8}-{dll.End:X8}) overlaps {clash.What} ({clash.Base:X8}-{clash.End:X8}), " +
                    "and has no relocations beside it to move with: link it at another base");
            taken.Add((dll.Base, dll.End, dll.File));
        }
        foreach (var dll in dlls.Where(d => d.Relocs != null).OrderBy(d => d.Base))
        {
            var clash = taken.FirstOrDefault(t => dll.Base < t.End && dll.End > t.Base);
            if (clash == default)
            {
                taken.Add((dll.Base, dll.End, dll.File));
                continue;
            }
            uint size = dll.End - dll.Base;
            var avoid = taken.Select(t => (t.Base, t.End)).Append(HostXex.XeniaHole).ToList();
            // The highest range below the limit that overlaps nothing: from the top, under each range it hits.
            uint? to = null;
            long lowest = Math.Max(host.End, RegionStart);
            for (long at = (MovedLimit - size) & ~(long)(Page - 1); at >= lowest;)
            {
                var hit = avoid.Where(a => at < a.End && at + size > a.Base).OrderBy(a => a.Base).FirstOrDefault();
                if (hit == default)
                {
                    to = (uint)at;
                    break;
                }
                at = ((long)hit.Base - size) & ~(long)(Page - 1);
            }
            if (to == null)
                throw new InvalidOperationException($"{dll.File} ({dll.Base:X8}-{dll.End:X8}) overlaps {clash.What}, and there's no " +
                    $"free range of {size >> 10} KB below {MovedLimit:X8} to move it to");
            string path = Path.Combine(package, dll.File);
            var relocs = XexRebase.ReadRelocations(dll.Relocs);
            File.WriteAllBytes(path, XexRebase.Rebase(File.ReadAllBytes(path), relocs, to.Value));
            XexRebase.WriteRelocations(dll.Relocs, (to.Value, relocs.ImageBytes, relocs.Relocations));
            Console.WriteLine($"Adk360.Build: {dll.File} moved from {dll.Base:X8} to {to.Value:X8}: its range overlapped {clash.What}");
            taken.Add((to.Value, to.Value + size, dll.File));
        }
    }
}
