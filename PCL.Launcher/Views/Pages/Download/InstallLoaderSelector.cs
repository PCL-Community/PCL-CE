using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using PCL.Core.App.Localization;
using PCL.Install.Selection;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Download;

/// <summary>
/// 安装加载器选择协调器：仅负责卡片宿主生命周期、静态加载器订阅与刷新编排，
/// 所有具体加载器的适用性、报错、排序、渲染与选择行为均委托给注入的 <see cref="IInstallLoaderCardModule" />。
/// </summary>
internal sealed class InstallLoaderSelector : IDisposable
{
    private static readonly Loading.LoaderBase[] StaticListLoaders =
    [
        GameDownload.DlOptiFineListLoader,
        GameDownload.DlLiteLoaderListLoader,
        GameDownload.DlNeoForgeListLoader,
        GameDownload.DlCleanroomListLoader,
        GameDownload.DlFabricListLoader,
        GameDownload.DlLegacyFabricListLoader,
        GameDownload.DlLabyModListLoader,
        CompDownloadLoaders.DlFabricApiLoader,
        CompDownloadLoaders.DlLegacyFabricApiLoader,
        CompDownloadLoaders.DlOptiFabricLoader
    ];

    private readonly IAutoApiSelector _autoApiSelector;
    private readonly InstallLoaderAutoSelectFlags _autoFlags = new();
    private readonly List<CardState> _cards = [];
    private readonly Action _changed;
    private readonly ILoaderCompatibilityEvaluator _compatibility;
    private readonly InstallLoaderCardContext _context;
    private readonly IForgeVersionLoaderController _forgeController;
    private readonly StackPanel _host;
    private readonly IExistingInstanceSelectionHydrator _hydrator;
    private readonly List<(Loading.LoaderBase Loader, Loading.LoaderBase.OnStateChangedUiEventHandler Handler)>
        _listSubscriptions = [];
    private readonly IReadOnlyList<IInstallLoaderCardModule> _modules;

    private bool _active;
    private bool _built;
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

