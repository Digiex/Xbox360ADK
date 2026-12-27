// nidll: turns Mono AOT images, the assembly text the runtime's AOT compiler writes on the console
// ("--aot=static,asmonly", tools/Aot-XboxApp.ps1), into Xbox 360 title DLLs, one an assembly, with no assembler, linker
// or elf2xex: the PC side of what Silverlight's runtime did with its .ni.dll images (its zapper's output rebased and
// wrapped as a module on the PC). Each image is laid out at a base of its own, as native/aot/aotdll.ld lays it out for
// GNU ld (read-only data from the base's second page, code and writable data each from their own 64 KB page), and
// written as xsdk's tools/elf2xex.py --title-dll writes a title's DLL, byte for byte the same file
// (tools/Test-NiDll.ps1 compares them): its entry returns TRUE, and its ordinal 1 is the image's
// mono_aot_module_<name>_info, which the host registers (dotnet-runtime-xenon src/mono/xsdk/tests/host.c).
//
// The assembler takes only what the AOT compiler writes for PowerPC on xsdk: the data directives, sections and
// subsections, labels, and the few instructions of its PLT entries and GOT loads (bl, lis, addi, ori, lwz, add, mtctr,
// bctr, nop). Anything else stops it, naming the file and line. The images reference nothing outside themselves, so
// every symbol resolves within its own file; the debug sections are read and dropped.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

// Also on the console, where Adk360.NativeImages writes a plugin's image (NativeImages.cs).
static class NiDll
{
    const uint PageBytes = 0x10000;
    const uint HeaderBytes = 0x1000;
    const uint RegionStart = 0x80000000, RegionEnd = 0x90000000;

    // What images keep clear of besides the folder's native DLLs (NativeDllRanges): the 64 KB at 0x84000000, where
    // xenia-edge runs no code (the Xbox 360 ADK's docs/media.md).
    static readonly (uint Base, uint End)[] Kept = { (0x84000000, 0x84010000) };

    /// <summary>
    /// Where an image may start at or after address: on 64 KB, past the kept ranges it would start in.
    /// </summary>
    public static uint After(uint address) => After(address, Kept);

    internal static uint After(uint address, IReadOnlyList<(uint Base, uint End)> kept)
    {
        uint at = (address + PageBytes - 1) & ~(PageBytes - 1);
        for (bool moved = true; moved;)
        {
            moved = false;
            foreach (var range in kept)
                if (at >= range.Base && at < range.End)
                {
                    at = (range.End + PageBytes - 1) & ~(PageBytes - 1);
                    moved = true;
                }
        }
        return at;
    }

    /// <summary>
    /// The ranges of the folder's native DLLs: its *.dll files that are XEX files (adkmedia.dll, an app's own), not
    /// assemblies, and not the images this writes (*.ni.dll). Each from its headers alone.
    /// </summary>
    public static List<(string File, uint Base, uint End)> NativeDllRanges(string folder)
    {
        var ranges = new List<(string, uint, uint)>();
        foreach (string path in Directory.GetFiles(folder, "*.dll"))
        {
            if (path.EndsWith(".ni.dll", StringComparison.OrdinalIgnoreCase))
                continue;
            var range = XexRange(path);
            if (range != null)
                ranges.Add((Path.GetFileName(path), range.Value.Base, range.Value.End));
        }
        return ranges;
    }

    /// <summary>
    /// What images in the folder keep clear of: the kept ranges and the folder's native DLLs.
    /// </summary>
    internal static List<(uint Base, uint End)> KeptIn(string folder) =>
        Kept.Concat(NativeDllRanges(folder).Select(d => (d.Base, d.End))).ToList();

    /// <summary>
    /// An XEX's image range from its headers (the image base, optional header 0x10201, and the security info's image
    /// size), or null if the file isn't an XEX.
    /// </summary>
    public static (uint Base, uint End)? XexRange(string path)
    {
        // The magic first, so that an assembly costs a read of 4 bytes.
        var head = new byte[0x10000];
        int read = 0;
        using (var file = File.OpenRead(path))
            for (int n, want = 4; read < want && (n = file.Read(head, read, want - read)) > 0;)
            {
                read += n;
                if (read == 4)
                {
                    if (head[0] != 'X' || head[1] != 'E' || head[2] != 'X' || head[3] != '2')
                        return null;
                    want = head.Length;
                }
            }
        if (read < 0x18)
            return null;
        uint Be(int at) => (uint)(head[at] << 24 | head[at + 1] << 16 | head[at + 2] << 8 | head[at + 3]);
        uint security = Be(0x10), count = Be(0x14), imageBase = 0;
        if (security + 8 > read || 0x18 + 8 * count > read)
            throw new Exception($"nidll: {path}'s headers are past its first 64 KB");
        for (int i = 0; i < (int)count; i++)
            if (Be(0x18 + 8 * i) == 0x10201)
                imageBase = Be(0x1C + 8 * i);
        if (imageBase == 0)
            throw new Exception($"nidll: {path} has no image base");
        return (imageBase, imageBase + Be((int)security + 4));
    }

