using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Data;
using Avalonia.Threading;
using PCL.Core.App.Localization;

namespace PCL;

/// <summary>用委托按需生成本地化文本的绑定源；语言变更时通知绑定重新求值。</summary>
public sealed class LocalizedText : INotifyPropertyChanged
{
    private const int PruneInterval = 64;

    private static readonly ConditionalWeakTable<
        AvaloniaObject,
        Dictionary<AvaloniaProperty, LocalizedText>> Instances = new();

    private static readonly List<WeakReference<LocalizedText>> All = [];
    private static int _bindCount;

    private static readonly PropertyChangedEventArgs ValueChanged = new(nameof(Value));
    private BindingExpressionBase? _expression;
    private Func<string> _factory = () => string.Empty;

    static LocalizedText()
    {
        LocalizationService.LanguageChanged += _OnLanguageChanged;
    }

    private LocalizedText()
    {
    }

    public string Value => _factory();

    public event PropertyChangedEventHandler? PropertyChanged;

    public static void Bind(
        AvaloniaObject target,
        AvaloniaProperty property,
        Func<string> factory)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(factory);

        var sources = Instances.GetOrCreateValue(target);
        if (!sources.TryGetValue(property, out var source))
        {
            source = new LocalizedText();
            sources[property] = source;
            All.Add(new WeakReference<LocalizedText>(source));
            if (++_bindCount % PruneInterval == 0) PruneDeadSources();
        }

        source._factory = factory;
        if (source._expression is { } expression
            && ReferenceEquals(
                BindingOperations.GetBindingExpressionBase(target, property),
                expression))
        {
            source._RaiseChanged();
            return;
        }

        source._expression = target.Bind(
            property,
            new Binding(nameof(Value))
            {
                Source = source,
                Mode = BindingMode.OneWay
            });
    }

    public static bool TryBind(
        AvaloniaObject target,
        string propertyName,
        Func<string> factory)
    {
        var property = LocalizationBindingExtensions.FindAvaloniaProperty(
            target.GetType(),
            propertyName);
        if (property is null) return false;
        Bind(target, property, factory);
        return true;
    }

    private static void PruneDeadSources()
    {
        All.RemoveAll(static reference => !reference.TryGetTarget(out _));
    }

    private static void _OnLanguageChanged()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(_OnLanguageChanged);
            return;
        }

        PruneDeadSources();
        for (var i = All.Count - 1; i >= 0; i--)
            if (All[i].TryGetTarget(out var source))
                source._RaiseChanged();
    }

    private void _RaiseChanged()
    {
        PropertyChanged?.Invoke(this, ValueChanged);
    }
}