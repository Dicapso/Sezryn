using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using Microsoft.CodeAnalysis;

namespace Sezryn.Analysis.Projects;

/// <summary>Framework, NuGet (project.assets.json) və DLL istinadlarını tapır. Heç nə endirmir.</summary>
sealed class ReferenceResolver
{
    static readonly ConcurrentDictionary<string, (string Stamp, Version Version, MetadataReference Reference)> Cache = new(StringComparer.OrdinalIgnoreCase);

    readonly ProjectFile _p;
    readonly Dictionary<string, (Version Version, MetadataReference Reference)> _refs = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Missing { get; } = new();
    public List<string> Analyzers { get; } = new();
    public IEnumerable<MetadataReference> References => _refs.Values.Select(v => v.Reference);

    public ReferenceResolver(ProjectFile project) => _p = project;

    public static string AssetsFile(ProjectFile p) =>
        Path.Combine(SafePath.Local(p.Dir, p.Get("BaseIntermediateOutputPath")) ?? Path.Combine(p.Dir, "obj"), "project.assets.json");

    public ReferenceResolver Resolve()
    {
        var frameworks = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Microsoft.NETCore.App" };
        if (_p.IsWeb) frameworks.Add("Microsoft.AspNetCore.App");
        if (_p.Flag("UseWPF") || _p.Flag("UseWindowsForms")) frameworks.Add("Microsoft.WindowsDesktop.App");
        foreach (var f in _p.Items("FrameworkReference")) frameworks.Add(f.Include.Replace(".WPF", "").Replace(".WindowsForms", ""));

        try { Packages(frameworks); }
        catch (Exception e) when (e is JsonException or IOException or KeyNotFoundException or InvalidOperationException)
        {
            Missing.Add("project.assets.json oxunmadı, dotnet restore edin");
        }

        if (_p.IsNetFx) NetFramework();
        else if (_p.Tfm.StartsWith("netstandard")) Pack("NETStandard.Library", 2);
        else if (_p.Tfm.StartsWith("net") && int.TryParse(_p.Tfm[3..].Split('.', '-')[0], out var major))
            foreach (var name in frameworks.OrderBy(n => n == "Microsoft.NETCore.App" ? 0 : 1)) Pack(name, major);
        else Missing.Add(_p.Tfm.Length == 0 ? "TargetFramework göstərilməyib" : $"{_p.Tfm} dəstəklənmir");

        Files();
        return this;
    }