    /// <summary>
    /// nidll &lt;base&gt; &lt;limit&gt; &lt;out folder&gt; &lt;file&gt;=&lt;image.s&gt;...: lays the images out one after another from base (hex; or
    /// "after" for after the folder's default.xex), each on its own 64 KB pages, none over a kept range or the folder's
    /// native DLLs, all ending at or below limit, and writes each to &lt;out folder&gt;\&lt;file&gt;; prints each file with its base
    /// and end.
    /// </summary>
    public static int Run(string[] args)
    {
        string folder = args[2];
        Directory.CreateDirectory(folder);
        var kept = Kept.Concat(NativeDllRanges(folder).Select(d => (d.Base, d.End))).ToList();
        uint next = After(args[0] == "after" ? XexRange(Path.Combine(folder, "default.xex")).Value.End : Convert.ToUInt32(args[0], 16), kept);
        uint limit = Convert.ToUInt32(args[1], 16);
        foreach (string item in args.Skip(3))
        {
            int equals = item.IndexOf('=');
            if (equals <= 0)
                throw new Exception($"nidll: {item}: want <file>=<image.s>");
            string file = item.Substring(0, equals), source = item.Substring(equals + 1);
            byte[] xex = Build(source, next, out uint end);
            for (var clash = kept.FirstOrDefault(k => next < k.End && end > k.Base); clash != default;
                clash = kept.FirstOrDefault(k => next < k.End && end > k.Base))
            {
                next = After(clash.End, kept);
                xex = Build(source, next, out end);
            }
            if (end > limit)
                throw new Exception($"nidll: {file} at {next:X8} ends at {end:X8}, past {limit:X8}");
            File.WriteAllBytes(Path.Combine(folder, file), xex);
            Console.WriteLine($"{file} {next:X8} {end:X8}");
            next = end;
        }
        return 0;
    }

    public static byte[] Build(string source, uint imageBase, out uint end) => Build(source, imageBase, out end, null);

    /// <summary>
    /// The image at imageBase, and into relocations, when given, what moves it to another base: each place whose value
    /// has the base in it, as the build's XexRebase reads them (the offset in the image &lt;&lt; 5 | R_PPC_ADDR32, or
    /// R_PPC_ADDR16_HA for an instruction's high half). The move is of whole 64 KB pages, so low halves stay.
    /// </summary>
    internal static byte[] Build(string source, uint imageBase, out uint end, List<uint> relocations)
    {
        if (imageBase % PageBytes != 0 || imageBase < RegionStart)
            throw new Exception($"nidll: base {imageBase:X8} must be a multiple of 64 KB from 0x80000000");
        var assembler = new Assembler(source);
        assembler.Read();
        var image = assembler.Layout(imageBase, relocations);
        end = imageBase + (uint)image.Bytes.Length;
        if (end > RegionEnd)
            throw new Exception($"nidll: {source}: the image, {imageBase:X8}-{end:X8}, must end by 0x90000000");
        return Xex.Write(image);
    }

    // An image laid out: its bytes from the base (the PE headers' page first), its sections, its entry and exports.
    internal sealed class Image
    {
        public uint Base;
        public byte[] Bytes;
        public List<OutputSection> Sections = new List<OutputSection>();
        public uint Entry;
        public SortedDictionary<uint, uint> Exports = new SortedDictionary<uint, uint>();
    }

    internal sealed class OutputSection
    {
        public uint Address, Size;
        public int Type; // Xex.Code, Xex.Data, Xex.ReadOnly
        public bool NoBits;
    }

    enum Fix { Word, Rel24, Ha16, Hi16, Lo16, Half }

    sealed class Fixup
    {
        public int Offset;
        public Fix Kind;
        public Expr Value;
        public int Line;
    }

    // A sum of terms, each a number, a symbol or "." (where it's used), each added or taken away.
    sealed class Expr
    {
        public long Constant;
        public List<(string Symbol, int Sign)> Terms = new List<(string, int)>();
    }

    // A run of bytes after an alignment: a subsection is a list of them, laid out in order.
    sealed class Chunk
    {
        public int Align = 1;
        public List<byte> Bytes = new List<byte>();
        public List<Fixup> Fixups = new List<Fixup>();
        public long Start; // its offset in its section, once laid out
        public Section Section;
    }

    sealed class Section
    {
        public string Name;
        public SortedDictionary<int, List<Chunk>> Subsections = new SortedDictionary<int, List<Chunk>>();
        public int Align = 1;
        public long Address;
        public long Size;
        public bool Kept => Name == ".text" || Name == ".rodata" || Name == ".data" || Name == ".bss";
        public bool Code => Name == ".text";
    }

    sealed class Assembler
    {
        readonly string path;
        readonly Dictionary<string, Section> sections = new Dictionary<string, Section>();
        readonly Dictionary<string, (Chunk Chunk, int Offset)> labels = new Dictionary<string, (Chunk, int)>();
        readonly Dictionary<string, (Expr Value, Chunk Chunk, int Offset, int Line)> assigned =
            new Dictionary<string, (Expr, Chunk, int, int)>();
        readonly List<string> globals = new List<string>();
        Section section;
        int subsection;
        Chunk chunk;
        int line;

        public Assembler(string path) => this.path = path;

        Exception Fail(string message) => new Exception($"nidll: {path}:{line}: {message}");

        void Switch(string name, int sub)
        {
            if (!sections.TryGetValue(name, out section))
                sections[name] = section = new Section { Name = name };
            subsection = sub;
            if (!section.Subsections.TryGetValue(sub, out var chunks))
                section.Subsections[sub] = chunks = new List<Chunk>();
            if (chunks.Count == 0)
                chunks.Add(new Chunk { Section = section });
            chunk = chunks[chunks.Count - 1];
        }

