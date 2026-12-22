using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Analyzers;

namespace PCL.Test.Analyzers;

[TestClass]
public sealed class PlatformBoundaryAnalyzerTest
{
    private const string Declarations = /* language=CSHARP */
        """
        namespace PCL.Core.Platform
        {
            public enum PlatformKind { Windows, Linux }
            public sealed class AllowPlatformKindAttribute(string reason) : System.Attribute;
            public sealed class AllowNativeImportAttribute(string reason) : System.Attribute;

            [System.AttributeUsage(System.AttributeTargets.Method | System.AttributeTargets.Property, AllowMultiple = true)]
            public sealed class AllowPlatformApiAttribute(
                System.Type owner,
                string method,
                string reason,
                params System.Type[] parameters)
                : System.Attribute;
        }
        """;

    private static readonly MetadataReference[] References =
    [
        MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
        MetadataReference.CreateFromFile(typeof(Process).Assembly.Location),
        MetadataReference.CreateFromFile(typeof(Component).Assembly.Location),
        MetadataReference.CreateFromFile(
            Path.Combine(
                Path.GetDirectoryName(typeof(object).Assembly.Location)!,
                "System.Runtime.dll"))
    ];

    [TestMethod]
    public async Task ProcessRuleDistinguishesStartingFromInspecting()
    {
        var diagnostics = await Analyze(
            "PCL.Core.UI",
            /* language=CSHARP */
            """
            using P = System.Diagnostics.Process;
            using static System.Diagnostics.Process;
            class Ui
            {
                void Run()
                {
                    _ = "Process.Start(";
                    _ = P.GetCurrentProcess();
                    _ = P.Start("tool");
                    _ = Start("tool", "arg");
                    _ = new P();
                    _ = new System.Diagnostics.ProcessStartInfo();
                    System.Func<string, P> launch = P.Start;
                }
            }
            """);
        Assert.AreSequenceEqual(
            ["PCL1001", "PCL1001", "PCL1001", "PCL1001", "PCL1001"],
            [.. diagnostics.Select(d => d.Id)]);
        Assert.AreSequenceEqual([9, 10, 11, 12, 13], [.. diagnostics.Select(Line)]);
    }

    [TestMethod]
    public async Task PermissionIsLimitedToOneMemberAndSignature()
    {
        var diagnostics = await Analyze(
            "PCL.Core",
            /* language=CSHARP */
            """
            using OS = System.OperatingSystem;
            using PCL.Core.Platform;
            static class Paths
            {
                [AllowPlatformApi(typeof(OS), nameof(OS.IsWindows), "选择路径比较规则")]
                static void Compare()
                {
                    _ = OS.IsWindows();
                    _ = OS.IsLinux();
                    _ = PlatformKind.Windows;
                    bool Local() => OS.IsWindows();
                }
                static bool Other() => OS.IsWindows();
                [AllowPlatformApi(typeof(OS), nameof(OS.IsWindows), " ", typeof(int))]
                static bool Invalid() => OS.IsWindows();
            }
            """
            + Environment.NewLine
            + Declarations);
        Assert.AreSequenceEqual(
            ["PCL1002", "PCL1003", "PCL1002", "PCL1002", "PCL1004", "PCL1002"],
            [.. diagnostics.Select(d => d.Id)]);
        Assert.AreSequenceEqual([9, 10, 11, 13, 14, 15], [.. diagnostics.Select(Line)]);
    }

    [TestMethod]
    public async Task PlatformKindPermissionDoesNotGrantPlatformDetection()
    {
        var diagnostics = await Analyze(
            "PCL.Core",
            /* language=CSHARP */
            """
            using PCL.Core.Platform;
            using static PCL.Core.Platform.PlatformKind;
            using K = PCL.Core.Platform.PlatformKind;
            class Resolver
            {
                [AllowPlatformKind("解析依赖包")]
                K Resolve(K kind) => System.OperatingSystem.IsWindows() ? Windows : kind;
                object Other() => K.Linux;
                object Implicit() => Windows;
            }
            """
            + Environment.NewLine
            + Declarations);
        Assert.AreSequenceEqual(
            ["PCL1002", "PCL1003", "PCL1003"],
            [.. diagnostics.Select(d => d.Id)]);
    }

