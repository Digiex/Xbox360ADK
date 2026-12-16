// Lets the platform use Avalonia.Skia's internal ISkiaGpu (XsdkGpu.cs): the compiler is given a copy of Avalonia.Skia
// with it made public (msbuild/Adk360.targets), and Mono honours this attribute at run time.
using System;

[assembly: System.Runtime.CompilerServices.IgnoresAccessChecksTo("Avalonia.Skia")]
// The check of the input and the fonts on a PC (tests/InputCheck).
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("InputCheck")]

namespace System.Runtime.CompilerServices
{
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
    sealed class IgnoresAccessChecksToAttribute : Attribute
    {
        public IgnoresAccessChecksToAttribute(string assemblyName) => AssemblyName = assemblyName;
        public string AssemblyName { get; }
    }
}
