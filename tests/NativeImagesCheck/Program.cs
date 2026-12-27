// Adk360.NativeImages' checks, on the PC: dotnet run --project tests/NativeImagesCheck -- <image.s>
//
// The image.s is any of the AOT compiler's outputs, a small one (%LOCALAPPDATA%\Adk360\aot-images has them). It stands for
// the compiled plugins: the checks are of the files, the ranges and the hashes, not of the code. The folder game stands for
// the console's, and Host below for host.c. PASS or FAIL a line; the exit code is the number that failed.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Adk360;

namespace Adk360
{
    internal static class Host
    {
        public const string Game = "game/";

        // What the host was asked to do, and how it answers.
        public static string Job;
        public static readonly List<string> Loads = new List<string>();
        public static int LoadStatus;
        public static Func<byte[], int> MissingAnswer = _ => 1;

        public static int Restart()
        {
            Job = File.ReadAllText(Game + "aot/job.txt");
            return -1;
        }

        // As XexLoadImage: it takes a whole XEX only.
        public static int Load(string path)
        {
            Loads.Add(path);
            byte[] xex = File.ReadAllBytes(path.Replace(@"game:\", Game).Replace('\\', '/'));
            return LoadStatus != 0 ? LoadStatus : xex.Length > 4 && xex[0] == 'X' && xex[3] == '2' ? 0 : unchecked((int)0xC000007B);
        }

        public static int Missing(byte[] buffer) => MissingAnswer(buffer);
    }
}

static class Program
{
    const string Aot = Host.Game + "aot/";
    static string source;
    static int failed;

    static void Check(string name, bool passed)
    {
        Console.WriteLine($"{(passed ? "PASS" : "FAIL")} {name}");
        failed += passed ? 0 : 1;
    }

    static bool Throws<T>(Action action) where T : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (T)
        {
            return true;
        }
    }

    // A new start of the app: what the class keeps for a run goes.
    static void NewRun()
    {
        const System.Reflection.BindingFlags Statics = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        foreach (string field in new[] { "appRanges", "builtAgainst", "missingAppImages" })
            typeof(NativeImages).GetField(field, Statics).SetValue(null, null);
        ((System.Collections.IDictionary)typeof(NativeImages).GetField("loaded", Statics).GetValue(null)).Clear();
        Host.Loads.Clear();
        Host.LoadStatus = 0;
    }

    // The compile run: an output for each of the names.
    static void Compile(params string[] names)
    {
        Throws<IOException>(() => NativeImages.CompileAndRestart(names));
        foreach (string name in names)
            File.Copy(source, Aot + name + ".s", true);
        NewRun();
    }

    static string[] Images() => File.Exists(Aot + "images.txt") ? File.ReadAllLines(Aot + "images.txt") : Array.Empty<string>();

    static (uint Base, uint End) Range(string name)
    {
        string[] fields = Images().Single(l => l.StartsWith(name + ".ni.dll ")).Split(' ');
        return (Convert.ToUInt32(fields[1], 16), Convert.ToUInt32(fields[2], 16));
    }

    static bool Gone(string name) =>
        !File.Exists(Aot + name + ".s") && !File.Exists(Aot + name + ".hash") && !File.Exists(Aot + name + ".ni.dll") && !Images().Any(l => l.StartsWith(name));