    void Add(string file)
    {
        try
        {
            var stamp = SafePath.Stamp(file);
            if (!Cache.TryGetValue(file, out var entry) || entry.Stamp != stamp)
            {
                // CreateFromFile faylı kilidləyir və istifadəçinin build-ini pozur
                var bytes = File.ReadAllBytes(file);
                var version = System.Reflection.AssemblyName.GetAssemblyName(file).Version ?? new Version();
                entry = (stamp, version, MetadataReference.CreateFromImage(bytes, filePath: file));
                Cache[file] = entry;
            }
            var name = Path.GetFileNameWithoutExtension(file);
            if (!_refs.TryGetValue(name, out var old) || entry.Version >= old.Version) _refs[name] = (entry.Version, entry.Reference);
        }
        catch (BadImageFormatException) { }   // native DLL
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Missing.Add($"{Path.GetFileName(file)} oxunmadı");
        }
    }

    void Packages(HashSet<string> frameworks)
    {
        var wanted = _p.Items("PackageReference");
        var file = AssetsFile(_p);
        if (SafePath.Local(_p.Dir, file) == null || !File.Exists(file))
        {
            if (wanted.Count > 0) Missing.Add("NuGet paketləri bərpa olunmayıb, dotnet restore edin");
            return;
        }

        using var doc = JsonDocument.Parse(File.ReadAllBytes(file));
        var root = doc.RootElement;
        var targets = root.GetProperty("targets").EnumerateObject().Where(t => !t.Name.Contains('/')).ToList();
        var target = targets.FirstOrDefault(t => t.Name.StartsWith(_p.Tfm, StringComparison.OrdinalIgnoreCase));
        if (target.Value.ValueKind != JsonValueKind.Object) target = targets.Count == 1 ? targets[0] : target;
        if (target.Value.ValueKind != JsonValueKind.Object)
        {
            if (wanted.Count > 0) Missing.Add("NuGet məlumatı köhnədir, dotnet restore edin");
            return;
        }

        var libraries = root.GetProperty("libraries");
        var folders = root.GetProperty("packageFolders").EnumerateObject().Select(f => SafePath.Local(_p.Dir, f.Name)).OfType<string>().ToList();
        var restored = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var library in target.Value.EnumerateObject())
        {
            if (library.Value.TryGetProperty("frameworkReferences", out var extra))
                foreach (var f in extra.EnumerateArray()) frameworks.Add(f.GetString()!.Replace(".WPF", "").Replace(".WindowsForms", ""));
            if (library.Value.GetProperty("type").GetString() != "package") continue;

            var id = library.Name.Split('/')[0];
            restored.Add(id);
            var info = libraries.GetProperty(library.Name);
            var relative = info.GetProperty("path").GetString()!;
            var dir = folders.Select(f => SafePath.Local(f, relative)).FirstOrDefault(d => d != null && Directory.Exists(d));
            if (dir == null) { Missing.Add($"{library.Name} paketi diskdə yoxdur, dotnet restore edin"); continue; }

            if (library.Value.TryGetProperty("compile", out var compile))
                foreach (var item in compile.EnumerateObject())
                    if (item.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && SafePath.Local(dir, item.Name) is { } dll) Add(dll);

            // ən uyğun roslynX.Y qovluğu
            var candidates = info.GetProperty("files").EnumerateArray().Select(f => f.GetString()!)
                .Where(f => f.StartsWith("analyzers/") && f.EndsWith(".dll") && !f.EndsWith(".resources.dll") && !f.Contains("/vb/"))
                .Select(f => (Path: f, Roslyn: RoslynVersion(f))).Where(f => f.Roslyn <= new Version(4, 11)).ToList();
            foreach (var group in candidates.GroupBy(f => Path.GetFileName(f.Path)))
                if (SafePath.Local(dir, group.MaxBy(f => f.Roslyn).Path) is { } analyzer) Analyzers.Add(analyzer);
        }

        foreach (var package in wanted)
        {
            if (!restored.Contains(package.Include)) Missing.Add($"{package.Include} bərpa olunmayıb, dotnet restore edin");
        }
    }

    static Version RoslynVersion(string path)
    {
        var part = path.Split('/').FirstOrDefault(x => x.StartsWith("roslyn"));
        return part != null && Version.TryParse(part[6..], out var v) ? v : new Version(0, 0);
    }

    void Pack(string name, int major)
    {
        var dir = Path.Combine(ProjectFile.DotnetRoot, "packs", name + ".Ref");
        var versions = name.Any(c => c is '\\' or '/') || !Directory.Exists(dir)
            ? new List<(Version Version, string Path)>()
            : Directory.GetDirectories(dir)
                .Select(d => (Ok: Version.TryParse(Path.GetFileName(d), out var v), Version: v, Path: d))
                .Where(x => x.Ok && x.Version!.Major >= major).Select(x => (Version: x.Version!, x.Path)).ToList();
        if (versions.Count == 0) { Missing.Add($"{name} {major} bu kompüterdə quraşdırılmayıb"); return; }

        var nearest = versions.Min(x => x.Version.Major);
        var root = versions.Where(x => x.Version.Major == nearest).MaxBy(x => x.Version).Path;
        var list = Path.Combine(root, "data", "FrameworkList.xml");
        if (!File.Exists(list)) { Missing.Add($"{name} siyahısı tapılmadı"); return; }

        foreach (var file in SafePath.Xml(list).Root!.Elements())
        {
            var profile = file.Attribute("Profile")?.Value;
            if (profile != null && !(profile.Contains("WPF") && _p.Flag("UseWPF")) && !(profile.Contains("WindowsForms") && _p.Flag("UseWindowsForms"))) continue;
            var path = file.Attribute("Path")?.Value;
            if (path == null || SafePath.Local(root, path) is not { } full || !File.Exists(full)) continue;
            switch (file.Attribute("Type")?.Value)
            {
                case "Managed": Add(full); break;
                // bu ikisi yalnız AOT build-də işləyir
                case "Analyzer" when !full.Contains("RequestDelegateGenerator") && !full.Contains("Binder.SourceGeneration"):
                    Analyzers.Add(full);
                    break;
            }
        }
    }

    static string FrameworkDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Microsoft.NET", "Framework", "v4.0.30319");

    void NetFramework()
    {
        if (!Directory.Exists(FrameworkDir)) { Missing.Add(".NET Framework 4 tapılmadı"); return; }
        var names = new List<string> { "mscorlib", "System.Core" };
        if (_p.IsSdk) names.AddRange("System System.Data System.Drawing System.IO.Compression.FileSystem System.Numerics System.Runtime.Serialization System.Xml System.Xml.Linq".Split(' '));
        if (_p.Flag("UseWindowsForms")) names.Add("System.Windows.Forms");
        if (_p.Flag("UseWPF")) names.AddRange(new[] { "WindowsBase", "PresentationCore", "PresentationFramework", "System.Xaml" });
        foreach (var name in names)
            if (SystemAssembly(name) is { } file) Add(file);
    }

    static string? SystemAssembly(string name) => name.Any(c => c is '\\' or '/' or ':') ? null
        : new[] { Path.Combine(FrameworkDir, name + ".dll"), Path.Combine(FrameworkDir, "WPF", name + ".dll") }.FirstOrDefault(File.Exists);

    void Files()
    {
        foreach (var item in _p.Items("Reference"))
        {
            var name = item.Include.Split(',')[0].Trim();
            if (item.Meta("HintPath") is { } hint)
            {
                var bin = _p.Get("MSBuildBinPath");
                hint = hint.Replace("$(MSBuildBinPath)", bin).Replace("$(RoslynDir)", _p.Get("RoslynDir")).Replace("$(MSBuildProjectDirectory)", _p.Dir);
                if (SafePath.Local(_p.Dir, hint) is { } file && File.Exists(file)) { Add(file); continue; }
            }
            if (_p.IsNetFx && SystemAssembly(name) is { } system) Add(system);
            else if (!_refs.ContainsKey(name)) Missing.Add($"{name}.dll tapılmadı");
        }

        foreach (var com in _p.Items("COMReference").Select(i => i.Include.Split(',')[0]))
        {
            if (com.Any(c => c is '\\' or '/' or ':')) continue;
            var name = $"Interop.{com}.dll";
            var found = new[] { "obj\\Debug", "obj\\Release", "obj\\x86\\Debug", "obj\\x86\\Release", "bin\\Debug", "bin\\Release", "." }
                .Select(d => SafePath.Local(_p.Dir, Path.Combine(d, name))).FirstOrDefault(f => f != null && File.Exists(f));
            if (found != null) Add(found);
            else Missing.Add($"COM kitabxanası {com}: {name} tapılmadı");
        }
    }
}
