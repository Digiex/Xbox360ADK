// nativecalls <library> <assembly>...: the native library's entry points the assemblies can call, a line each.
//
// A title links a native library statically (Skia, HarfBuzz) with a table of its entry points for the runtime's
// P/Invoke lookup, and the table keeps every function it names in the XEX. SkiaSharp declares a DllImport for nearly
// all of Skia's C API while an app draws with a part of it, so the table is made from what can be called: a method
// walk over the IL, from every method of the assemblies that don't import from the library (the app, Avalonia), and in
// those that do (SkiaSharp), from their virtual methods and static constructors, through the methods each one calls.
// A call through another assembly resolves by type, name and parameter count, so overloads count together. What the
// walk can't see (reflection over a library's own P/Invoke methods) isn't kept; such a call fails with
// EntryPointNotFoundException, and tools\Aot-XboxApp.ps1 -KeepNative links every entry point instead.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

static class NativeCalls
{
    sealed class Assembly
    {
        public PEReader Pe;
        public MetadataReader Metadata;
        public bool Imports;
    }

    record struct Method(Assembly Assembly, MethodDefinitionHandle Handle);

    static readonly OperandType?[] oneByte = new OperandType?[256], twoByte = new OperandType?[256];

    static NativeCalls()
    {
        foreach (FieldInfo field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            var code = (OpCode)field.GetValue(null);
            ushort value = (ushort)code.Value;
            if (code.Size == 1)
                oneByte[value] = code.OperandType;
            else
                twoByte[value & 0xFF] = code.OperandType;
        }
    }

    public static IEnumerable<string> Find(string library, IEnumerable<string> paths)
    {
        var assemblies = new List<Assembly>();
        foreach (string path in paths)
        {
            var pe = new PEReader(File.OpenRead(path));
            if (!pe.HasMetadata)
            {
                pe.Dispose();
                continue;
            }
            MetadataReader metadata = pe.GetMetadataReader();
            bool imports = Enumerable.Range(1, metadata.GetTableRowCount(TableIndex.ModuleRef)).Any(row =>
                string.Equals(metadata.GetString(metadata.GetModuleReference(MetadataTokens.ModuleReferenceHandle(row)).Name),
                    library, StringComparison.OrdinalIgnoreCase));
            assemblies.Add(new Assembly { Pe = pe, Metadata = metadata, Imports = imports });
        }

        // Methods by "type::name/parameters", for calls into another assembly.
        var byKey = new Dictionary<string, List<Method>>();
        foreach (Assembly assembly in assemblies.Where(a => a.Imports))
            foreach (MethodDefinitionHandle handle in assembly.Metadata.MethodDefinitions)
            {
                string key = Key(assembly.Metadata, handle);
                if (!byKey.TryGetValue(key, out var list))
                    byKey[key] = list = new List<Method>();
                list.Add(new Method(assembly, handle));
            }

        var live = new HashSet<Method>();
        var pending = new Queue<Method>();
        var found = new SortedSet<string>(StringComparer.Ordinal);
        void Reach(Method method)
        {
            if (!live.Add(method))
                return;
            MethodDefinition definition = method.Assembly.Metadata.GetMethodDefinition(method.Handle);
            if ((definition.Attributes & MethodAttributes.PinvokeImpl) != 0)
            {
                MethodImport import = definition.GetImport();
                MetadataReader metadata = method.Assembly.Metadata;
                string module = metadata.GetString(metadata.GetModuleReference(import.Module).Name);
                if (string.Equals(module, library, StringComparison.OrdinalIgnoreCase))
                    found.Add(metadata.GetString(import.Name.IsNil ? definition.Name : import.Name));
                return;
            }
            pending.Enqueue(method);
        }

        foreach (Assembly assembly in assemblies)
            foreach (MethodDefinitionHandle handle in assembly.Metadata.MethodDefinitions)
            {
                MethodDefinition definition = assembly.Metadata.GetMethodDefinition(handle);
                if (!assembly.Imports || (definition.Attributes & MethodAttributes.Virtual) != 0 ||
                    assembly.Metadata.GetString(definition.Name) == ".cctor")
                    Reach(new Method(assembly, handle));
            }

        while (pending.Count > 0)
        {
            Method method = pending.Dequeue();
            MetadataReader metadata = method.Assembly.Metadata;
            MethodDefinition definition = metadata.GetMethodDefinition(method.Handle);
            if (definition.RelativeVirtualAddress == 0)
                continue;
            BlobReader il = method.Assembly.Pe.GetMethodBody(definition.RelativeVirtualAddress).GetILReader();
            while (il.RemainingBytes > 0)
            {
                byte first = il.ReadByte();
                OperandType? operand = first == 0xFE ? twoByte[il.ReadByte()] : oneByte[first];
                switch (operand)
                {
                    case OperandType.InlineMethod:
                    case OperandType.InlineTok:
                        foreach (Method callee in Resolve(method.Assembly, MetadataTokens.EntityHandle(il.ReadInt32()), byKey))
                            Reach(callee);
                        break;
                    case OperandType.InlineSwitch:
                    {
                        int targets = il.ReadInt32();
                        il.Offset += 4 * targets;
                        break;
                    }
                    case OperandType.InlineI8:
                    case OperandType.InlineR:
                        il.Offset += 8;
                        break;
                    case OperandType.InlineBrTarget:
                    case OperandType.InlineField:
                    case OperandType.InlineI:
                    case OperandType.InlineSig:
                    case OperandType.InlineString:
                    case OperandType.InlineType:
                    case OperandType.ShortInlineR:
                        il.Offset += 4;
                        break;
                    case OperandType.InlineVar:
                        il.Offset += 2;
                        break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar:
                        il.Offset += 1;
                        break;
                    case OperandType.InlineNone:
                        break;
                    default:
                        throw new InvalidOperationException($"unknown IL opcode 0x{first:X2} in {Key(metadata, method.Handle)}");
                }
            }
        }
        foreach (Assembly assembly in assemblies)
            assembly.Pe.Dispose();
        return found;
    }