        public void Read()
        {
            // Latin-1 keeps every byte of a string as it is in the file.
            using var reader = new StreamReader(path, Encoding.Latin1);
            Switch(".text", 0);
            string text;
            while ((text = reader.ReadLine()) != null)
            {
                line++;
                Statement(text.Trim());
            }
        }

        void Statement(string text)
        {
            if (text.Length == 0)
                return;
            if (text.EndsWith(":") && IsSymbol(text.Substring(0, text.Length - 1)))
            {
                string name = text.Substring(0, text.Length - 1);
                if (labels.ContainsKey(name) || assigned.ContainsKey(name))
                    throw Fail($"{name} is defined twice");
                labels[name] = (chunk, chunk.Bytes.Count);
                return;
            }
            int space = text.IndexOfAny(new[] { ' ', '\t' });
            string op = space < 0 ? text : text.Substring(0, space);
            string rest = space < 0 ? "" : text.Substring(space + 1).Trim();
            int equals = op.IndexOf('=');
            if (equals > 0 && IsSymbol(op.Substring(0, equals)))
            {
                // name=expression (the debug info's .LDIFF_SYMn): its value where it's set.
                string name = op.Substring(0, equals);
                if (labels.ContainsKey(name) || assigned.ContainsKey(name))
                    throw Fail($"{name} is defined twice");
                assigned[name] = (Parse((op.Substring(equals + 1) + " " + rest).Trim()), chunk, chunk.Bytes.Count, line);
                return;
            }
            string[] operands = rest.Length == 0 ? Array.Empty<string>() : rest.Split(',').Select(o => o.Trim()).ToArray();
            switch (op)
            {
                case ".section":
                    Count(operands, 1);
                    Switch(operands[0].Trim('"'), 0);
                    return;
                case ".subsection":
                    Count(operands, 1);
                    Switch(section.Name, Int(operands[0]));
                    return;
                case ".text":
                case ".data":
                    Switch(op, operands.Length == 0 ? 0 : Int(operands[0]));
                    return;
                case ".balign":
                {
                    Count(operands, 1);
                    int align = Int(operands[0]);
                    if (align <= 0 || (align & (align - 1)) != 0)
                        throw Fail($".balign {align} isn't a power of two");
                    var chunks = section.Subsections[subsection];
                    chunk = new Chunk { Section = section, Align = align };
                    chunks.Add(chunk);
                    section.Align = Math.Max(section.Align, align);
                    return;
                }
                case ".byte":
                    foreach (string o in operands)
                        chunk.Bytes.Add((byte)Int(o));
                    return;
                case ".short":
                    foreach (string o in operands)
                        Data(Fix.Half, o, 2);
                    return;
                case ".long":
                    foreach (string o in operands)
                        Data(Fix.Word, o, 4);
                    return;
                case ".skip":
                    Count(operands, 1);
                    chunk.Bytes.AddRange(new byte[Int(operands[0])]);
                    return;
                case ".asciz":
                    if (rest.Length < 2 || rest[0] != '"' || rest[rest.Length - 1] != '"' || rest.IndexOf('\\') >= 0 ||
                        rest.IndexOf('"', 1) != rest.Length - 1)
                        throw Fail($"a string this assembler doesn't take: {rest}");
                    foreach (char c in rest.Substring(1, rest.Length - 2))
                        chunk.Bytes.Add((byte)c);
                    chunk.Bytes.Add(0);
                    return;
                case ".globl":
                    Count(operands, 1);
                    globals.Add(operands[0]);
                    return;
                case ".local":
                case ".type":
                case ".size":
                    return;
                case "nop":
                    Count(operands, 0);
                    Word(0x60000000);
                    return;
                case "bctr":
                    Count(operands, 0);
                    Word(0x4E800420);
                    return;
                case "mtctr":
                    Count(operands, 1);
                    Word(0x7C0903A6 | Reg(operands[0]) << 21);
                    return;
                case "add":
                    Count(operands, 3);
                    Word(31u << 26 | Reg(operands[0]) << 21 | Reg(operands[1]) << 16 | Reg(operands[2]) << 11 | 266u << 1);
                    return;
                case "lwz":
                {
                    Count(operands, 2);
                    string memory = operands[1];
                    int open = memory.IndexOf('(');
                    if (open <= 0 || !memory.EndsWith(")"))
                        throw Fail($"lwz {rest}: want d(r)");
                    long d = Int(memory.Substring(0, open));
                    Word(32u << 26 | Reg(operands[0]) << 21 | Reg(memory.Substring(open + 1, memory.Length - open - 2)) << 16 |
                        Imm16(d, true));
                    return;
                }
                case "lis":
                    Count(operands, 2);
                    Immediate(15u << 26 | Reg(operands[0]) << 21, operands[1], high: true);
                    return;
                case "addi":
                    Count(operands, 3);
                    Immediate(14u << 26 | Reg(operands[0]) << 21 | Reg(operands[1]) << 16, operands[2], high: false);
                    return;
                case "ori":
                    // ori rA, rS, value: rS is the source, in the instruction's first register field.
                    Count(operands, 3);
                    Immediate(24u << 26 | Reg(operands[1]) << 21 | Reg(operands[0]) << 16, operands[2], high: false);
                    return;
                case "bl":
                    Count(operands, 1);
                    chunk.Fixups.Add(new Fixup { Offset = chunk.Bytes.Count, Kind = Fix.Rel24, Value = Parse(operands[0]), Line = line });
                    Word(0x48000001);
                    return;
                default:
                    throw Fail($"an instruction or directive this assembler doesn't take: {text}");
            }
        }

