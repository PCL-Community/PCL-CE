using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.Minecraft.Versioning;
using PCL.Install.Selection;

namespace PCL.Views.Pages.Download;

/// <summary>
/// 安装加载器选择协调器：仅负责卡片宿主生命周期、静态加载器订阅与刷新编排， 所有具体加载器的适用性、报错、排序、渲染与选择行为均委托给注入的
/// <see cref="IInstallLoaderCardModule" />。
/// </summary>
internal sealed class InstallLoaderSelector : IDisposable
{
    private readonly IAutoApiSelector _autoApiSelector;
    private readonly InstallLoaderAutoSelectFlags _autoFlags = new();
    private readonly List<CardState> _cards = [];
    private readonly Action _changed;
    private readonly ILoaderCompatibilityEvaluator _compatibility;
    private readonly InstallLoaderCardContext _context;
    private readonly IForgeVersionLoaderController _forgeController;
    private readonly StackPanel _host;
    private readonly IExistingInstanceSelectionHydrator _hydrator;

    private readonly List<(Loading.LoaderBase Loader,
            Loading.LoaderBase.OnStateChangedUiEventHandler Handler)>
        _listSubscriptions = [];

    private readonly IReadOnlyList<IInstallLoaderCardModule> _modules;
    private readonly HashSet<InstallLoaderKind> _pending = [];

    private bool _active;
    private bool _isInstalling;
    private bool _updating;

    public InstallLoaderSelector(
        StackPanel host,
        Action changed,
        IReadOnlyList<IInstallLoaderCardModule> modules,
        ILoaderCompatibilityEvaluator compatibility,
        IAutoApiSelector autoApiSelector,
        IExistingInstanceSelectionHydrator hydrator,
        IForgeVersionLoaderController forgeController,
        InstallLoaderSelection? selection = null)
    {
        _host = host;
        _changed = changed;
        _modules = modules;
        _compatibility = compatibility;
        _autoApiSelector = autoApiSelector;
        _hydrator = hydrator;
        _forgeController = forgeController;
        Selection = selection ?? new InstallLoaderSelection();
        _context = new InstallLoaderCardContext(
            () => MinecraftName,
            () => _isInstalling,
            Selection,
            _autoFlags,
            () => _forgeController.CurrentLoader,
            SelectEntry,
            url => LauncherUi.Interaction?.OpenWebsite(url));
    }

    public string? MinecraftName { get; private set; }

    public string? MinecraftJsonUrl { get; private set; }

    public InstallLoaderSelection Selection { get; }

    internal IReadOnlyList<CardState> Cards => _cards;

    public void Dispose()
    {
        Deactivate();
        _cards.Clear();
        _host.Children.Clear();
    }

    public void Activate()
    {
        if (_active)
            return;
        _active = true;
        foreach (var card in _cards)
            card.Host.Title = Lang.Text(card.Module.Metadata.TitleKey);
        LocalizationService.LanguageChanged += RefreshLocalizedText;
        SubscribeStaticLoaders();
        _forgeController.Activate(() => RefreshKind(InstallLoaderKind.Forge));
    }

    public void Deactivate()
    {
        if (!_active)
            return;
        _active = false;
        _pending.Clear();
        LocalizationService.LanguageChanged -= RefreshLocalizedText;
        UnsubscribeStaticLoaders();
        _forgeController.Deactivate();
    }

    public void SetMinecraft(
        string? minecraftName,
        string? minecraftJsonUrl,
        bool resetSelection = true,
        bool forceRestartLoaders = true,
        bool restoreOptiFabric = false)
    {
        var versionChanged = !string.Equals(MinecraftName, minecraftName, StringComparison.Ordinal);
        MinecraftName = minecraftName;
        MinecraftJsonUrl = minecraftJsonUrl;
        if (versionChanged || resetSelection)
        {
            Selection.Clear();
            _autoFlags.Reset();
        }

        StartListLoaders(forceRestartLoaders, restoreOptiFabric);
        RefreshAll();
    }

    public void SetInstalling(bool installing)
    {
        _isInstalling = installing;
        foreach (var card in _cards)
            card.Host.IsEnabled = !installing;
    }

    public void RefreshAll()
    {
        _pending.Clear();
        if (MinecraftName is not null)
        {
            TryAutoSelectApis(out _);
            EnsureBuilt();
        }

        foreach (var card in _cards)
            RefreshCard(card);
        NotifyChanged();
    }

    /// <summary>折叠所有加载器卡片（WPF 进入选择页时的行为）。</summary>
    public void CollapseAll()
    {
        foreach (var card in _cards)
            card.Host.IsSwapped = true;
    }

    public void ClearAll()
    {
        Selection.Clear();
        _autoFlags.MarkAllHandled();
        foreach (var card in _cards)
            RefreshCard(card);
        NotifyChanged();
    }