    [TestMethod]
    public async Task AccessorPermissionsDoNotExtendToOtherAccessors()
    {
        var diagnostics = await Analyze(
            "PCL.Core",
            /* language=CSHARP */
            """
            using OS = System.OperatingSystem;
            using PCL.Core.Platform;
            class Host
            {
                [AllowPlatformApi(typeof(OS), nameof(OS.IsLinux), "选择路径")]
                bool Flag
                {
                    [AllowPlatformApi(typeof(OS), nameof(OS.IsWindows), "判断路径格式")]
                    get => OS.IsWindows() || OS.IsLinux();
                    set { _ = OS.IsWindows(); }
                }
                object Kind
                {
                    [AllowPlatformKind("读取平台类型")]
                    get => PlatformKind.Windows;
                    set { _ = PlatformKind.Windows; }
                }
            }
            """,
            Declarations);
        Assert.AreSequenceEqual(["PCL1002", "PCL1003"], [.. diagnostics.Select(d => d.Id)]);
        Assert.AreSequenceEqual([10, 16], [.. diagnostics.Select(Line)]);
    }

    [TestMethod]
    public async Task PlatformPatternsOnlyReportTheHostOperatingSystem()
    {
        var diagnostics = await Analyze(
            "PCL.Core",
            /* language=CSHARP */
            """
            using System;
            using static System.Environment;
            class Host
            {
                bool Match() => OSVersion is { Platform: PlatformID.Unix };
                bool Optional() => Environment.OSVersion?.Platform == PlatformID.Unix;
                bool Negated() => OSVersion is not { Platform: PlatformID.Unix };
                bool Select() => OSVersion switch { { Platform: PlatformID.Unix } => true, _ => false };
                bool Test()
                {
                    switch (OSVersion)
                    {
                        case { Platform: PlatformID.Unix }: return true;
                        default: return false;
                    }
                }
                bool Other(OperatingSystem os) => os is { Platform: PlatformID.Unix };
                bool OtherOptional(OperatingSystem os) => os?.Platform == PlatformID.Unix;
                int Build() => OSVersion.Version.Build;
                string PlatformName() => OSVersion?.Platform.ToString();
            }
            """);
        Assert.IsTrue(diagnostics.All(d => d.Id == "PCL1006"));
        Assert.AreSequenceEqual([5, 6, 7, 8, 13, 20], [.. diagnostics.Select(Line)]);
    }

    [TestMethod]
    public async Task LegacyBusinessLayerCannotUseInferredPlatformValue()
    {
        var diagnostics = await Analyze(
            "PCL.Launcher.Core",
            /* language=CSHARP */
            """
            class Model
            {
                object Read() => Host.Kind;
            }
            """,
            Declarations
            + Environment.NewLine
            /* language=CSHARP */
            + """
              static class Host
              {
                  public static PCL.Core.Platform.PlatformKind Kind => default;
              }
              """);
        Assert.AreEqual(
            "PCL1003",
            diagnostics.Single(d => d.Location.SourceTree?.FilePath == "Input.cs").Id);
    }

    [TestMethod]
    public async Task OnlyTheDeclaredApiSignatureIsAllowed()
    {
        var diagnostics = await Analyze(
            "PCL.Core",
            /* language=CSHARP */
            """
            using System.Runtime.InteropServices;
            using PCL.Core.Platform;
            class Paths
            {
                [AllowPlatformApi(typeof(RuntimeInformation), nameof(RuntimeInformation.IsOSPlatform),
                    "选择路径规则", typeof(OSPlatform))]
                bool Allowed => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

                [AllowPlatformApi(typeof(RuntimeInformation), nameof(RuntimeInformation.IsOSPlatform),
                    "选择路径规则", typeof(string))]
                bool WrongSignature => RuntimeInformation.IsOSPlatform(OSPlatform.Linux);

                [AllowPlatformApi(typeof(System.OperatingSystem), nameof(System.OperatingSystem.IsLinux), " ")]
                bool MissingReason => System.OperatingSystem.IsLinux();
            }
            """,
            Declarations);
        Assert.AreSequenceEqual(
            ["PCL1004", "PCL1002", "PCL1004", "PCL1002"],
            [.. diagnostics.Select(d => d.Id)]);
    }

