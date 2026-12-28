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
    private string? _appliedCurrentLanguage;

    private ResourceDictionary? _baseResources;
    private ResourceDictionary? _currentResources;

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
            var isSameBase = string.Equals(
                _appliedBaseLanguage,
                baseLanguageCode,
                StringComparison.OrdinalIgnoreCase);
            var isSameCurrent = string.Equals(
                _appliedCurrentLanguage,
                currentLanguageCode,
                StringComparison.OrdinalIgnoreCase);
            if (isSameBase && isSameCurrent) return;

            var baseResources = isSameBase ? _baseResources : _LoadLanguage(baseLanguageCode);
            var currentResources = string.IsNullOrWhiteSpace(currentLanguageCode)
                || string.Equals(
                    baseLanguageCode,
                    currentLanguageCode,
                    StringComparison.OrdinalIgnoreCase)
                    ? null
                    : _LoadLanguage(currentLanguageCode);

            if (baseResources is null && currentResources is null) return;

            var merged = app.Resources.MergedDictionaries;
            if (_currentResources is not null)
                merged.Remove(_currentResources);
            if (!isSameBase)
            {
                if (_baseResources is not null)
                    merged.Remove(_baseResources);
                if (baseResources is not null)
                    merged.Add(baseResources);
            }

            if (currentResources is not null)
                merged.Add(currentResources);
            _baseResources = baseResources;
            _currentResources = currentResources;
            _appliedBaseLanguage = baseResources is null ? null : baseLanguageCode;
            _appliedCurrentLanguage = currentResources is null ? null : currentLanguageCode;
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