    public void ApplyExisting(McInstance instance)
    {
        _hydrator.ApplyExistingLoaders(instance, Selection, _autoFlags);
        RefreshAll();
    }

    public IReadOnlyList<string> GetWarnings()
    {
        return _compatibility.FormatWarnings(GetWarningFlags());
    }

    public InstallLoaderWarningState GetWarningFlags()
    {
        return _compatibility.EvaluateWarnings(MinecraftName, Selection);
    }

    private void EnsureBuilt()
    {
        var index = 0;
        foreach (var module in _modules)
        {
            if (index < _cards.Count && _cards[index].Module == module)
            {
                index++;
                continue;
            }

            if (!module.IsApplicable(MinecraftName!, Selection))
                continue;

            var meta = module.Metadata;
            var host = new InstallLoaderCard
            {
                IsEnabled = !_isInstalling,
                Title = Lang.Text(meta.TitleKey)
            };
            host.SetBodyMargin(meta.BodyMargin);

            var state = new CardState
            {
                Module = module,
                Host = host
            };
            host.Clear += (_, _) =>
            {
                if (_isInstalling)
                    return;
                module.Clear(Selection, _autoFlags);
                host.IsSwapped = true;
                RefreshAll();
            };
            host.PreviewSwap += (_, args) =>
            {
                if (!host.IsSwapped)
                    return;
                if (GetCardError(state) is not null)
                {
                    args.handled = true;
                    return;
                }

                BuildBody(state);
            };
            _cards.Insert(index, state);
            _host.Children.Insert(index++, host);
        }
    }

    private void RefreshCard(CardState card)
    {
        var applicable = MinecraftName is not null
            && card.Module.IsApplicable(MinecraftName, Selection);
        card.Host.IsVisible = applicable;
        if (!applicable)
        {
            card.Host.IsSwapped = true;
            return;
        }

        var selected = card.Module.GetSelectedText(Selection, MinecraftName);
        var error = GetCardError(card);
        var canExpand = error is null;
        if (!canExpand && !card.Host.IsSwapped)
            card.Host.IsSwapped = true;

        card.Host.MainSwap?.IsVisible = canExpand;
        card.SetSelected(selected is not null);
        card.Info.Text = selected ?? error ?? Lang.Text("Download.Install.State.CanAdd");

        if (!card.Host.IsSwapped)
        {
            BuildBody(card);
        }
        else if (card.BodyBuilt
                 && !Equals(card.BodySignature, card.Module.ComputeBodySignature(_context)))
        {
            card.Body.Children.Clear();
            card.BodyBuilt = false;
            card.BodySignature = null;
        }
    }

    private string? GetCardError(CardState card)
    {
        if (MinecraftName is null)
            return null;

        var conflict = _compatibility.GetMainLoaderConflict(card.Kind, Selection);
        if (conflict is not null)
            return Lang.Text("Download.Install.Compat.IncompatibleWithLoader", conflict);

        return card.Module.GetError(_context);
    }

    private void BuildBody(CardState card)
    {
        var signature = card.Module.ComputeBodySignature(_context);
        if (card.BodyBuilt && Equals(card.BodySignature, signature))
            return;

        var body = card.Body;
        body.Children.Clear();

        if (_isInstalling)
        {
            var loading = new TextBlock
            {
                Opacity = 0.7d,
                Margin = new Thickness(6d, 4d, 0d, 4d)
            };
            loading.SetLocalizedValue(TextBlock.TextProperty, "Download.Install.State.Loading");
            body.Children.Add(loading);
        }
        else if (!card.Module.PopulateBody(body, _context))
        {
            var empty = new TextBlock
            {
                Margin = new Thickness(6d, 4d, 0d, 4d),
                Opacity = 0.7d
            };
            empty.SetLocalizedValue(
                TextBlock.TextProperty,
                "Download.Install.State.NoAvailableVersion");
            body.Children.Add(empty);
        }

        if (card.Module.Metadata.AppendBottomSpacer)
            body.Children.Add(
                new Border
                {
                    Height = 18d
                });

        card.BodyBuilt = true;
        card.BodySignature = signature;
    }

    private void SelectEntry(InstallLoaderKind kind, object entry)
    {
        var card = _cards.FirstOrDefault(item => item.Kind == kind);
        if (_isInstalling || card is null || GetCardError(card) is not null)
            return;

        card.Module.Select(entry, Selection, _autoFlags);
        card.Host.IsSwapped = true;
        RefreshAll();
    }

    private bool TryAutoSelectApis(out IReadOnlyList<InstallLoaderKind> selected)
    {
        selected = [];
        if (_updating
            || MinecraftName is null
            || (Selection.FabricVersion is null && Selection.LegacyFabricVersion is null))
            return false;

        _updating = true;
        try
        {
            selected = _autoApiSelector.TryAutoSelect(
                MinecraftName,
                Selection,
                _autoFlags,
                CompDownloadLoaders.DlFabricApiLoader.output,
                CompDownloadLoaders.DlLegacyFabricApiLoader.output,
                CompDownloadLoaders.DlOptiFabricLoader.output);
        }
        finally
        {
            _updating = false;
        }

        return selected.Count > 0;
    }

