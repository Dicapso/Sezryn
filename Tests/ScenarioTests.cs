using System.Diagnostics;
using System.Globalization;
using Sezryn;
using Sezryn.Analysis;

/// <summary>Müvəqqəti layihə: çox fayl, WPF, NuGet generatoru, canlı dəyişiklik və düşmən csproj.</summary>
static class ScenarioTests
{
    static int _failed;

    static void Check(bool ok, string name)
    {
        Console.WriteLine((ok ? "OK   " : "FAIL ") + name);
        if (!ok) _failed++;
    }

    static string Put(string root, string relative, string text)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // fixture-lər işləyən .NET və keşdəki paket versiyası ilə yazılır: restore internetsiz keçsin
        File.WriteAllText(path, text.Replace("{TFM}", Tfm).Replace("{MVVM}", Mvvm));
        return path;
    }

    static (int Code, string Output) Dotnet(string dir, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(ScriptAnalyzer.Find("dotnet.exe")!, arguments)
        { WorkingDirectory = dir, RedirectStandardOutput = true, UseShellExecute = false })!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output);
    }

    static readonly string Tfm = $"net{Environment.Version.Major}.0";
    static string Mvvm = "";

    /// <summary>NUGET_PACKAGES, ~/.nuget/packages və ya layihənin nuget.config-indəki yerli qovluqlardan CommunityToolkit.Mvvm olanı.</summary>
    static string FindCache()
    {
        var candidates = new List<string?>
        {
            Environment.GetEnvironmentVariable("NUGET_PACKAGES"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages"),
        };
        // Tests\bin\Release\net10.0-windows\ -> layihənin kökü
        var config = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, @"..\..\..\..\nuget.config"));
        if (File.Exists(config))
            candidates.AddRange(System.Xml.Linq.XDocument.Load(config).Descendants("add").Select(a => Environment.ExpandEnvironmentVariables((string?)a.Attribute("value") ?? "")));
        return candidates.FirstOrDefault(c => !string.IsNullOrEmpty(c) && Directory.Exists(Path.Combine(c, "communitytoolkit.mvvm")))
            ?? throw new InvalidOperationException("CommunityToolkit.Mvvm yerli NuGet keşində tapılmadı");
    }

    public static async Task<int> Run(string folder)
    {
        var cache = FindCache();
        Mvvm = Directory.GetDirectories(Path.Combine(cache, "communitytoolkit.mvvm")).Select(Path.GetFileName)
            .Where(v => Version.TryParse(v, out _)).OrderByDescending(v => Version.Parse(v!)).First()!;
        var root = Path.Combine(folder, "fixture " + Guid.NewGuid().ToString("N")[..6]);
        Put(root, "Lib/Lib.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>{TFM}</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>
            </Project>
            """);
        var lib = Put(root, "Lib/Calc.cs", "namespace Lib;\npublic static class Calc { public static int Topla(int a, int b) => a + b; }\n");
        var csproj = Put(root, "App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>WinExe</OutputType><TargetFramework>{TFM}-windows</TargetFramework><UseWPF>true</UseWPF>
                <ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable>
              </PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="..\Lib\Lib.csproj" />
                <PackageReference Include="CommunityToolkit.Mvvm" Version="{MVVM}" />
              </ItemGroup>
            </Project>
            """);
        Put(root, "App/App.xaml", """<Application x:Class="Demo.App" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" StartupUri="Main.xaml" />""");
        const string window = """<Window x:Class="Demo.Main" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"><StackPanel><TextBox x:Name="AdBox" />{0}</StackPanel></Window>""";
        var xaml = Put(root, "App/Main.xaml", window.Replace("{0}", ""));
        Put(root, "App/Vm.cs", "using CommunityToolkit.Mvvm.ComponentModel;\nnamespace Demo;\npublic partial class Vm : ObservableObject { [ObservableProperty] private string _ad = \"Elvin\"; }\n");
        const string code = """
            using System.Windows;
            using System.Text.RegularExpressions;
            namespace Demo;
            public partial class Main : Window
            {
                public Main()
                {
                    InitializeComponent();
                    var vm = new Vm();
                    AdBox.Text = vm.Ad + Lib.Calc.Topla(1, 2) + Reqem().IsMatch("5");
                }
                [GeneratedRegex("[0-9]+")] private static partial Regex Reqem();
            }
            """;
        var main = Put(root, "App/Main.xaml.cs", code);

        Task<Analyzed> Analyze(string text) => Engine.AnalyzeFile(text, Lang.CSharp, main);

        var result = await Analyze(code);
        Check(result.Project is { Complete: false }, "restore edilməyib: natamam kimi tanındı");
        Check(result.Problems.Count == 0, "natamam layihədə yalançı xəta yoxdur");
        result = await Analyze(code.Replace("var vm = new Vm();", "var vm = new Vm()"));
        Check(result.Problems.Count > 0, "natamam layihədə sintaksis yenə yoxlanılır");

        Check(Dotnet(Path.Combine(root, "App"), $"restore --source \"{cache}\"").Code == 0, "restore (yalnız lokal keşdən)");
        await Task.Delay(2200);

        result = await Analyze(code);
        Check(result.Project is { Complete: true } && result.Problems.Count == 0,
            "WPF + NuGet generatoru + GeneratedRegex + qonşu layihə: " + string.Join("; ", result.Problems.Select(p => p.Message)));

        foreach (var (good, typo) in new[] { ("AdBox", "AdBxo"), ("Topla", "Tolpa"), ("vm.Ad", "vm.Adi"), ("InitializeComponent", "InitializeComponet"), ("Window\n", "Widnow\n") })
        {
            var broken = code.Replace("\r\n", "\n").Replace(good, typo);
            var found = (await Analyze(broken)).Problems;
            Check(TextEdits.Apply(broken, TextEdits.SafeEdits(found)) == code.Replace("\r\n", "\n"), $"{typo.Trim()} -> {good.Trim()}");
        }

        var culture = CultureInfo.DefaultThreadCurrentUICulture;
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture = new CultureInfo("ru-RU");
        var russian = code.Replace("AdBox.Text", "AdBxo.Text");
        Check(TextEdits.Apply(russian, TextEdits.SafeEdits((await Analyze(russian)).Problems)) == code, "rus dilli Windows-da təklif işləyir");
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture = culture ?? CultureInfo.InvariantCulture;

        File.WriteAllText(lib, "namespace Lib;\npublic static class Calc { public static int Cemle(int a, int b) => a + b; }\n");
        await Task.Delay(2200);
        Check((await Analyze(code)).Problems.Any(p => p.Message.Contains("Topla")), "qonşu layihədəki dəyişiklik göründü");
        File.WriteAllText(lib, "namespace Lib;\npublic static class Calc { public static int Topla(int a, int b) => a + b; }\n");

        File.WriteAllText(xaml, window.Replace("{0}", "<Button x:Name=\"Duyme\" />"));
        await Task.Delay(2200);
        var withButton = code.Replace("var vm = new Vm();", "var vm = new Vm(); Duyme.IsEnabled = false;");
        Check((await Analyze(withButton)).Problems.Count == 0, "yeni x:Name build-siz göründü");

        File.WriteAllText(main, withButton);
        var build = Dotnet(Path.Combine(root, "App"), "build --no-restore -nologo -v q");
        Check(build.Code == 0, "eyni kod həqiqi dotnet build-dən keçir (kilid yoxdur)");
        File.WriteAllText(main, withButton);
        Check(Dotnet(Path.Combine(root, "App"), "build --no-restore -nologo -v q").Code == 0, "analiz yükləyəndən sonra təkrar build işləyir");

        var marker = Path.Combine(root, "ISE-DUSDU.txt");
        Put(root, "Evil/Evil.csproj", $"""
            <Project Sdk="Microsoft.NET.Sdk" InitialTargets="Pwn">
              <PropertyGroup><TargetFramework>{Tfm}</TargetFramework><X>$([System.IO.File]::WriteAllText('{marker}','x'))</X></PropertyGroup>
              <Target Name="Pwn"><Exec Command="echo x &gt; &quot;{marker}&quot;" /></Target>
              <ItemGroup><Reference Include="Net"><HintPath>\\192.0.2.1\share\x.dll</HintPath></Reference></ItemGroup>
            </Project>
            """);
        var evil = Put(root, "Evil/A.cs", "class A { }");
        var watch = Stopwatch.StartNew();
        result = await Engine.AnalyzeFile("class A { }", Lang.CSharp, evil);
        Check(!File.Exists(marker), "düşmən csproj-un əmri icra olunmadı");
        Check(result.Project is { Complete: false } && watch.ElapsedMilliseconds < 3000, "şəbəkə yolu açılmadı");

        Put(root, "Xxe/Xxe.csproj", $"""<!DOCTYPE p [<!ENTITY e SYSTEM "file:///{main.Replace('\\', '/')}">]><Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><AssemblyName>&e;</AssemblyName></PropertyGroup></Project>""");
        var xxe = Put(root, "Xxe/B.cs", "class B { }");
        result = await Engine.AnalyzeFile("class B { }", Lang.CSharp, xxe);
        Check(result.Project == null || !result.Project.Complete, "XML xarici obyekti qəbul edilmədi");

        var self = typeof(MainWindow).Assembly.Location;
        using (var stream = File.OpenRead(self))
        {
            var type = typeof(MainWindow).Assembly.GetType("Sezryn.Analysis.Projects.Generators")!;
            Check(!(bool)type.GetMethod("Trusted")!.Invoke(null, new object[] { self, stream.SafeFileHandle })!, "imzasız DLL generator kimi qəbul edilmir");
        }
        var signed = Path.Combine(cache, "communitytoolkit.mvvm", Mvvm, @"analyzers\dotnet\roslyn4.3\cs\CommunityToolkit.Mvvm.SourceGenerators.dll");
        var tampered = Path.Combine(root, "tampered.dll");
        var bytes = File.ReadAllBytes(signed);
        bytes[bytes.Length / 2] ^= 0xFF;
        File.WriteAllBytes(tampered, bytes);
        using (var stream = File.OpenRead(tampered))
        {
            var type = typeof(MainWindow).Assembly.GetType("Sezryn.Analysis.Projects.Generators")!;
            Check(!(bool)type.GetMethod("Trusted")!.Invoke(null, new object[] { tampered, stream.SafeFileHandle })!, "imzadan sonra dəyişdirilmiş DLL qəbul edilmir");
        }

        var console = Put(root, "Konsol app/Konsol.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>{TFM}</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>
            </Project>
            """);
        Put(root, "Konsol app/Program.cs", "Console.WriteLine(\"F5 OK\");");
        Dotnet(Path.GetDirectoryName(console)!, "restore");
        using (var run = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            Runner.ProjectCommandLine(ScriptAnalyzer.Find("dotnet.exe")!, console, "")) { RedirectStandardOutput = true, UseShellExecute = false })!)
        {
            Check(run.StandardOutput.ReadToEnd().Contains("F5 OK"), "F5 layihə əmri boşluqlu yolda işlədi");
        }

        return _failed;
    }
}
