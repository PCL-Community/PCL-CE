using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.SourceGenerators;
using static PCL.Test.Analyzers.DiagnosticTestHost;

namespace PCL.Test.Analyzers;

[TestClass]
public sealed class GeneratorDiagnosticTest
{
    [TestMethod]
    public void DuplicateKeysPointToBothDeclarationsAcrossGroups()
    {
        var diagnostics = Generate(
            /* language=CSHARP */
            """
            using PCL.Core.App.Configuration;
            namespace Sample;
            static partial class Options
            {
                [ConfigItem<int>("Count", 1)]
                public static partial int First { get; set; }
                [ConfigGroup("Local")]
                partial class Group
                {
                    [ConfigItem<int>("Count", 2, ConfigSource.Local)]
                    public partial int Second { get; set; }
                }
            }
            """,
            new ConfigGenerator());
        var duplicate = diagnostics.Single();
        Assert.AreEqual("PCL2001", duplicate.Id);
        Assert.AreEqual(
            5,
            duplicate.AdditionalLocations.Single().GetLineSpan().StartLinePosition.Line);
        Assert.AreEqual(10, duplicate.Location.GetLineSpan().StartLinePosition.Line);
    }

    [TestMethod]
    public void ConfigValueTypesIncludeTheValueInsideArgConfig()
    {
        var diagnostics = Generate(
            /* language=CSHARP */
            """
            using PCL.Core.App.Configuration;
            namespace Sample;
            class Value(int count);
            partial class Options
            {
                [ConfigItem<int>(" ", 0)] public static partial int Empty { get; set; }
                [ConfigItem<int>("Wrong", 0)] public static partial ArgConfig<string> Wrong { get; }
                [ConfigItem<int>("Valid", 0)] public static partial ArgConfig<int> Valid { get; }
                [ConfigItem<bool>("Plain", false)] public static bool Plain { get; set; }
                [AnyConfigItem<Value>("Object")] public static partial Value Item { get; set; }
                [RegisterConfigEvent] public static int Incorrect => 0;
                [RegisterConfigEvent] public ConfigEventRegistry NonStatic => null;
                [RegisterConfigEvent] public static ConfigEventRegistry Event => null;
            }
            """,
            new ConfigGenerator());
        Assert.AreSequenceEqual(
            ["PCL2002", "PCL2003", "PCL2004", "PCL2005", "PCL2006", "PCL2006"],
            [.. diagnostics.Select(d => d.Id)]);
    }

    [TestMethod]
    public void InvalidCallbacksAreReportedAtTheService()
    {
        var diagnostics = Generate(
            /* language=CSHARP */
            """
            using System;
            using System.Threading.Tasks;
            using PCL.Core.App.IoC;
            namespace Sample;
            [LifecycleScope("sample", "Sample")]
            partial class Service
            {
                [LifecycleStart] void Start(int argument) { }
                [LifecycleStop] Task Stop() => Task.CompletedTask;
                [LifecycleCommandHandler("run")] Task Command() => Task.CompletedTask;
                [LifecycleDependencyInjection("test", AttributeTargets.Method)] void Bind() { }
                [DependencyInjectionPoint("test")] void Collect() { }
                [LifecycleStart, LifecycleStop] void Both() { }
                [LifecycleStop] async void Cleanup() => await Task.Yield();
                [LifecycleStart] Task<int> Result() => Task.FromResult(0);
            }
            """,
            new LifecycleScopeGenerator());
        Assert.AreSequenceEqual(
            ["PCL3001", "PCL3002", "PCL3003", "PCL3003", "PCL3004", "PCL3005", "PCL3001"],
            [.. diagnostics.Select(d => d.Id)]);
    }

    [TestMethod]
    public void PartialInjectionPointsAreGeneratedOnceRegardlessOfAttributePlacement()
    {
        var diagnostics = Generate(
            /* language=CSHARP */
            """
            using System;
            using System.Runtime.CompilerServices;
            using PCL.Core.App.IoC;
            namespace Sample;
            [DependencyCollector<Action>("hook", AttributeTargets.Method)]
            sealed class HookAttribute : Attribute;
            partial class Service
            {
                [Hook] public static void Handler() { }
                [DependencyInjectionPoint("hook", false)] private partial void Bind(Action run);
                [MethodImpl(MethodImplOptions.AggressiveInlining)] private partial void Bind(Action run) { }
                private partial void Other(Action run);
                [DependencyInjectionPoint("hook", false)] private partial void Other(Action run) { }
                void Invoke()
                {
                    Bind_InvokeInjection_Hook();
                    Other_InvokeInjection_Hook();
                }
            }
            """,
            new LifecycleScopeGenerator(),
            new DependencyCollectorGenerator());
        Assert.IsEmpty(diagnostics);
    }