    private void RefreshKind(InstallLoaderKind kind)
    {
        var card = _cards.FirstOrDefault(item => item.Kind == kind);
        if (card is not null)
            RefreshCard(card);
    }

    private void StartListLoaders(bool forceRestart, bool restoreOptiFabric)
    {
        if (MinecraftName is null)
            return;

        var source = Config.Download.VersionListSource;
        foreach (var module in _modules)
        {
            var kind = module.Metadata.Kind;
            if (kind is InstallLoaderKind.FabricApi
                or InstallLoaderKind.LegacyFabricApi
                or InstallLoaderKind.OptiFabric)
                continue;
            if (!module.IsApplicable(MinecraftName, Selection))
                continue;

            if (kind == InstallLoaderKind.Forge)
            {
                _forgeController.Start(MinecraftName, forceRestart);
                continue;
            }

            module.GetListLoader(_context)?.Start(source, forceRestart);
            switch (kind)
            {
                case InstallLoaderKind.Fabric:
                {
                    CompDownloadLoaders.DlFabricApiLoader.Start(source, forceRestart);
                    if (restoreOptiFabric
                        || (!McLoaderVersionPolicy.IsOptiFineIncompatibleWithFabric(MinecraftName)
                            && !McLoaderVersionPolicy.RequiresOptiFabricOrigins(MinecraftName)))
                        CompDownloadLoaders.DlOptiFabricLoader.Start(source, forceRestart);
                    break;
                }
                case InstallLoaderKind.LegacyFabric:
                {
                    CompDownloadLoaders.DlLegacyFabricApiLoader.Start(source, forceRestart);
                    break;
                }
            }
        }
    }

    private void SubscribeStaticLoaders()
    {
        foreach (var module in _modules)
        {
            var kind = module.Metadata.Kind;
            if (kind == InstallLoaderKind.Forge || module.GetListLoader(_context) is not { } loader)
                continue;
            Loading.LoaderBase.OnStateChangedUiEventHandler handler = (_, state, _) =>
            {
                if (!_active
                    || MinecraftName is null
                    || state is not (LoadState.Loading or LoadState.Finished or LoadState.Failed))
                    return;
                if (_pending.Add(kind) && _pending.Count == 1)
                    Dispatcher.UIThread.Post(RefreshPending);
            };
            loader.OnStateChangedUi += handler;
            _listSubscriptions.Add((loader, handler));
        }
    }

    private void RefreshPending()
    {
        if (!_active || MinecraftName is null || _pending.Count == 0)
            return;

        IReadOnlyList<InstallLoaderKind> selected = [];
        var changed = (_pending.Contains(InstallLoaderKind.FabricApi)
                || _pending.Contains(InstallLoaderKind.LegacyFabricApi)
                || _pending.Contains(InstallLoaderKind.OptiFabric))
            && TryAutoSelectApis(out selected);
        if (changed)
            foreach (var kind in selected)
                _pending.Add(kind);

        foreach (var card in _cards.Where(card => _pending.Contains(card.Kind)))
            RefreshCard(card);
        _pending.Clear();
        if (changed)
            NotifyChanged();
    }

    private void RefreshLocalizedText()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(RefreshLocalizedText);
            return;
        }

        foreach (var card in _cards)
        {
            card.Host.Title = Lang.Text(card.Module.Metadata.TitleKey);
            if (card.Host.IsVisible)
                RefreshCard(card);
        }
    }

    private void UnsubscribeStaticLoaders()
    {
        foreach (var (loader, handler) in _listSubscriptions)
            loader.OnStateChangedUi -= handler;
        _listSubscriptions.Clear();
    }

    private void NotifyChanged()
    {
        if (!_updating)
            _changed();
    }

    internal sealed class CardState
    {
        public bool BodyBuilt;
        public object? BodySignature;
        public required InstallLoaderCard Host;
        public required IInstallLoaderCardModule Module;

        private bool _selected;

        public InstallLoaderKind Kind => Module.Metadata.Kind;

        public StackPanel Body => Host.Body;

        public TextBlock Info => Host.Info;

        public void SetSelected(bool selected)
        {
            if (_selected == selected) return;
            _selected = selected;
            var meta = Module.Metadata;
            if (selected)
                Host.SetLogo(
                    $"{LauncherPaths.ImageRoot}{meta.LogoRelativePath}",
                    meta.LogoHeight,
                    meta.LogoMargin);
            else
                Host.Logo.IsVisible = false;
            Host.ClearButton.IsVisible = selected;
            Host.SetStatusSelected(selected);
        }
    }
}