    static IEnumerable<Method> Resolve(Assembly from, EntityHandle token, Dictionary<string, List<Method>> byKey)
    {
        MetadataReader metadata = from.Metadata;
        if (token.Kind == HandleKind.MethodSpecification)
            token = metadata.GetMethodSpecification((MethodSpecificationHandle)token).Method;
        if (token.Kind == HandleKind.MethodDefinition)
        {
            // A library's own methods, by handle; another's (the app's) are all live already.
            if (from.Imports)
                return new[] { new Method(from, (MethodDefinitionHandle)token) };
            return Array.Empty<Method>();
        }
        if (token.Kind != HandleKind.MemberReference)
            return Array.Empty<Method>();
        MemberReference member = metadata.GetMemberReference((MemberReferenceHandle)token);
        if (member.GetKind() != MemberReferenceKind.Method)
            return Array.Empty<Method>();
        string type = member.Parent.Kind switch
        {
            HandleKind.TypeReference or HandleKind.TypeDefinition or HandleKind.TypeSpecification => TypeName(metadata, member.Parent),
            HandleKind.MethodDefinition => TypeName(metadata, metadata.GetMethodDefinition((MethodDefinitionHandle)member.Parent).GetDeclaringType()),
            _ => null,
        };
        if (type == null)
            return Array.Empty<Method>();
        string key = $"{type}::{metadata.GetString(member.Name)}/{Parameters(metadata.GetBlobReader(member.Signature))}";
        return byKey.TryGetValue(key, out var methods) ? methods : Array.Empty<Method>();
    }

    static string Key(MetadataReader metadata, MethodDefinitionHandle handle)
    {
        MethodDefinition definition = metadata.GetMethodDefinition(handle);
        return $"{TypeName(metadata, definition.GetDeclaringType())}::{metadata.GetString(definition.Name)}/{Parameters(metadata.GetBlobReader(definition.Signature))}";
    }

    static int Parameters(BlobReader signature)
    {
        SignatureHeader header = signature.ReadSignatureHeader();
        if (header.IsGeneric)
            signature.ReadCompressedInteger();
        return signature.ReadCompressedInteger();
    }

    static string TypeName(MetadataReader metadata, EntityHandle handle)
    {
        switch (handle.Kind)
        {
            case HandleKind.TypeDefinition:
            {
                TypeDefinition type = metadata.GetTypeDefinition((TypeDefinitionHandle)handle);
                TypeDefinitionHandle outer = type.GetDeclaringType();
                return outer.IsNil
                    ? Join(metadata.GetString(type.Namespace), metadata.GetString(type.Name))
                    : TypeName(metadata, outer) + "/" + metadata.GetString(type.Name);
            }
            case HandleKind.TypeReference:
            {
                TypeReference type = metadata.GetTypeReference((TypeReferenceHandle)handle);
                return type.ResolutionScope.Kind == HandleKind.TypeReference
                    ? TypeName(metadata, type.ResolutionScope) + "/" + metadata.GetString(type.Name)
                    : Join(metadata.GetString(type.Namespace), metadata.GetString(type.Name));
            }
            case HandleKind.TypeSpecification:
            {
                // A generic type's instance: its definition's name.
                BlobReader blob = metadata.GetBlobReader(metadata.GetTypeSpecification((TypeSpecificationHandle)handle).Signature);
                if (blob.ReadByte() != (byte)SignatureTypeCode.GenericTypeInstance)
                    return null;
                blob.ReadByte();
                return TypeName(metadata, blob.ReadTypeHandle());
            }
            default:
                return null;
        }
    }

    static string Join(string ns, string name) => ns.Length == 0 ? name : ns + "." + name;
}