    [TestMethod]
    public void InjectionValidatesRegisteredTargetsAndKeepsAutomaticCallsCompilable()
    {
        var diagnostics = Generate(
            /* language=CSHARP */
            """
            using System;
            using PCL.Core.App.IoC;
            namespace Sample;
            [DependencyCollector<Action>("hook", AttributeTargets.Method | AttributeTargets.Property)]
            sealed class HookAttribute : Attribute;
            [DependencyCollector<Action>("empty", AttributeTargets.Method | AttributeTargets.Property)]
            sealed class EmptyAttribute : Attribute;
            [DependencyCollector<Action>("property", AttributeTargets.Method | AttributeTargets.Property)]
            sealed class ValueAttribute : Attribute;
            [LifecycleScope("test", "Test")]
            partial class Service
            {
                [Hook] public static void Handler() { }
                [Value] public static Action Value => Handler;
                [DependencyInjectionPoint("hook")] void Bind(Action run) { }
                [DependencyInjectionPoint("hook")] void Wrong(PropertyAccessor<Action> value) { }
                [DependencyInjectionPoint("property")] void Read(PropertyAccessor<Action> value) { }
                [DependencyInjectionPoint("empty")] void Future(PropertyAccessor<Action> value) { }
            }
            """,
            new LifecycleScopeGenerator(),
            new DependencyCollectorGenerator());
        var diagnostic = diagnostics.Single();
        Assert.AreEqual("PCL3003", diagnostic.Id);
        Assert.Contains("Wrong", diagnostic.GetMessage());
    }

    [TestMethod]
    public void InjectionChecksCollectorTypesEvenWhenNoDependenciesAreRegistered()
    {
        var diagnostics = Generate(
            /* language=CSHARP */
            """
            using System;
            using System.Collections.Immutable;
            using PCL.Core.App.IoC;
            namespace Sample;
            [DependencyCollector<Action>("actions", AttributeTargets.Method)]
            sealed class HookAttribute(string name) : Attribute;
            [LifecycleScope("sample", "Sample")]
            partial class Service
            {
                [DependencyInjectionPoint("actions")] void One(Action run, string name) { }
                [DependencyInjectionPoint("actions", false)] void Wrong(Action run, int name) { }
                [LifecycleDependencyInjection("actions", AttributeTargets.Method)]
                void All(ImmutableList<(Action run, string name)> items) { }
                [LifecycleDependencyInjection("actions", AttributeTargets.Method)]
                void Mismatch(ImmutableList<Action> items) { }
            }
            """,
            new LifecycleScopeGenerator(),
            new DependencyCollectorGenerator());
        Assert.AreSequenceEqual(["PCL3003", "PCL3003"], [.. diagnostics.Select(d => d.Id)]);
        Assert.Contains("Wrong", diagnostics[0].GetMessage());
        Assert.Contains("Mismatch", diagnostics[1].GetMessage());
    }

    [TestMethod]
    public void MultipleInjectionPointsValidateEachIdentifierAndRejectConflictingNames()
    {
        var diagnostics = Generate(
            /* language=CSHARP */
            """
            using System;
            using PCL.Core.App.IoC;
            namespace Sample;
            [DependencyCollector<Action>("open", AttributeTargets.Method)]
            [DependencyCollector<Action>("close", AttributeTargets.Method)]
            sealed class HookAttribute : Attribute;
            [DependencyCollector<Action<int>>("change", AttributeTargets.Method)]
            sealed class ChangeAttribute : Attribute;
            [LifecycleScope("sample", "Sample")]
            partial class Service
            {
                [DependencyInjectionPoint("open"), DependencyInjectionPoint("close")]
                void Listen(Action hook) { }
                [DependencyInjectionPoint("open"), DependencyInjectionPoint("change")]
                void Incompatible(Action hook) { }
                [DependencyInjectionPoint("on-open"), DependencyInjectionPoint("OnOpen")]
                void Conflict(Action hook) { }
                [DependencyInjectionPoint("on/open")]
                void InvalidIdentifier(Action hook) { }
            }
            """,
            new LifecycleScopeGenerator(),
            new DependencyCollectorGenerator());
        Assert.AreSequenceEqual(
            ["PCL3003", "PCL3004", "PCL3001"],
            [.. diagnostics.Select(d => d.Id)]);
        Assert.Contains("Incompatible", diagnostics[0].GetMessage());
        Assert.Contains("Conflict", diagnostics[1].GetMessage());
    }

    [TestMethod]
    public void LocalizedPropertiesRequireReadOnlyStringGetters()
    {
        var diagnostics = Generate(
            /* language=CSHARP */
            """
            using PCL.Core.App.Localization;
            namespace Sample;
            partial class Model
            {
                [LocalizedProperty("One")] public partial string One { get; }
                [LocalizedProperty("Two")] public partial int Two { get; }
                [LocalizedProperty("Three")] public string Three => "";
                [LocalizedProperty(" ")] public partial string Four { get; }
            }
            """,
            new LocalizedPropertyGenerator());
        Assert.AreSequenceEqual(
            ["PCL4001", "PCL4001"],
            [.. diagnostics.Select(d => d.Id)]);
    }
}