        _active = true;
        SubscribeStaticLoaders();
        _forgeController.Activate(() => RefreshKind(InstallLoaderKind.Forge));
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
        SubscribeStaticLoaders();
        _forgeController.Activate(() => RefreshKind(InstallLoaderKind.Forge));
    }

    public void Deactivate()
    {
        if (!_active)
            return;
        _active = false;
        UnsubscribeStaticLoaders();
        _forgeController.Deactivate();
    }

    public void SetMinecraft(
        string? minecraftName,
        string? minecraftJsonUrl,
        bool resetSelection = true,
        bool forceRestartLoaders = true)
    {
        var versionChanged = !string.Equals(MinecraftName, minecraftName, StringComparison.Ordinal);
        MinecraftName = minecraftName;
        MinecraftJsonUrl = minecraftJsonUrl;
        if (versionChanged || resetSelection)
        {
            Selection.Clear();
            _autoFlags.Reset();
        }

        if (MinecraftName is not null)
            EnsureBuilt();
        StartListLoaders(forceRestartLoaders);
        RefreshAll();
    }

    public void SetInstalling(bool installing)
    {
        _isInstalling = installing;
        foreach (var card in _cards)
            card.Card.IsEnabled = !installing;
    }

    public void RefreshAll()
    {
        if (!_built && MinecraftName is null)
        {
            NotifyChanged();
            return;
        }

        EnsureBuilt();
        foreach (var card in _cards)
            RefreshCard(card);
        if (TryAutoSelectApis(out var autoSelected))
            foreach (var kind in autoSelected)
                RefreshKind(kind);
        NotifyChanged();
    }

    /// <summary>折叠所有加载器卡片（WPF 进入选择页时的行为）。</summary>
    public void CollapseAll()
    {
        foreach (var card in _cards)
            card.Card.IsSwapped = true;
    }

    public void ClearAll()
    {
        Selection.Clear();
        _autoFlags.MarkAllHandled();
        foreach (var card in _cards)
            RefreshCard(card);
        NotifyChanged();
    }

    public void ApplyExisting(MinecraftInstance instance)
    {
        _hydrator.ApplyExistingLoaders(instance, Selection, _autoFlags);
        RefreshAll();
    }

    public IReadOnlyList<string> GetWarnings() =>
        _compatibility.FormatWarnings(GetWarningFlags());

    public InstallLoaderWarningState GetWarningFlags() =>
        _compatibility.EvaluateWarnings(MinecraftName, Selection);

    private void EnsureBuilt()
    {
        if (_built)
            return;
        _built = true;

        var existing = _host.Children.OfType<InstallLoaderCard>().ToList();
        var index = 0;
        foreach (var module in _modules)
        {
            var meta = module.Metadata;
            var host = index < existing.Count ? existing[index] : new InstallLoaderCard();
            if (index >= existing.Count)
                _host.Children.Add(host);
            index++;

            host.SetLocalizedValue(InstallLoaderCard.TitleProperty, meta.TitleKey);
            host.SetLogo(
                $"{LauncherPaths.ImageRoot}{meta.LogoRelativePath}",
                meta.LogoHeight,
                meta.LogoMargin);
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
                host.Card.IsSwapped = true;
                RefreshAll();
            };
            host.Card.PreviewSwap += (_, args) =>
            {
                if (!host.Card.IsSwapped)
                    return;
                if (GetCardError(state) is not null)
                {
                    args.handled = true;
                    return;
                }

                BuildBody(state);
            };
            _cards.Add(state);
        }
    }

    private void RefreshCard(CardState card)
    {
        var applicable = MinecraftName is not null
            && card.Module.IsApplicable(MinecraftName, Selection);
        card.Host.IsVisible = applicable;
        card.Card.IsVisible = applicable;
        if (!applicable)
        {
            card.Card.IsSwapped = true;
            return;
        }

        var selected = card.Module.GetSelectedText(Selection, MinecraftName);
        var canExpand = GetCardError(card) is null;
        if (!canExpand && !card.Card.IsSwapped)
            card.Card.IsSwapped = true;

        card.Card.MainSwap?.IsVisible = canExpand;
        card.ClearButton.IsVisible = selected is not null;
        card.Host.Logo.IsVisible = selected is not null;
        LocalizedText.Bind(
            card.Info,
            TextBlock.TextProperty,
            () => card.Module.GetSelectedText(Selection, MinecraftName)
                ?? GetCardError(card)
                ?? Lang.Text("Download.Install.State.CanAdd"));
        card.Host.SetStatusSelected(selected is not null);
        card.Host.SyncCollapsedHeader(card.Card.IsSwapped);

        if (!card.Card.IsSwapped)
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
            body.Children.Add(new Border { Height = 18d });

        card.BodyBuilt = true;
        card.BodySignature = signature;
    }

    private void SelectEntry(InstallLoaderKind kind, object entry)
    {
        var card = _cards.FirstOrDefault(item => item.Kind == kind);
        if (_isInstalling || card is null || GetCardError(card) is not null)
            return;

        card.Module.Select(entry, Selection, _autoFlags);
        card.Card.IsSwapped = true;
        RefreshAll();
        NotifyChanged();
    }

    private bool TryAutoSelectApis(out IReadOnlyList<InstallLoaderKind> selected)
    {
        selected = [];
        if (_updating || MinecraftName is null)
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

    private void StartListLoaders(bool forceRestart)
    {
        if (MinecraftName is null)
            return;

        _forgeController.Start(MinecraftName, forceRestart);
        GameDownload.DlOptiFineListLoader.Start(null, forceRestart);
        GameDownload.DlLiteLoaderListLoader.Start(null, forceRestart);
        GameDownload.DlNeoForgeListLoader.Start(null, forceRestart);
        GameDownload.DlCleanroomListLoader.Start(null, forceRestart);
        GameDownload.DlFabricListLoader.Start(null, forceRestart);
        GameDownload.DlLegacyFabricListLoader.Start(null, forceRestart);
        GameDownload.DlLabyModListLoader.Start(null, forceRestart);
        CompDownloadLoaders.DlFabricApiLoader.Start(0, forceRestart);
        CompDownloadLoaders.DlLegacyFabricApiLoader.Start(0, forceRestart);
        CompDownloadLoaders.DlOptiFabricLoader.Start(0, forceRestart);
    }

    private void SubscribeStaticLoaders()
    {
        if (_listSubscriptions.Count > 0)
            return;

        foreach (var loader in StaticListLoaders)
        {
            Loading.LoaderBase.OnStateChangedUiEventHandler handler = (_, state, _) =>
            {
                if (state is LoadState.Loading or LoadState.Finished or LoadState.Failed)
                    Dispatcher.UIThread.Post(RefreshAll);
            };
            loader.OnStateChangedUi += handler;
            _listSubscriptions.Add((loader, handler));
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

        public InstallLoaderKind Kind => Module.Metadata.Kind;

        public MyCard Card => Host.Card;

        public StackPanel Body => Host.Body;

        public Control ClearButton => Host.ClearButton;

        public TextBlock Info => Host.Info;
    }
}