    [TestMethod]
    public async Task CompilerSuppressionDoesNotGrantAccess()
    {
        var diagnostics = await Analyze(
            "PCL.Core",
            /* language=CSHARP */
            """
            using System.Diagnostics.CodeAnalysis;
            class Model
            {
                [SuppressMessage("Architecture", "PCL1002")]
                bool Suppressed() => System.OperatingSystem.IsLinux();
            #pragma warning disable PCL1002
                bool Disabled() => System.OperatingSystem.IsWindows();
            #pragma warning restore PCL1002
            }
            """);
        Assert.AreSequenceEqual(["PCL1005", "PCL1002"], [.. diagnostics.Select(d => d.Id)]);
        Assert.IsTrue(diagnostics.All(d => d.Severity == DiagnosticSeverity.Error));
    }

    [TestMethod]
    public async Task LegacyModelsCannotUseHostDetectionOrNativeImports()
    {
        var diagnostics = await Analyze(
            "PCL.Launcher.Core",
            /* language=CSHARP */
            """
            using System;
            using System.Runtime.InteropServices;
            using static System.Environment;
            class Model
            {
                [DllImport("libc")] static extern int getpid();
                int Build() => OSVersion.Version.Build;
                bool Windows() => OSVersion.Platform == PlatformID.Win32NT;
                bool Linux() => OperatingSystem.IsLinux();
                bool Posix() => RuntimeInformation.IsOSPlatform(OSPlatform.Linux);
            }
            """);
        Assert.AreSequenceEqual(
            ["PCL1007", "PCL1006", "PCL1002", "PCL1002"],
            [.. diagnostics.Select(d => d.Id)]);
    }

    [TestMethod]
    public async Task NativeImportsNeedTheirOwnPermission()
    {
        var diagnostics = await Analyze(
            "PCL.Core",
            /* language=CSHARP */
            """
            using System.Runtime.InteropServices;
            using PCL.Core.Platform;
            partial class Interop
            {
                [AllowNativeImport("进程标识"), DllImport("libc")] static extern int getpid();
                [LibraryImport("libc")] private static partial int geteuid();
                private static partial int geteuid() => 0;
                [AllowNativeImport(" ")] static void Invalid() { }
                [AllowNativeImport("进程标识")] static void Unused() { }
            }
            """,
            Declarations);
        Assert.AreSequenceEqual(
            ["PCL1007", "PCL1004", "PCL1008"],
            [.. diagnostics.Select(d => d.Id)]);
        Assert.AreEqual(DiagnosticSeverity.Warning, diagnostics.Last().Severity);
    }

    [TestMethod]
    public async Task RedundantPermissionsAreReportedSeparatelyFromInvalidPermissions()
    {
        var diagnostics = await Analyze(
            "PCL.Core",
            /* language=CSHARP */
            """
            using OS = System.OperatingSystem;
            using PCL.Core.Platform;
            class Model
            {
                [AllowPlatformApi(typeof(OS), nameof(OS.IsLinux), "选择路径")]
                [AllowPlatformApi(typeof(OS), nameof(OS.IsLinux), "重复声明")]
                [AllowPlatformApi(typeof(OS), nameof(OS.IsWindows), "未使用")]
                [AllowPlatformKind("未使用")]
                bool Check() => OS.IsLinux();
            }
            """,
            Declarations);
        Assert.AreSequenceEqual(
            ["PCL1009", "PCL1008", "PCL1008"],
            [.. diagnostics.Select(d => d.Id)]);
        Assert.AreSequenceEqual([6, 7, 8], [.. diagnostics.Select(Line)]);
    }

    private static int Line(Diagnostic diagnostic)
    {
        return diagnostic.Location.GetLineSpan().StartLinePosition.Line + 1;
    }

    private static async Task<Diagnostic[]> Analyze(
        string assembly,
        string source,
        string support = "")
    {
        var compilation = CSharpCompilation.Create(
            assembly,
            [
                CSharpSyntaxTree.ParseText(source, path: "Input.cs"),
                CSharpSyntaxTree.ParseText(support, path: "Support.cs")
            ],
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(d => d.ToString())));
        var diagnostics = await compilation
            .WithAnalyzers(
            [
                new PlatformBoundaryAnalyzer()
            ])
            .GetAnalyzerDiagnosticsAsync();
        return [.. diagnostics.OrderBy(d => d.Location.SourceSpan.Start)];
    }
}
