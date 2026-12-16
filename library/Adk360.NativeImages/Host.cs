// What NativeImages needs of the title's host (dotnet-runtime-xenon src/mono/xsdk/tests/host.c): the app's folder and the
// host's "__Internal" functions. In a file of their own so that tests/NativeImagesCheck has others in their place on a PC.
using System.Runtime.InteropServices;

namespace Adk360
{
    internal static class Host
    {
        // The app's folder, as managed code takes paths on the console.
        public const string Game = "/game:/";

        // Ends this run and starts the title again; returns only when it can't.
        public static int Restart() => xsdk_host_restart();

        // Loads and registers an image, at a path such as game:\aot\X.ni.dll: 0, or the status that kept it out.
        public static int Load(string path) => xsdk_host_ni_load(path);

        // The files of game:\ni.txt that didn't load at the start, a line each, with a zero at the end: gives the bytes
        // they take, and fills as much of buffer. Below 0: the host's runtime has no AOT compiler.
        public static int Missing(byte[] buffer) => xsdk_host_ni_missing(buffer, buffer.Length);

        [DllImport("__Internal")] static extern int xsdk_host_restart();
        [DllImport("__Internal")] static extern int xsdk_host_ni_load(string path);
        [DllImport("__Internal")] static extern int xsdk_host_ni_missing(byte[] buffer, int bufferBytes);
    }
}