    static int Main(string[] args)
    {
        source = Path.GetFullPath(args[0]);
        string folder = Directory.CreateTempSubdirectory("adk360-native-images").FullName;
        Environment.CurrentDirectory = folder;
        Directory.CreateDirectory("game");
        foreach (string name in new[] { "One", "Two", "Three" })
            File.WriteAllText($"game/{name}.dll", name);
        File.WriteAllText("game/mvids.txt", "aot-runtime 1\r\nSystem.Private.CoreLib 2\r\n");
        File.WriteAllText("game/ni.txt", "App.ni.dll 88F00000 89020000\r\n");

        Check("nothing compiled", !NativeImages.Load("One") && Host.Loads.Count == 0);
        Check("no assembly", Throws<FileNotFoundException>(() => NativeImages.CompileAndRestart("None")));
        Check("no names", Throws<ArgumentException>(() => NativeImages.CompileAndRestart(Array.Empty<string>())));

        Check("the job of several", Throws<IOException>(() => NativeImages.CompileAndRestart(new[] { "One", "None", "Two", "one" }, "Compiling\r\ntwo ")) &&
            Host.Job == "--aot=static,asmonly,hybrid\nOne\nTwo\nenv:MONO_XSDK_AOT_INSTANCES=calls\nenv:MONO_XSDK_AOT_INSTANCE_DEPTH=3\nmessage:Compiling two\n");
        Check("no restart leaves no job", !File.Exists(Aot + "job.txt") && !File.Exists(Aot + "compile.raw"));
        Check("no output yet", !NativeImages.Load("One"));

        // The picture.
        byte[] picture = NativeImages.PackCompileScreen(new uint[] { 0xFF112233, 0x00FFFFFF, 0x80FF0000 }, 3, 1);
        Check("the picture's bytes", Convert.ToHexString(picture) == "0000000300000001" + "00112233" + "00000000" + "00800000");
        NativeImages.CompileScreen = picture;
        Throws<IOException>(() => NativeImages.CompileAndRestart("One"));
        Check("the picture beside the job", File.ReadAllBytes(Aot + "compile.raw").SequenceEqual(picture));
        Check("a bad picture", Throws<ArgumentException>(() => NativeImages.CompileScreen = new byte[9]) &&
            Throws<ArgumentException>(() => NativeImages.PackCompileScreen(new uint[3], 2, 1)) && NativeImages.CompileScreen == picture);
        NativeImages.CompileScreen = null;
        Throws<IOException>(() => NativeImages.CompileAndRestart("One"));
        Check("no picture any more", !File.Exists(Aot + "compile.raw"));

        // Images made, at ranges past the app's and each other's, and found again.
        Compile("One", "Two", "Three");
        Check("images written", NativeImages.Load("One") && NativeImages.Load("Two") && NativeImages.Load("Three"));
        Check("their ranges", Range("One").Base == 0x89020000 && Range("Two").Base == Range("One").End && Range("Three").Base == Range("Two").End);
        Check("nothing unfinished", !File.Exists(Aot + "unfinished.tmp"));
        DateTime written = File.GetLastWriteTimeUtc(Aot + "Two.ni.dll");
        Host.Loads.Clear();
        Check("loaded once a run", NativeImages.Load("Two") && Host.Loads.Count == 0);
        NewRun();
        Check("loaded as it is the next run", NativeImages.Load("Two") && Host.Loads.Count == 1 && File.GetLastWriteTimeUtc(Aot + "Two.ni.dll") == written);

        // Stale ones.
        NewRun();
        File.WriteAllText("game/mvids.txt", "aot-runtime 1\r\nSystem.Private.CoreLib 3\r\n");
        Check("another framework", !NativeImages.Load("One") && Host.Loads.Count == 0);
        File.WriteAllText("game/mvids.txt", "aot-runtime 1\r\nSystem.Private.CoreLib 2\r\n");
        NewRun();
        Check("the same again", NativeImages.Load("One"));
        File.WriteAllText("game/One.dll", "One changed");
        Check("another assembly", !NativeImages.Load("One"));
        File.WriteAllText("game/One.dll", "One");
        string whole = File.ReadAllText(Aot + "Two.hash");
        File.WriteAllText(Aot + "Two.hash", whole.Split('\n')[0]);
        NewRun();
        Check("a hash of the older format", !NativeImages.Load("Two"));
        File.WriteAllText(Aot + "Two.hash", whole);

        // Lost and broken ones.
        var two = Range("Two");
        File.Delete(Aot + "Two.ni.dll");
        NewRun();
        Check("a lost image is written again", NativeImages.Load("Two") && Range("Two") == two);
        byte[] image = File.ReadAllBytes(Aot + "Two.ni.dll");
        File.WriteAllBytes(Aot + "Two.ni.dll", image.AsSpan(0, 1000).ToArray());
        NewRun();
        Check("a cut image is written again", NativeImages.Load("Two") && File.ReadAllBytes(Aot + "Two.ni.dll").SequenceEqual(image));
        File.WriteAllBytes(Aot + "Two.ni.dll", new byte[image.Length]);
        NewRun();
        Check("a blank image is written again", NativeImages.Load("Two") && File.ReadAllBytes(Aot + "Two.ni.dll").SequenceEqual(image));
        File.WriteAllText(Aot + "Two.ni.dll", "");
        File.WriteAllText(Aot + "Two.s", File.ReadAllText(source).Substring(0, 5000));
        NewRun();
        Check("a cut image and cut output", !NativeImages.Load("Two") && Gone("Two") && File.Exists("game/Two.dll"));
        Compile("Two");
        File.WriteAllText(Aot + "Two.s", "\tnonsense 1, 2\nmem_end:\n");
        Check("output that isn't assembly", !NativeImages.Load("Two") && Gone("Two"));
        Compile("Two");
        File.WriteAllText(Aot + "Two.s", "");
        Check("empty output", !NativeImages.Load("Two") && Gone("Two"));
        Compile("Two");
        Host.LoadStatus = -1;
        Check("an image the console doesn't take", !NativeImages.Load("Two") && Gone("Two"));
        Check("no images.txt line left", Images().Length == 2);
        File.WriteAllText(Aot + "images.txt", "One.ni.dll 8902");
        NewRun();
        Check("images.txt cut short", NativeImages.Load("One") && Images().Length == 1);

        // Ranges used again.
        NewRun();
        Compile("One", "Two", "Three");
        Check("three again", NativeImages.Load("One") && NativeImages.Load("Two") && NativeImages.Load("Three"));
        two = Range("Two");
        NativeImages.Remove("Two");
        Check("removed", Gone("Two") && Images().Length == 2);
        NativeImages.Remove("Two");
        NativeImages.Remove("None");
        Compile("Two");
        Check("its range used again", NativeImages.Load("Two") && Range("Two") == two);
        // One of them loaded in this run still holds its range when its files go.
        NativeImages.Remove("Two");
        File.Copy("game/Two.dll", "game/Four.dll");
        Throws<IOException>(() => NativeImages.CompileAndRestart("Four"));
        File.Copy(source, Aot + "Four.s", true);
        Check("a range still loaded isn't", NativeImages.Load("Four") && Range("Four").Base == Range("Three").End);
        // A gap too small for it.
        NewRun();
        File.WriteAllText(Aot + "images.txt", "Two.ni.dll 89030000 8B000000 1\n");
        NativeImages.Load("Four");
        Check("a gap too small is passed over", Range("Four").Base == 0x8B000000);
        NewRun();
        File.WriteAllText(Aot + "images.txt", "Two.ni.dll 89030000 8BFF0000 1\n");
        Check("no room", !NativeImages.Load("Four") && File.Exists(Aot + "Four.s"));

        // Pruning.
        NewRun();
        File.Delete(Aot + "images.txt");
        Compile("One", "Two", "Three");
        NativeImages.Load("One");
        NativeImages.Load("Two");
        NativeImages.Load("Three");
        File.WriteAllText(Aot + "job.s", "");
        File.WriteAllText(Aot + "One.tried", "");
        File.Delete(Aot + "Three.ni.dll");
        NativeImages.Prune(new[] { "two", "Three" });
        Check("pruned", Gone("One") && Gone("Four") && File.Exists(Aot + "Two.ni.dll") && File.Exists(Aot + "Three.s") &&
            Images().Length == 1 && Images()[0].StartsWith("Two.ni.dll ") && !File.Exists(Aot + "job.s") && File.Exists(Aot + "One.tried"));
        NewRun();
        Check("what's kept still loads", NativeImages.Load("Two") && NativeImages.Load("Three"));

        // The app's own images, left to the console by its build.
        NewRun();
        Host.Job = null;
        NativeImages.CompilePending();
        Check("nothing pending, nothing asked", Host.Job == null);
        File.WriteAllText("game/ni.txt", "Avalonia.Base.ni.dll 84010000 84AD0000\r\n");
        File.WriteAllText("game/aot-pending.txt", "Four\r\nAvalonia.Base\r\nNone\r\n");
        NativeImages.CompilePending("Getting ready");
        Check("the pending one compiles", Host.Job == "--aot=static,asmonly,hybrid\nFour\nenv:MONO_XSDK_AOT_INSTANCES=calls\nenv:MONO_XSDK_AOT_INSTANCE_DEPTH=3\nmessage:Getting ready\n");
        NewRun();
        Host.Job = null;
        NativeImages.CompilePending();
        Check("asked once", Host.Job == null && !File.Exists("game/Four.ni.dll"));
        File.Copy(source, Aot + "Four.s", true);
        NativeImages.CompilePending();
        string[] list = File.ReadAllLines("game/ni.txt");
        Check("its image beside the title, in ni.txt", Host.Job == null && Host.Loads.Count == 0 && File.Exists("game/Four.ni.dll") && list.Length == 2 &&
            list[0] == "Avalonia.Base.ni.dll 84010000 84AD0000" && list[1].StartsWith("Four.ni.dll 89") && Gone("Four") && File.Exists(Aot + "Four.asked"));
        NewRun();
        NativeImages.CompilePending();
        Check("nothing more to do", Host.Job == null && File.ReadAllLines("game/ni.txt").Length == 2);
        uint fourBase = Convert.ToUInt32(list[1].Split(' ')[1], 16), fourEnd = Convert.ToUInt32(list[1].Split(' ')[2], 16);
        Check("a plugin's image keeps clear of it", NativeImages.Load("Two") && (Range("Two").Base >= fourEnd || Range("Two").End <= fourBase));
        // The same build copied over the app's folder: its ni.txt again, the image here still beside the title.
        NewRun();
        File.WriteAllText("game/ni.txt", "Avalonia.Base.ni.dll 84010000 84AD0000\r\n");
        NativeImages.CompilePending();
        Check("listed again after the same files", Host.Job == null && File.ReadAllLines("game/ni.txt").Length == 2 &&
            File.ReadAllLines("game/ni.txt")[1] == list[1]);
        // A build whose own images take its place: it goes, and compiles again.
        NewRun();
        File.WriteAllText("game/ni.txt", $"Avalonia.Base.ni.dll 84010000 84AD0000\r\nBig.ni.dll {fourBase:X8} {fourEnd + 0x10000:X8}\r\n");
        NativeImages.CompilePending();
        Check("compiled again where its place is taken", Host.Job != null && Host.Job.Contains("\nFour\n") && !File.Exists("game/Four.ni.dll"));
        NewRun();
        Host.Job = null;
        File.Copy(source, Aot + "Four.s", true);
        NativeImages.CompilePending();
        Check("and written clear of it", Host.Job == null && File.ReadAllLines("game/ni.txt").Length == 3 &&
            Convert.ToUInt32(File.ReadAllLines("game/ni.txt")[2].Split(' ')[1], 16) >= fourEnd + 0x10000);
        // The app updated: its build's ni.txt again, and another Four.
        NewRun();
        File.WriteAllText("game/ni.txt", "Avalonia.Base.ni.dll 84010000 84AD0000\r\n");
        File.WriteAllText("game/Four.dll", "Four, the next");
        NativeImages.CompilePending();
        Check("compiled again after an update", Host.Job != null && Host.Job.Contains("\nFour\n"));
        File.Delete("game/aot-pending.txt");
        File.WriteAllText("game/ni.txt", "");
        NewRun();

        // The host's answers.
        Check("no images missing", NativeImages.MissingAppImages.Count == 0);
        NewRun();
        Host.MissingAnswer = buffer =>
        {
            byte[] text = System.Text.Encoding.ASCII.GetBytes("Avalonia.Base.ni.dll\nSystem.Linq.ni.dll\n\0");
            text.AsSpan(0, Math.Min(text.Length, buffer.Length)).CopyTo(buffer);
            return text.Length;
        };
        Check("images missing", NativeImages.MissingAppImages.SequenceEqual(new[] { "Avalonia.Base", "System.Linq" }));
        NewRun();
        Host.MissingAnswer = _ => -1;
        Check("a host with no compiler", !NativeImages.Load("Two") && File.Exists(Aot + "Two.ni.dll") &&
            NativeImages.MissingAppImages.Count == 0 && Throws<NotSupportedException>(() => NativeImages.CompileAndRestart("Two")));
        NewRun();
        Host.MissingAnswer = _ => throw new EntryPointNotFoundException();
        Check("an older host", !NativeImages.Load("Two") && NativeImages.MissingAppImages.Count == 0 &&
            Throws<NotSupportedException>(() => NativeImages.CompileAndRestart("Two")) && File.Exists(Aot + "Two.s"));

        Environment.CurrentDirectory = Path.GetTempPath();
        Directory.Delete(folder, true);
        Console.WriteLine($"{failed} failed");
        return failed;
    }
}