        void Count(string[] operands, int count)
        {
            if (operands.Length != count)
                throw Fail($"want {count} operands");
        }

        void Word(uint value)
        {
            chunk.Bytes.Add((byte)(value >> 24));
            chunk.Bytes.Add((byte)(value >> 16));
            chunk.Bytes.Add((byte)(value >> 8));
            chunk.Bytes.Add((byte)value);
        }

        void Data(Fix kind, string operand, int size)
        {
            Expr value = Parse(operand);
            if (value.Terms.Count == 0)
            {
                long v = value.Constant;
                if (size == 2 && (v < -0x8000 || v > 0xFFFF) || size == 4 && (v < int.MinValue || v > uint.MaxValue))
                    throw Fail($"{operand} doesn't fit in {size} bytes");
                if (size == 2)
                {
                    chunk.Bytes.Add((byte)(v >> 8));
                    chunk.Bytes.Add((byte)v);
                }
                else
                    Word((uint)v);
                return;
            }
            chunk.Fixups.Add(new Fixup { Offset = chunk.Bytes.Count, Kind = kind, Value = value, Line = line });
            chunk.Bytes.AddRange(new byte[size]);
        }

        // value@ha, value@h or value@l, the value a number or a symbol's address.
        void Immediate(uint word, string operand, bool high)
        {
            int at = operand.LastIndexOf('@');
            if (at <= 0)
                throw Fail($"{operand}: want value@ha, @h or @l");
            string suffix = operand.Substring(at + 1);
            Fix kind = suffix switch
            {
                "ha" => Fix.Ha16,
                "h" => Fix.Hi16,
                "l" => Fix.Lo16,
                _ => throw Fail($"{operand}: want @ha, @h or @l"),
            };
            if (high == (kind == Fix.Lo16))
                throw Fail($"{operand}: the wrong half for this instruction");
            Expr value = Parse(operand.Substring(0, at));
            if (value.Terms.Count == 0)
            {
                Word(word | Half(kind, value.Constant));
                return;
            }
            chunk.Fixups.Add(new Fixup { Offset = chunk.Bytes.Count, Kind = kind, Value = value, Line = line });
            Word(word);
        }

        static uint Half(Fix kind, long value) => kind switch
        {
            Fix.Ha16 => (uint)((value + 0x8000) >> 16) & 0xFFFF,
            Fix.Hi16 => (uint)(value >> 16) & 0xFFFF,
            _ => (uint)value & 0xFFFF,
        };

        uint Imm16(long value, bool signed)
        {
            if (signed ? value < -0x8000 || value > 0x7FFF : value < 0 || value > 0xFFFF)
                throw Fail($"{value} doesn't fit in 16 bits");
            return (uint)value & 0xFFFF;
        }

        uint Reg(string text)
        {
            if (!uint.TryParse(text, out uint r) || r > 31)
                throw Fail($"{text} isn't a register number");
            return r;
        }

        int Int(string text)
        {
            long value = Number(text.Trim());
            if (value < int.MinValue || value > int.MaxValue)
                throw Fail($"{text} doesn't fit in 32 bits");
            return (int)value;
        }

        long Number(string text)
        {
            bool negative = text.StartsWith("-");
            string digits = negative ? text.Substring(1) : text;
            bool ok = digits.StartsWith("0x") || digits.StartsWith("0X")
                ? long.TryParse(digits.Substring(2), System.Globalization.NumberStyles.HexNumber, null, out long value)
                : long.TryParse(digits, System.Globalization.NumberStyles.None, null, out value);
            if (!ok || digits.Length == 0)
                throw Fail($"{text} isn't a number");
            return negative ? -value : value;
        }

        static bool IsSymbol(string text) =>
            text.Length > 0 && !char.IsDigit(text[0]) &&
            text.All(c => char.IsAsciiLetterOrDigit(c) || c == '_' || c == '.' || c == '$');

