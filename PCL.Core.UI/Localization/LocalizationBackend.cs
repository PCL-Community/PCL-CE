using System.Diagnostics;
using System.Xml;
using Avalonia;
using Avalonia.Controls;
using PCL.Core.App.IoC;
using PCL.Core.App.Localization;
using PCL.Core.Logging;
using PCL.Core.Platform;

namespace PCL.Core.UI;

public sealed class LocalizationBackend(IUiDispatcher dispatcher) : ILocalizationBackend
{
    private const string ModuleName = "Localization";

    private readonly IUiDispatcher _dispatcher =
        dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));

    private readonly Lock _stateLock = new();
    private string? _appliedBaseLanguage;
    private List<(string Code, ResourceDictionary Dictionary)> _languageResources = [];

    public string? TryFindResource(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;

        if (Application.Current is { } app && app.TryFindResource(key, out var value))
            return value as string;
        return Lifecycle.CurrentApplication?.TryFindResource(key) as string;
    }

    public void ApplyLanguageResources(string baseLanguageCode, string? currentLanguageCode)
    {
        _dispatcher.Invoke(() => _ApplyLanguageResources(baseLanguageCode, currentLanguageCode));
    }

    /// <summary>应用容器就绪后先加载基础语言。加载流程中较早的 <see cref="Lang.Text" /> 调用 早于本地化服务的 Loaded 阶段，需要基础语言先行就位。</summary>
    public void EnsureBaseLanguage()
    {
        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.Invoke(EnsureBaseLanguage);
            return;
        }

        lock (_stateLock)
        {
            if (_appliedBaseLanguage is not null) return;
        }

        ApplyLanguageResources(LocalizationService.DefaultLanguageCode, null);
    }

    private void _ApplyLanguageResources(string baseLanguageCode, string? currentLanguageCode)
    {
        if (Application.Current is not { } app) return;
        if (string.IsNullOrWhiteSpace(baseLanguageCode))
        {
            LogWrapper.Warn(ModuleName, "基础语言代码为空，已忽略本次语言资源应用");
            return;
        }

        lock (_stateLock)
        {
            var lookupOrder = LocalizationService.GetResourceLookupOrder(
                currentLanguageCode,
                baseLanguageCode);
            var shared = 0;
            while (shared < _languageResources.Count && shared < lookupOrder.Count
                && string.Equals(
                    _languageResources[shared].Code,
                    lookupOrder[lookupOrder.Count - 1 - shared],
                    StringComparison.OrdinalIgnoreCase))
                shared++;
            if (shared == lookupOrder.Count && shared == _languageResources.Count) return;

            var resources = _languageResources.GetRange(0, shared);
            for (var i = lookupOrder.Count - 1 - shared; i >= 0; i--)
            {
                var code = lookupOrder[i];
                if (_LoadLanguage(code) is { } dictionary)
                    resources.Add((code, dictionary));
            }
            if (resources.Count == 0) return;

            var merged = app.Resources.MergedDictionaries;
            for (var i = _languageResources.Count - 1; i >= shared; i--)
                merged.Remove(_languageResources[i].Dictionary);
            for (var i = shared; i < resources.Count; i++)
                merged.Add(resources[i].Dictionary);

            _languageResources = resources;
            _appliedBaseLanguage = string.Equals(
                resources[0].Code,
                baseLanguageCode,
                StringComparison.OrdinalIgnoreCase) ? baseLanguageCode : null;
        }

        Trace.WriteLine(
            $"[PCL.Core.UI] 已应用语言资源：base={baseLanguageCode}, current={currentLanguageCode ?? "<null>"}");
    }

    private static ResourceDictionary? _LoadLanguage(string languageCode)
    {
        try
        {
            var name = $"PCL.Localization.{languageCode}.axaml";
            using var stream = typeof(LocalizationBackend).Assembly.GetManifestResourceStream(name)
                ?? throw new FileNotFoundException(name);
            using var reader = XmlReader.Create(stream);
            return ReadDictionary(reader);
        }
        catch (Exception ex)
        {
            LogWrapper.Error(ex, ModuleName, $"加载语言资源字典失败：{languageCode}");
            return null;
        }
    }

    internal static ResourceDictionary ReadDictionary(XmlReader reader)
    {
        var resources = new ResourceDictionary();
        reader.ReadStartElement("ResourceDictionary", "https://github.com/avaloniaui");
        while (reader.MoveToContent() == XmlNodeType.Element)
        {
            var key = reader.GetAttribute("Key", "http://schemas.microsoft.com/winfx/2006/xaml")
                ?? throw new XmlException(reader.Name);
            var value = reader.ReadElementContentAsString(
                "String",
                "clr-namespace:System;assembly=System.Runtime");
            resources.Add(key, value);
        }

        reader.ReadEndElement();
        return resources;
    }
}