using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography.X509Certificates;
using Microsoft.CodeAnalysis;
using Microsoft.Win32.SafeHandles;

namespace Sezryn.Analysis.Projects;

/// <summary>
/// Source generator icra olunan koddur. Yalnız Windows-un təsdiqlədiyi Microsoft və ya
/// .NET Foundation imzası olan, yaxud .NET quraşdırma qovluğundakı fayl yüklənir.
/// </summary>
static class Generators
{
    static readonly Dictionary<string, (List<ISourceGenerator> List, string? Problem)> Cache = new();
    static readonly object Gate = new();

    public static List<ISourceGenerator> Load(IEnumerable<string> files, List<string> missing)
    {
        var result = new List<ISourceGenerator>();
        lock (Gate)
        {
            // paketdəki nüsxə framework-dəkini əvəz edir
            foreach (var file in files.GroupBy(Path.GetFileName).Select(g => g.First()))
            {
                var key = SafePath.Stamp(file);
                if (!Cache.TryGetValue(key, out var entry)) Cache[key] = entry = LoadOne(file);
                result.AddRange(entry.List);
                if (entry.Problem != null) missing.Add(entry.Problem);
            }
        }
        return result;
    }

    static (List<ISourceGenerator>, string?) LoadOne(string file)
    {
        var none = new List<ISourceGenerator>();
        var name = Path.GetFileNameWithoutExtension(file);
        try
        {
            // yoxlama ilə yükləmə arasında faylı dəyişmək olmasın
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (!HasGenerator(stream)) return (none, null);
            if (!Trusted(file, stream.SafeFileHandle)) return (none, $"{name} generatoru imzasızdır, təhlükəsizlik üçün işə salınmadı");

            stream.Position = 0;
            var assembly = new VerifiedContext(Path.GetDirectoryName(file)!).LoadFromStream(stream);
            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException e) { types = e.Types.OfType<Type>().ToArray(); }

            foreach (var type in types)
            {
                if (type.IsAbstract || !type.GetCustomAttributesData().Any(a => a.AttributeType.Name == "GeneratorAttribute")) continue;
                switch (Activator.CreateInstance(type, true))
                {
                    case IIncrementalGenerator incremental: none.Add(incremental.AsSourceGenerator()); break;
                    case ISourceGenerator classic: none.Add(classic); break;
                }
            }
            return (none, null);
        }
        catch (Exception e)
        {
            return (none, $"{name} generatoru yüklənmədi: {e.Message}");
        }
    }

    static bool HasGenerator(Stream stream)
    {
        using var pe = new PEReader(stream, PEStreamOptions.LeaveOpen);
        if (!pe.HasMetadata) return false;
        var md = pe.GetMetadataReader();
        foreach (var handle in md.TypeDefinitions)
            foreach (var attribute in md.GetTypeDefinition(handle).GetCustomAttributes())
            {
                var constructor = md.GetCustomAttribute(attribute).Constructor;
                if (constructor.Kind != HandleKind.MemberReference) continue;
                var parent = md.GetMemberReference((MemberReferenceHandle)constructor).Parent;
                if (parent.Kind == HandleKind.TypeReference && md.GetString(md.GetTypeReference((TypeReferenceHandle)parent).Name) == "GeneratorAttribute") return true;
            }
        return false;
    }

    public static bool Trusted(string file, SafeFileHandle handle)
    {
        var packs = Path.Combine(ProjectFile.DotnetRoot, "packs") + "\\";
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + "\\";
        if (packs.StartsWith(programFiles, StringComparison.OrdinalIgnoreCase) && file.StartsWith(packs, StringComparison.OrdinalIgnoreCase)) return true;

        if (!Authenticode.IsValid(file, handle)) return false;
        try
        {
            // Authenticode imzasını oxuyur; X509CertificateLoader-də bunun əvəzi yoxdur
#pragma warning disable SYSLIB0057
            using var certificate = new X509Certificate2(X509Certificate.CreateFromSignedFile(file));
#pragma warning restore SYSLIB0057
            foreach (var part in certificate.SubjectName.EnumerateRelativeDistinguishedNames())
            {
                if (part.HasMultipleElements || part.GetSingleElementType().Value != "2.5.4.10") continue;   // O=
                var organization = part.GetSingleElementValue() ?? "";
                return organization is "Microsoft Corporation" or ".NET Foundation" || organization.EndsWith("(.NET Foundation)");
            }
        }
        catch (System.Security.Cryptography.CryptographicException) { }
        return false;
    }

    sealed class VerifiedContext : AssemblyLoadContext
    {
        readonly string _dir;
        public VerifiedContext(string dir) => _dir = dir;

        protected override Assembly? Load(AssemblyName name)
        {
            // Roslyn və runtime proqramın özündən gəlməlidir
            if (name.Name is not { } simple || simple.StartsWith("Microsoft.CodeAnalysis") || simple is "netstandard" or "System.Collections.Immutable") return null;
            var file = Path.Combine(_dir, simple + ".dll");
            if (!File.Exists(file)) return null;
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Trusted(file, stream.SafeFileHandle) ? LoadFromStream(stream) : null;
        }
    }

    static class Authenticode
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct FileInfoData
        {
            public uint Size;
            [MarshalAs(UnmanagedType.LPWStr)] public string Path;
            public IntPtr File, Subject;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct TrustData
        {
            public uint Size;
            public IntPtr Policy, Sip;
            public uint UiChoice, Revocation, UnionChoice;
            public IntPtr FileInfo;
            public uint StateAction;
            public IntPtr State, Url;
            public uint Flags, UiContext;
            public IntPtr SignatureSettings;
        }

        [DllImport("wintrust.dll")]
        static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);

        public static bool IsValid(string path, SafeFileHandle handle)
        {
            var info = new FileInfoData { Size = (uint)Marshal.SizeOf<FileInfoData>(), Path = path, File = handle.DangerousGetHandle() };
            var pointer = Marshal.AllocHGlobal(Marshal.SizeOf<FileInfoData>());
            try
            {
                Marshal.StructureToPtr(info, pointer, false);
                var data = new TrustData
                {
                    Size = (uint)Marshal.SizeOf<TrustData>(),
                    UiChoice = 2,       // pəncərəsiz
                    UnionChoice = 1,    // fayl
                    FileInfo = pointer,
                    Flags = 0x1010,     // yalnız keş, internetə çıxmır
                };
                var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
                return WinVerifyTrust(new IntPtr(-1), ref action, ref data) == 0;
            }
            finally
            {
                Marshal.DestroyStructure<FileInfoData>(pointer);
                Marshal.FreeHGlobal(pointer);
            }
        }
    }
}