        Expr Parse(string text)
        {
            var expr = new Expr();
            int i = 0, sign = 1;
            bool expectTerm = true;
            text = text.Trim();
            while (i < text.Length)
            {
                char c = text[i];
                if (c == ' ' || c == '\t')
                {
                    i++;
                    continue;
                }
                if (c == '+' || c == '-')
                {
                    if (expectTerm)
                        sign = c == '-' ? -sign : sign;
                    else
                    {
                        sign = c == '-' ? -1 : 1;
                        expectTerm = true;
                    }
                    i++;
                    continue;
                }
                if (!expectTerm)
                    throw Fail($"an expression this assembler doesn't take: {text}");
                int start = i;
                while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] == '_' || text[i] == '.' || text[i] == '$'))
                    i++;
                string term = text.Substring(start, i - start);
                if (term.Length == 0)
                    throw Fail($"an expression this assembler doesn't take: {text}");
                if (char.IsDigit(term[0]))
                    expr.Constant += sign * Number(term);
                else
                    expr.Terms.Add((term, sign));
                sign = 1;
                expectTerm = false;
            }
            if (expectTerm)
                throw Fail($"an expression this assembler doesn't take: {text}");
            return expr;
        }

        /// <summary>
        /// Lays the kept sections out as native/aot/aotdll.ld does, with the entry after the code, and resolves every
        /// fixup in them.
        /// </summary>
        public Image Layout(uint imageBase, List<uint> relocations = null)
        {
            foreach (var name in sections.Keys)
                if (!sections[name].Kept && !name.StartsWith(".debug_"))
                    throw new Exception($"nidll: {path}: a section this assembler doesn't take: {name}");
            Section Get(string name) => sections.TryGetValue(name, out var s) ? s : new Section { Name = name };
            Section rodata = Get(".rodata"), text = Get(".text"), data = Get(".data"), bss = Get(".bss");
            foreach (var s in new[] { rodata, text, data, bss })
                Place(s);
            // The entry, li r3, 1; blr, after the code, as aotdll.ld's stub object follows the image's.
            long entryOffset = Align(text.Size, 4);
            uint[] entryCode = { 0x38600001, 0x4E800020 };

            long address = Align(imageBase + HeaderBytes, rodata.Align);
            rodata.Address = address;
            address = Align(address + rodata.Size, PageBytes);
            text.Address = Align(address, text.Align);
            long textEnd = text.Address + entryOffset + 8;
            address = Align(textEnd, PageBytes);
            data.Address = Align(address, data.Align);
            bss.Address = Align(data.Address + data.Size, bss.Align);
            long end = bss.Address + bss.Size;
            if (bss.Size == 0)
                end = data.Size > 0 ? data.Address + data.Size : textEnd;

            var image = new Image { Base = imageBase };
            image.Bytes = new byte[Align(end - imageBase, PageBytes)];
            foreach (var s in new[] { rodata, text, data })
                Emit(s, image.Bytes, imageBase);
            long entry = text.Address + entryOffset;
            for (int k = 0; k < entryCode.Length; k++)
                Put32(image.Bytes, entry - imageBase + 4 * k, entryCode[k]);
            image.Entry = (uint)entry;

            void Add(long at, long size, int type, bool noBits)
            {
                if (size > 0)
                    image.Sections.Add(new OutputSection { Address = (uint)at, Size = (uint)size, Type = type, NoBits = noBits });
            }
            Add(rodata.Address, rodata.Size, Xex.ReadOnly, false);
            Add(text.Address, textEnd - text.Address, Xex.Code, false);
            Add(data.Address, data.Size, Xex.Data, false);
            Add(bss.Address, bss.Size, Xex.Data, true);

            string info = globals.SingleOrDefault(g => g.StartsWith("mono_aot_module_") && g.EndsWith("_info"));
            if (info == null)
                throw new Exception($"nidll: {path}: no .globl mono_aot_module_<name>_info");
            image.Exports[1] = (uint)Resolve(info, 0, line);
            if (relocations != null)
                Relocations(new[] { rodata, text, data, bss }, imageBase, relocations);
            return image;
        }

        static long Align(long value, long alignment) => (value + alignment - 1) & ~(alignment - 1);

        // What changes when the image moves: every fixup's value with the sections where they are, then with them one
        // page on. A value that moved with them has the base in it; any other move is one this can't say.
        void Relocations(Section[] placed, uint imageBase, List<uint> relocations)
        {
            const int Addr32 = 1, Addr16Ha = 6;
            var values = new List<long>();
            void Each(Action<Fixup, long> action)
            {
                foreach (var s in placed)
                    foreach (var chunks in s.Subsections.Values)
                        foreach (var c in chunks)
                            foreach (var f in c.Fixups)
                                if (f.Kind != Fix.Rel24)
                                    action(f, s.Address + c.Start + f.Offset);
            }
            Each((f, at) => values.Add(Evaluate(f.Value, at, f.Line)));
            foreach (var s in placed)
                s.Address += PageBytes;
            try
            {
                int i = 0;
                Each((f, at) =>
                {
                    long change = Evaluate(f.Value, at, f.Line) - values[i++];
                    line = f.Line;
                    if (change == 0)
                        return;
                    if (change != PageBytes || f.Kind == Fix.Half)
                        throw Fail("a value that doesn't move with the image");
                    long offset = at - PageBytes - imageBase;
                    if (f.Kind == Fix.Word)
                        relocations.Add((uint)offset << 5 | Addr32);
                    else if (f.Kind != Fix.Lo16)
                        relocations.Add((uint)(offset + 2) << 5 | Addr16Ha); // the instruction's immediate
                });
            }
            finally
            {
                foreach (var s in placed)
                    s.Address -= PageBytes;
            }
        }

        void Place(Section s)
        {
            long offset = 0;
            foreach (var chunks in s.Subsections.Values)
                foreach (var c in chunks)
                {
                    offset = Align(offset, c.Align);
                    c.Start = offset;
                    offset += c.Bytes.Count;
                }
            s.Size = offset;
        }

        void Emit(Section s, byte[] bytes, uint imageBase)
        {
            long previousEnd = s.Address;
            foreach (var chunks in s.Subsections.Values)
                foreach (var c in chunks)
                {
                    long at = s.Address + c.Start;
                    // Code is aligned with nops when the gap is whole words, as GNU as aligns it (else zeros).
                    if (s.Code && (at - previousEnd) % 4 == 0)
                        for (long gap = previousEnd; gap < at; gap += 4)
                            Put32(bytes, gap - imageBase, 0x60000000);
                    c.Bytes.CopyTo(bytes, (int)(at - imageBase));
                    previousEnd = at + c.Bytes.Count;
                    foreach (var f in c.Fixups)
                        Apply(bytes, imageBase, at + f.Offset, f);
                }
        }

        void Apply(byte[] bytes, uint imageBase, long at, Fixup f)
        {
            long value = Evaluate(f.Value, at, f.Line);
            long offset = at - imageBase;
            line = f.Line;
            switch (f.Kind)
            {
                case Fix.Word:
                    if (value < int.MinValue || value > uint.MaxValue)
                        throw Fail($"{value:X} doesn't fit in a word");
                    Put32(bytes, offset, (uint)value);
                    break;
                case Fix.Half:
                    if (value < -0x8000 || value > 0xFFFF)
                        throw Fail($"{value:X} doesn't fit in a halfword");
                    bytes[offset] = (byte)(value >> 8);
                    bytes[offset + 1] = (byte)value;
                    break;
                case Fix.Rel24:
                {
                    long distance = value - at;
                    if (distance < -0x2000000 || distance > 0x1FFFFFC || (distance & 3) != 0)
                        throw Fail($"bl to {value:X8} from {at:X8} is out of reach");
                    Put32(bytes, offset, Get32(bytes, offset) | (uint)distance & 0x03FFFFFC);
                    break;
                }
                default:
                    Put32(bytes, offset, Get32(bytes, offset) | Half(f.Kind, value));
                    break;
            }
        }

        long Evaluate(Expr expr, long here, int useLine)
        {
            long value = expr.Constant;
            foreach (var (symbol, sign) in expr.Terms)
                value += sign * (symbol == "." ? here : Resolve(symbol, here, useLine));
            return value;
        }

        readonly HashSet<string> resolving = new HashSet<string>();

        long Resolve(string symbol, long here, int useLine)
        {
            if (labels.TryGetValue(symbol, out var label))
            {
                if (!label.Chunk.Section.Kept)
                    throw new Exception($"nidll: {path}:{useLine}: {symbol} is in {label.Chunk.Section.Name}, which isn't kept");
                return label.Chunk.Section.Address + label.Chunk.Start + label.Offset;
            }
            if (assigned.TryGetValue(symbol, out var set))
            {
                if (!resolving.Add(symbol))
                    throw new Exception($"nidll: {path}:{set.Line}: {symbol} is defined by itself");
                long where = set.Chunk.Section.Address + set.Chunk.Start + set.Offset;
                long value = Evaluate(set.Value, where, set.Line);
                resolving.Remove(symbol);
                return value;
            }
            throw new Exception($"nidll: {path}:{useLine}: {symbol} isn't defined in the image");
        }
    }

    static void Put32(byte[] bytes, long offset, uint value)
    {
        bytes[offset] = (byte)(value >> 24);
        bytes[offset + 1] = (byte)(value >> 16);
        bytes[offset + 2] = (byte)(value >> 8);
        bytes[offset + 3] = (byte)value;
    }

    static uint Get32(byte[] bytes, long offset) =>
        (uint)(bytes[offset] << 24 | bytes[offset + 1] << 16 | bytes[offset + 2] << 8 | bytes[offset + 3]);

    // The module, as xsdk's tools/elf2xex.py --title-dll writes one with no imports: an unencrypted XEX2 of 64 KB pages,
    // its pages of zeros left out of the file, its exports in the table after the PE headers.
    internal static class Xex
    {
        public const int Code = 1, Data = 2, ReadOnly = 3;
        const uint HeaderEntryPoint = 0x00010100, HeaderImageBase = 0x00010201, HeaderSystemFlags = 0x00030000;
        const uint HeaderFileFormat = 0x000003FF, HeaderExecutionInfo = 0x00040006;
        const uint ModuleTitle = 1, ModuleDll = 8;
        const uint SystemFlags = 0x00000001 | 0x00000020 | 0x00000040;
        const uint TitleId = 0x5853444B;
        const int SecurityInfoBytes = 0x184, DescriptorBytes = 0x18, ImageInfoBytes = 0x174;
        const int ZeroRunBytes = 0x1000;
        static readonly uint[] ExportMagic = { 0x48000000, 0x00485645, 0x48000000 };

        sealed class Run
        {
            public int Type, FirstPage, Pages;
            public long Start = -1, End = -1, Initialized, Uninitialized;
        }

        public static byte[] Write(Image image)
        {
            byte[] bytes = image.Bytes;
            int pageCount = bytes.Length / (int)PageBytes;
            var types = new int?[pageCount];
            types[0] = ReadOnly;
            foreach (var s in image.Sections)
            {
                long first = (s.Address - image.Base) / PageBytes, last = (s.Address + s.Size - 1 - image.Base) / PageBytes;
                for (long p = first; p <= last; p++)
                {
                    if (types[p] != null && types[p] != s.Type)
                        throw new Exception($"nidll: a section at {s.Address:X8} shares a page with one of another type");
                    types[p] = s.Type;
                }
            }
            var runs = new List<Run>();
            for (int p = 0; p < pageCount; p++)
            {
                int type = types[p] ?? ReadOnly;
                if (runs.Count > 0 && runs[^1].Type == type)
                    runs[^1].Pages++;
                else
                    runs.Add(new Run { Type = type, FirstPage = p, Pages = 1 });
            }
            foreach (var run in runs)
            {
                long start = image.Base + (long)run.FirstPage * PageBytes, end = start + (long)run.Pages * PageBytes;
                var inside = image.Sections.Where(s => start <= s.Address && s.Address < end).ToList();
                if (inside.Count == 0)
                    continue;
                run.Start = inside.Min(s => (long)s.Address) - image.Base;
                run.End = inside.Max(s => (long)s.Address + s.Size) - image.Base;
                run.Initialized = inside.Where(s => !s.NoBits).Sum(s => (long)s.Size);
                run.Uninitialized = inside.Where(s => s.NoBits).Sum(s => (long)s.Size);
            }

            int headersEnd = PeHeaders(image, runs);
            uint exportTable = ExportTable(image, ref headersEnd);

            byte[] descriptors = PageDescriptors(bytes, types.Select(t => t ?? ReadOnly).ToArray(), out byte[] imageDigest);
            var blocks = CompressionBlocks(bytes);
            byte[] fileData = FileData(bytes, blocks);

            var inline = new SortedDictionary<uint, uint>
            {
                [HeaderEntryPoint] = image.Entry,
                [HeaderImageBase] = image.Base,
                [HeaderSystemFlags] = SystemFlags,
            };
            var headerBlocks = new SortedDictionary<uint, byte[]>();
            var format = new Writer();
            format.U32((uint)(8 + 8 * blocks.Count));
            format.U16(0); // no encryption
            format.U16(1); // basic compression
            foreach (var (data, zeros) in blocks)
            {
                format.U32((uint)data);
                format.U32((uint)zeros);
            }
            headerBlocks[HeaderFileFormat] = format.ToArray();
            var execution = new Writer();
            execution.U32(0); // media ID
            execution.U32(0); // version
            execution.U32(0); // base version
            execution.U32(TitleId);
            execution.Bytes(new byte[] { 0, 0, 1, 1 }); // platform, executable type, disc, discs
            execution.U32(0); // save game ID
            headerBlocks[HeaderExecutionInfo] = execution.ToArray();

            int headerCount = inline.Count + headerBlocks.Count;
            int securityOffset = (int)Align(0x18 + 8 * headerCount, 8);
            int securityBytes = SecurityInfoBytes + descriptors.Length;
            int dataOffset = (int)Align(securityOffset + securityBytes, 8);
            int dataBytes = headerBlocks.Values.Sum(b => (int)Align(b.Length, 8));
            int headerSize = (int)Align(dataOffset + dataBytes, 0x1000);

            var table = new Writer();
            var blockData = new Writer();
            foreach (uint key in inline.Keys.Concat(headerBlocks.Keys).OrderBy(k => k))
            {
                table.U32(key);
                if (inline.TryGetValue(key, out uint value))
                    table.U32(value);
                else
                {
                    table.U32((uint)(dataOffset + blockData.Length));
                    byte[] block = headerBlocks[key];
                    blockData.Bytes(block);
                    blockData.Bytes(new byte[Align(block.Length, 8) - block.Length]);
                }
            }

            var security = new byte[SecurityInfoBytes];
            Put32(security, 0, (uint)securityBytes);
            Put32(security, 4, (uint)bytes.Length);
            Put32(security, 0x108, ImageInfoBytes);
            Put32(security, 0x10C, 0); // 64 KB pages
            Put32(security, 0x110, image.Base);
            imageDigest.CopyTo(security, 0x114);
            Put32(security, 0x128, 0); // no import libraries; their digest stays zeros
            Put32(security, 0x160, exportTable);
            Put32(security, 0x178, 0xFFFFFFFF); // all regions
            Put32(security, 0x17C, 0xFFFFFFFF); // all media
            Put32(security, 0x180, (uint)(descriptors.Length / DescriptorBytes));

            var header = new byte[headerSize];
            Encoding.ASCII.GetBytes("XEX2").CopyTo(header, 0);
            Put32(header, 4, ModuleTitle | ModuleDll);
            Put32(header, 8, (uint)headerSize);
            Put32(header, 12, 0);
            Put32(header, 16, (uint)securityOffset);
            Put32(header, 20, (uint)headerCount);
            table.ToArray().CopyTo(header, 0x18);
            security.CopyTo(header, securityOffset);
            descriptors.CopyTo(header, securityOffset + SecurityInfoBytes);
            blockData.ToArray().CopyTo(header, dataOffset);

            // The header digest covers everything the signature doesn't.
            var digest = new Sha1();
            digest.AppendData(header, securityOffset + 0x17C, header.Length - (securityOffset + 0x17C));
            digest.AppendData(header, 0, securityOffset + 8);
            digest.GetHashAndReset().CopyTo(header, securityOffset + 0x164);
            var file = new byte[header.Length + fileData.Length];
            header.CopyTo(file, 0);
            fileData.CopyTo(file, header.Length);
            return file;
        }

        static int PeHeaders(Image image, List<Run> runs)
        {
            var sections = runs.Where(r => r.Start >= 0).ToList();
            var code = sections.Where(r => r.Type == Code).ToList();
            var data = sections.Where(r => r.Type != Code).ToList();
            var w = new Writer(littleEndian: true);
            // The DOS header's first word and its pointer to the PE signature, which follows it at 0x40.
            w.U32(0x00905A4D);
            w.Bytes(new byte[0x38]);
            w.U32(0x40);
            w.U32(0x00004550);
            w.U16(0x01F2); // PowerPC big-endian
            w.U16((ushort)sections.Count);
            w.U32(0);
            w.U32(0);
            w.U32(0);
            w.U16(224);
            w.U16(0x0002 | 0x0001 | 0x0100); // executable, relocations stripped, 32-bit
            w.U16(0x10B);
            w.Bytes(new byte[] { 0, 0 });
            w.U32((uint)code.Sum(r => r.Initialized));
            w.U32((uint)data.Sum(r => r.Initialized));
            w.U32((uint)sections.Sum(r => r.Uninitialized));
            w.U32(image.Entry - image.Base);
            w.U32(code.Count > 0 ? (uint)code[0].Start : 0);
            w.U32(data.Count > 0 ? (uint)data[0].Start : 0);
            w.U32(image.Base);
            w.U32(HeaderBytes); // section alignment
            w.U32(HeaderBytes); // file alignment
            for (int k = 0; k < 6; k++)
                w.U16(0);
            w.U32(0);
            w.U32((uint)image.Bytes.Length);
            w.U32(HeaderBytes);
            w.U32(0);
            w.U16(14); // Xbox
            w.U16(0);
            w.U32(0x100000); // stack, as elf2xex's default
            w.U32(0x100000);
            w.U32(0);
            w.U32(0);
            w.U32(0);
            w.U32(16);
            w.Bytes(new byte[16 * 8]);
            foreach (var run in sections)
            {
                string name = run.Type == Code ? ".text" : run.Type == ReadOnly ? ".rdata" : ".data";
                var nameBytes = new byte[8];
                Encoding.ASCII.GetBytes(name).CopyTo(nameBytes, 0);
                uint size = (uint)(run.End - run.Start);
                w.Bytes(nameBytes);
                w.U32(size);
                w.U32((uint)run.Start);
                w.U32(size);
                w.U32((uint)run.Start);
                w.U32(0);
                w.U32(0);
                w.U16(0);
                w.U16(0);
                w.U32(run.Type == Code ? 0x60000020u : run.Type == ReadOnly ? 0x40000040u : 0xC0000040u);
            }
            byte[] headers = w.ToArray();
            if (headers.Length > HeaderBytes)
                throw new Exception("nidll: the PE headers don't fit in their page");
            headers.CopyTo(image.Bytes, 0);
            return headers.Length;
        }

        static uint ExportTable(Image image, ref int headersEnd)
        {
            uint last = image.Exports.Keys.Max();
            var w = new Writer();
            foreach (uint magic in ExportMagic)
                w.U32(magic);
            for (int k = 0; k < 5; k++)
                w.U32(0);
            w.U32(image.Base >> 16);
            w.U32(last);
            w.U32(1);
            for (uint ordinal = 1; ordinal <= last; ordinal++)
                w.U32(image.Exports.TryGetValue(ordinal, out uint address) ? address - image.Base : 0);
            byte[] table = w.ToArray();
            int offset = (int)Align(headersEnd, 16);
            if (offset + table.Length > HeaderBytes)
                throw new Exception("nidll: the export table doesn't fit beside the PE headers");
            table.CopyTo(image.Bytes, offset);
            headersEnd = offset + table.Length;
            return image.Base + (uint)offset;
        }

        // One descriptor a page; each one's digest covers the next page and its descriptor, the security info's the
        // first's.
        static byte[] PageDescriptors(byte[] bytes, int[] types, out byte[] first)
        {
            var next = new byte[20];
            var digest = new Sha1();
            var descriptors = new byte[types.Length * DescriptorBytes];
            for (int page = types.Length - 1; page >= 0; page--)
            {
                int at = page * DescriptorBytes;
                Put32(descriptors, at, (uint)(1 << 4 | types[page]));
                next.CopyTo(descriptors, at + 4);
                digest.AppendData(bytes, page * (int)PageBytes, (int)PageBytes);
                digest.AppendData(descriptors, at, DescriptorBytes);
                next = digest.GetHashAndReset();
            }
            first = next;
            return descriptors;
        }

        // [data, zeros] blocks at 4 KB pages; the last block's zeros are left to the loader, which fills the rest.
        static List<(int Data, int Zeros)> CompressionBlocks(byte[] bytes)
        {
            var blocks = new List<(int Data, int Zeros)>();
            for (int offset = 0; offset < bytes.Length; offset += ZeroRunBytes)
            {
                bool zero = true;
                for (int k = 0; k < ZeroRunBytes && zero; k++)
                    zero = bytes[offset + k] == 0;
                if (zero && blocks.Count > 0)
                    blocks[^1] = (blocks[^1].Data, blocks[^1].Zeros + ZeroRunBytes);
                else if (blocks.Count > 0 && blocks[^1].Zeros == 0)
                    blocks[^1] = (blocks[^1].Data + ZeroRunBytes, 0);
                else
                    blocks.Add((ZeroRunBytes, 0));
            }
            blocks[^1] = (blocks[^1].Data, 0);
            return blocks;
        }

        static byte[] FileData(byte[] bytes, List<(int Data, int Zeros)> blocks)
        {
            var data = new MemoryStream();
            int offset = 0;
            foreach (var (count, zeros) in blocks)
            {
                data.Write(bytes, offset, count);
                offset += count + zeros;
            }
            return data.ToArray();
        }

        static long Align(long value, long alignment) => (value + alignment - 1) & ~(alignment - 1);
    }

    sealed class Writer
    {
        readonly MemoryStream stream = new MemoryStream();
        readonly bool little;
        public Writer(bool littleEndian = false) => little = littleEndian;
        public int Length => (int)stream.Length;
        public void Bytes(byte[] b) => stream.Write(b, 0, b.Length);
        public void U16(ushort v) => Bytes(little ? new[] { (byte)v, (byte)(v >> 8) } : new[] { (byte)(v >> 8), (byte)v });
        public void U32(uint v) => Bytes(little
            ? new[] { (byte)v, (byte)(v >> 8), (byte)(v >> 16), (byte)(v >> 24) }
            : new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v });
        public byte[] ToArray() => stream.ToArray();
    }
}
