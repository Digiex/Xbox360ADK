// Run on the console: PASS when the app (its own file renamed) started, and an assembly whose file was renamed
// (System.Runtime.Serialization.Formatters) loads by its name.
using System;
using System.Reflection;
using System.Runtime.Serialization;

public static class Program
{
    public static int Main()
    {
        Console.WriteLine($"app: {typeof(Program).Assembly.GetName().Name} from {typeof(Program).Assembly.Location}");
        Assembly formatters = typeof(ObjectManager).Assembly;
        Console.WriteLine($"ObjectManager: {formatters.GetName().Name} from {formatters.Location}");
        var manager = new ObjectManager(null, new StreamingContext(StreamingContextStates.All));
        manager.RegisterObject("registered", 1);
        bool ok = formatters.GetName().Name == "System.Runtime.Serialization.Formatters" && manager.GetObject(1) as string == "registered";
        Console.WriteLine(ok ? "PASS" : "FAIL");
        return ok ? 0 : 1;
    }
}
