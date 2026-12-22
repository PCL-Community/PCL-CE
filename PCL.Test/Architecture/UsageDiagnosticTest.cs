using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Analyzers;
using static PCL.Test.Analyzers.DiagnosticTestHost;

namespace PCL.Test.Analyzers;

[TestClass]
public sealed class UsageDiagnosticTest
{
    private const string Dictionary =
        /* language=AXAML */
        """
        <ResourceDictionary xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <String x:Key="Common.Plain">{{0}}</String>
          <String x:Key="Common.Format">{{0}} {1,5:N2} {1}</String>
          <Int32 x:Key="Common.Number">42</Int32>
        </ResourceDictionary>
        """;

    [TestMethod]
    public async Task LocalizedCallsUseConstantKeysAndResolvedOverloads()
    {
        var diagnostics = await Analyze(
            /* language=CSHARP */
            """
            using L = PCL.Core.App.Localization.Lang;
            using static PCL.Core.App.Localization.Lang;
            class View
            {
                void Show(string dynamicKey, object[] args)
                {
                    const string prefix = "Common.";
                    _ = Text(prefix + "Missing");
                    _ = L.Text(" ");
                    _ = Text(prefix + "Plain");
                    _ = Text(dynamicKey);
                    _ = L.Template("Common.Format");
                    _ = Text("Common.Format");
                    _ = L.Text("Common.Format", 1);
                    _ = Text("Common.Format", 1, 2);
                    _ = Text("Common.Format", args);
                    _ = Text(args: new object[] { 1 }, key: "Common.Format");
                    _ = Text("Common.Format", [1, 2]);
                    _ = L.Template("Missing");
                }
            }
            """,
            new LocalizationAnalyzer(),
            Dictionary);
        Assert.AreSequenceEqual(
            ["PCL4002", "PCL4004", "PCL4003", "PCL4003", "PCL4003", "PCL4002"],
            [.. diagnostics.Select(d => d.Id)]);
        Assert.AreSequenceEqual(
            [8, 9, 13, 14, 17, 19],
            [.. diagnostics.Select(d => d.Location.GetLineSpan().StartLinePosition.Line + 1)]);
    }

    [TestMethod]
    public async Task LocalizedAttributesAreCheckedAtTheirDeclarations()
    {
        var diagnostics = await Analyze(
            /* language=CSHARP */
            """
            using PCL.Core.App.Localization;
            partial class Model
            {
                [LocalizedProperty("Common.Other")] public partial string Title { get; }
                [LocalizedProperty("Common.Format")] public partial string Caption { get; }
                [LocalizedProperty("Common.Plain")] public partial string Name { get; }
                [LocalizedProperty(" ")] public string Blank => "";
                [LocalizedProperty(null)] public partial string Null { get; }
                [LocalizedProperty("Common.Number")] public partial string Number { get; }
                public string Label => Lang.Text("Common.Number");
            }
            """,
            new LocalizationAnalyzer(),
            Dictionary);
        Assert.AreSequenceEqual(
            ["PCL4002", "PCL4003", "PCL4004", "PCL4004", "PCL4002", "PCL4002"],
            [.. diagnostics.Select(d => d.Id)]);
    }

    [TestMethod]
    public async Task DispatcherRequiresCompletionOfTheInnerTask()
    {
        var diagnostics = await Analyze(
            /* language=CSHARP */
            """
            using System;
            using System.Threading.Tasks;
            using PCL.Core.Platform;
            class View
            {
                async Task Run(IUiDispatcher dispatcher)
                {
                    await dispatcher.InvokeAsync((Action)(async () => await Task.Yield()));
                    await dispatcher.InvokeAsync(() => Task.CompletedTask);
                    await dispatcher.InvokeAsync(async () => await Task.Yield()).ConfigureAwait(false);
                    await await dispatcher.InvokeAsync(() => Task.CompletedTask);
                    await dispatcher.InvokeAsync(() => Task.CompletedTask).Unwrap();
                    await dispatcher.InvokeAsync(() => 1);
                    var inner = await dispatcher.InvokeAsync(() => Task.FromResult(1));
                    await inner;
                }
            }
            """,
            new AsyncUsageAnalyzer());
        Assert.AreSequenceEqual(
            ["PCL5002", "PCL5003", "PCL5003"],
            [.. diagnostics.Select(d => d.Id)]);
        Assert.AreEqual(DiagnosticSeverity.Error, diagnostics[0].Severity);
        Assert.AreEqual(DiagnosticSeverity.Warning, diagnostics[1].Severity);
    }

    [TestMethod]
    public async Task DispatcherReportsLossOfTheInnerTaskThroughConversion()
    {
        var diagnostics = await Analyze(
            /* language=CSHARP */
            """
            using System.Threading.Tasks;
            using PCL.Core.Platform;
            class View
            {
                Task Lost(IUiDispatcher d) => d.InvokeAsync(() => Task.Delay(1));
                Task<Task> Forward(IUiDispatcher d) => d.InvokeAsync(() => Task.Delay(1));
                Task Unwrap(IUiDispatcher d) => d.InvokeAsync(() => Task.Delay(1)).Unwrap();
                async Task Run(IUiDispatcher d)
                {
                    Task queued = d.InvokeAsync(() => Task.FromResult(2));
                    await queued;
                    await d?.InvokeAsync(() => Task.Delay(1));
                    Task inner = await d.InvokeAsync(() => Task.FromResult(2));
                    await inner;
                }
                Task Optional(IUiDispatcher d) =>
                    d?.InvokeAsync(() => Task.Delay(1)) ?? Task.CompletedTask;
                Task OptionalUnwrap(IUiDispatcher d) => d.InvokeAsync(() => Task.Delay(1))?.Unwrap();
            }
            """,
            new AsyncUsageAnalyzer());
        Assert.AreSequenceEqual(
            ["PCL5003", "PCL5003", "PCL5003", "PCL5003"],
            [.. diagnostics.Select(d => d.Id)]);
        Assert.AreSequenceEqual(
            [5, 10, 12, 17],
            [.. diagnostics.Select(d => d.Location.GetLineSpan().StartLinePosition.Line + 1)]);
    }

    [TestMethod]
    public async Task SubscriptionsMayBeStoredReturnedOrDisposedImmediately()
    {
        var diagnostics = await Analyze(
            /* language=CSHARP */
            """
            using System;
            using System.Threading.Tasks;
            using PCL.Core.App.EventBus;
            class Listener
            {
                IDisposable Listen()
                {
                    EventBusService.Subscribe<EventDataBase>("a", e => Task.CompletedTask);
                    _ = EventBusService.Subscribe<EventDataBase>("b", e => Task.CompletedTask);
                    using var scoped = EventBusService.Subscribe<EventDataBase>("c", e => Task.CompletedTask);
                    return EventBusService.Subscribe<EventDataBase>("d", e => Task.CompletedTask);
                }
            }
            """,
            new AsyncUsageAnalyzer());
        Assert.AreSequenceEqual(["PCL5001", "PCL5001"], [.. diagnostics.Select(d => d.Id)]);
    }
}