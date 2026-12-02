using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Sezryn.Analysis.Projects;

/// <summary>csproj faylını statik oxuyur. Target və task heç vaxt icra olunmur.</summary>
sealed class ProjectFile
{
    public record Item(string Include, XElement? Element)
    {
        public string? Meta(string name) =>
            Element?.Attribute(name)?.Value ?? Element?.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value;
    }

    const int MaxFiles = 20000;

    public string FilePath { get; }
    public string Dir { get; }
    public bool IsSdk { get; private set; }
    public bool IsWeb { get; private set; }
    public string Tfm { get; private set; } = "";
    public Dictionary<string, string> Props { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Compile { get; } = new();
    public List<string> Xaml { get; } = new();
    /// <summary>Boş deyilsə tip yoxlaması aparılmır, yoxsa yalançı xətalar çıxar.</summary>
    public List<string> Missing { get; } = new();
    public List<string> Inputs { get; } = new();

    readonly Dictionary<string, List<Item>> _items = new(StringComparer.OrdinalIgnoreCase);
    readonly List<(XElement Element, string Dir)> _pending = new();
    string _sdk = "", _thisDir;
    int _visited;

    public bool IsNetFx => Regex.IsMatch(Tfm, @"^net\d{2,3}$");
    public bool Flag(string name) => Get(name).Equals("true", StringComparison.OrdinalIgnoreCase);
    public string Get(string name) => Props.GetValueOrDefault(name, "").Trim();
    public List<Item> Items(string type) => _items.TryGetValue(type, out var list) ? list : _items[type] = new();
    public string AssemblyName => Get("AssemblyName") is { Length: > 0 } name ? name : Path.GetFileNameWithoutExtension(FilePath);

    public static string DotnetRoot { get; } =
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "../../.."));

    ProjectFile(string file)
    {
        FilePath = file;
        Dir = _thisDir = Path.GetDirectoryName(file)!;
    }

    public static ProjectFile Read(string file)
    {
        var project = new ProjectFile(file);
        try { project.Evaluate(); }
        catch (Exception e) when (e is System.Xml.XmlException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            project.Missing.Add($"{Path.GetFileName(file)} oxunmadı: {e.Message}");
        }
        return project;
    }

    void Evaluate()
    {
        Inputs.Add(FilePath);
        var root = SafePath.Xml(FilePath).Root!;
        _sdk = root.Attribute("Sdk")?.Value ?? root.Elements().FirstOrDefault(e => e.Name.LocalName == "Sdk")?.Attribute("Name")?.Value ?? "";
        IsSdk = _sdk.Length > 0;
        IsWeb = _sdk.StartsWith("Microsoft.NET.Sdk.Web", StringComparison.OrdinalIgnoreCase);

        Props["Configuration"] = "Debug";
        Props["Platform"] = "AnyCPU";
        Props["OS"] = "Windows_NT";
        Props["MSBuildProjectName"] = Path.GetFileNameWithoutExtension(FilePath);
        Props["MSBuildProjectFile"] = Path.GetFileName(FilePath);
        Props["MSBuildProjectFullPath"] = FilePath;
        Props["MSBuildProjectDirectory"] = Dir;
        Props["BaseIntermediateOutputPath"] = @"obj\";
        Props["UserProfile"] = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var sdks = Path.Combine(DotnetRoot, "sdk");
        if (Directory.Exists(sdks) && Directory.GetDirectories(sdks).OrderByDescending(x => x).FirstOrDefault() is { } latest)
            Props["MSBuildBinPath"] = Props["MSBuildToolsPath"] = latest;

        var before = IsSdk ? FindUp("Directory.Build.props") : null;
        var packages = IsSdk ? FindUp("Directory.Packages.props") : null;
        var after = IsSdk ? FindUp("Directory.Build.targets") : null;
        if (before != null) Import(before, 0);
        if (packages != null) Import(packages, 0);
        Body(root, Dir, 0);
        if (after != null) Import(after, 0);

        Tfm = Get("TargetFramework");
        if (Tfm.Length == 0) Tfm = Get("TargetFrameworks").Split(';')[0];
        if (Tfm.Length == 0 && Get("TargetFrameworkVersion") is { Length: > 1 } v) Tfm = "net" + v[1..].Replace(".", "");
        Tfm = Tfm.ToLowerInvariant();
        Props["TargetFramework"] = Tfm;

        DefaultItems();
        // MSBuild kimi: bütün property-lər bəlli olandan sonra item-lər
        foreach (var (element, dir) in _pending) AddItem(element, dir);
    }

    string? FindUp(string name)
    {
        for (var dir = new DirectoryInfo(Dir); dir != null; dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, name);
            if (!SafePath.LeavesMachine(file) && File.Exists(file)) return file;
        }
        return null;
    }

    void Import(string file, int depth)
    {
        if (depth > 10) throw new InvalidDataException("import zənciri çox dərindir");
        Inputs.Add(file);
        Body(SafePath.Xml(file).Root!, Path.GetDirectoryName(file)!, depth);
    }

    void Body(XElement parent, string dir, int depth)
    {
        foreach (var element in parent.Elements())
        {
            _thisDir = dir;
            var name = element.Name.LocalName;
            if (name is "Target" or "UsingTask" || !True(element)) continue;
            switch (name)
            {
                case "PropertyGroup":
                    foreach (var p in element.Elements())
                        if (True(p)) Props[p.Name.LocalName] = Expand(p.Value).Trim();
                    break;

                case "ItemGroup":
                    foreach (var item in element.Elements()) _pending.Add((item, dir));
                    break;

                case "Choose":
                    var chosen = element.Elements().Where(e => e.Name.LocalName == "When").FirstOrDefault(True)
                                 ?? element.Elements().FirstOrDefault(e => e.Name.LocalName == "Otherwise");
                    if (chosen != null) Body(chosen, dir, depth);
                    break;

                case "Import" when element.Attribute("Sdk") == null:
                    var raw = element.Attribute("Project")?.Value ?? "";
                    // SDK-nın öz targets faylları qaydalarla əvəz olunub
                    if (Regex.IsMatch(raw, @"\$\((MSBuild(BinPath|ToolsPath|Extensions)|VSToolsPath)")) break;
                    var value = Expand(raw);
                    var path = value.IndexOfAny(new[] { '*', '$' }) < 0 ? SafePath.Local(dir, value) : null;
                    if (path != null && File.Exists(path)) Import(path, depth + 1);
                    break;
            }
        }
    }

    string Expand(string value) => Regex.Replace(value, @"\$\(([A-Za-z_][\w.-]*)\)", m => m.Groups[1].Value switch
    {
        "MSBuildThisFileDirectory" => _thisDir + "\\",
        var name => Props.GetValueOrDefault(name, ""),
    }, RegexOptions.None, TimeSpan.FromSeconds(1));

    bool True(XElement element)
    {
        var condition = element.Attribute("Condition")?.Value;
        if (string.IsNullOrWhiteSpace(condition)) return true;
        var tokens = Regex.Matches(condition, @"'[^']*'|==|!=|>=|<=|[()!<>]|[^\s()'!=<>]+").Select(m => m.Value).ToList();
        if (tokens.Count > 200) return false;
        var at = 0;

        string Next() => at < tokens.Count ? tokens[at++] : "";
        bool Eat(string token)
        {
            if (at >= tokens.Count || !tokens[at].Equals(token, StringComparison.OrdinalIgnoreCase)) return false;
            at++;
            return true;
        }
        bool Or()  { var x = And();  while (Eat("or"))  { var y = And();  x |= y; } return x; }
        bool And() { var x = Atom(); while (Eat("and")) { var y = Atom(); x &= y; } return x; }
        bool Atom()
        {
            if (Eat("!")) return !Atom();
            if (Eat("(")) { var inner = Or(); Eat(")"); return inner; }
            if (Eat("Exists"))
            {
                Eat("(");
                var path = SafePath.Local(Dir, Expand(Next().Trim('\'')));
                Eat(")");
                return path != null && (File.Exists(path) || Directory.Exists(path));
            }
            var left = Expand(Next().Trim('\'')).Trim();
            if (Eat("==")) return left.Equals(Expand(Next().Trim('\'')).Trim(), StringComparison.OrdinalIgnoreCase);
            if (Eat("!=")) return !left.Equals(Expand(Next().Trim('\'')).Trim(), StringComparison.OrdinalIgnoreCase);
            return left.Equals("true", StringComparison.OrdinalIgnoreCase);
        }
        return Or();
    }

    void DefaultItems()
    {
        if (!IsSdk) return;

        if (Get("EnableDefaultItems") != "false" && Get("EnableDefaultCompileItems") != "false")
            Compile.AddRange(Walk(Dir, true, true).Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)));
        if (Flag("UseWPF") && Get("EnableDefaultItems") != "false")
            Xaml.AddRange(Walk(Dir, true, true).Where(f => f.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)));

        if (!Flag("ImplicitUsings") && !Get("ImplicitUsings").Equals("enable", StringComparison.OrdinalIgnoreCase)) return;
        var usings = new List<string> { "System", "System.Collections.Generic", "System.Linq", "System.Threading", "System.Threading.Tasks" };
        if (!Flag("UseWPF")) usings.AddRange(new[] { "System.IO", "System.Net.Http" });
        if (Flag("UseWindowsForms")) usings.AddRange(new[] { "System.Drawing", "System.Windows.Forms" });
        if (IsWeb) usings.AddRange(new[] { "System.Net.Http.Json", "Microsoft.AspNetCore.Builder", "Microsoft.AspNetCore.Hosting", "Microsoft.AspNetCore.Http", "Microsoft.AspNetCore.Routing" });
        if (IsWeb || _sdk.StartsWith("Microsoft.NET.Sdk.Worker", StringComparison.OrdinalIgnoreCase))
            usings.AddRange(new[] { "Microsoft.Extensions.Configuration", "Microsoft.Extensions.DependencyInjection", "Microsoft.Extensions.Hosting", "Microsoft.Extensions.Logging" });
        Items("Using").AddRange(usings.Select(u => new Item(u, null)));
    }

    void AddItem(XElement element, string dir)
    {
        _thisDir = dir;
        if ((element.Parent is { } group && !True(group)) || !True(element)) return;
        var type = element.Name.LocalName;
        string[] Values(string attribute) => Expand(element.Attribute(attribute)?.Value ?? "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var include = Values("Include");
        var remove = Values("Remove");

        var target = type switch { "Compile" => Compile, "Page" or "ApplicationDefinition" => Xaml, _ => null };
        if (target == null)
        {
            Items(type).RemoveAll(i => remove.Contains(i.Include, StringComparer.OrdinalIgnoreCase));
            Items(type).AddRange(include.Select(i => new Item(i, element)));
            return;
        }

        foreach (var pattern in remove)
        {
            if (SafePath.Local(Dir, pattern) is not { } full) continue;
            var match = Glob(full);
            target.RemoveAll(match.IsMatch);
        }
        var excluded = Values("Exclude").Select(p => SafePath.Local(Dir, p)).OfType<string>().Select(Glob).ToList();
        foreach (var value in include)
        {
            if (value.Contains("$(") || value.Contains("@(") || SafePath.Local(Dir, value) is not { } full)
            {
                Missing.Add($"{type} yolu oxunmadı: {value}");
                continue;
            }
            IEnumerable<string> files;
            var star = full.IndexOfAny(new[] { '*', '?' });
            if (star < 0) files = File.Exists(full) ? new[] { full } : Array.Empty<string>();
            else
            {
                var match = Glob(full);
                var start = full[..full.LastIndexOf('\\', star)];
                if (start.Length < 3) { Missing.Add($"{type} nümunəsi çox genişdir: {value}"); continue; }
                files = Walk(start, full[start.Length..].TrimStart('\\').IndexOf('\\') >= 0 || full.Contains("**"), false).Where(f => match.IsMatch(f));
            }
            foreach (var file in files)
                if (!excluded.Any(x => x.IsMatch(file)) && !target.Contains(file, StringComparer.OrdinalIgnoreCase)) target.Add(file);
        }
    }

    static Regex Glob(string pattern) => new("^" + Regex.Escape(pattern)
            .Replace(@"\*\*\\", @"(.*\\)?").Replace(@"\*\*", ".*").Replace(@"\*", @"[^\\]*").Replace(@"\?", @"[^\\]") + "$",
        RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);

    IEnumerable<string> Walk(string start, bool recursive, bool defaults)
    {
        var todo = new Stack<string>(new[] { start });
        while (todo.TryPop(out var dir))
        {
            string[] files, children;
            try
            {
                files = new DirectoryInfo(dir).GetFiles()
                    .Where(f => (f.Attributes & FileAttributes.ReparsePoint) == 0 || !SafePath.LeavesMachine(f.FullName))
                    .Select(f => f.FullName).ToArray();
                children = recursive ? Directory.GetDirectories(dir) : Array.Empty<string>();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }

            foreach (var file in files)
            {
                if (++_visited > MaxFiles * 4) throw new InvalidDataException("layihə qovluğu çox böyükdür");
                yield return file;
            }
            foreach (var child in children)
            {
                var name = Path.GetFileName(child);
                if (defaults && (name.StartsWith('.') || name.Equals("node_modules", StringComparison.OrdinalIgnoreCase))) continue;
                if (defaults && dir == Dir && name.ToLowerInvariant() is "bin" or "obj") continue;
                // keçid şəbəkəyə və ya sonsuz dövrəyə apara bilər
                if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0) continue;
                todo.Push(child);
            }
        }
    }
}
