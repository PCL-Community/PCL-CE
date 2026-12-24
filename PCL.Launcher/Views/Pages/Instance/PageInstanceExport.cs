using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Platform.Storage;
using PCL.Navigation;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Instance;

/// <summary>
/// 实例导出页：包名/版本、按实例内容动态显隐的导出内容选项、高级选项与底部导出按钮。 配置项树、动态子项与导出流程由
/// <see cref="PageInstanceExportViewModel" /> 维护。
/// </summary>
public partial class PageInstanceExport : MyPageRight, IRefreshable
{
    private readonly Dictionary<ExportOption, MyCheckBox> _optionBoxes = [];
    private readonly Dictionary<ExportOption, StackPanel> _optionPanels = [];
    private bool _syncing;
    private CancellationTokenSource? _refresh;

    public PageInstanceExport()
    {
        InitializeComponent();
        DataContext = ViewModel;
        PanScroll = PanBack;
        CardOptions.Bind(
            MyCard.TitleProperty,
            new Binding(nameof(PageInstanceExportViewModel.OptionsTitle))
            {
                Source = ViewModel
            });

        BtnRetryOptions.Click += (_, _) => _ = RefreshOptionsAsync(false);
        BtnExport.Click += (_, _) => _ = StartExportAsync();
        BtnOverrideCancel.Click += (_, _) => ResetConfigOverrides();
        CardOptions.PointerPressed += (_, _) =>
        {
            if (ViewModel.HasOverrides)
                ResetConfigOverrides();
        };
        TextExportName.TextChanged += (_, _) =>
        {
            if (!_syncing)
                ViewModel.PackName = TextExportName.Text ?? string.Empty;
        };
        TextExportVersion.TextChanged += (_, _) =>
        {
            if (!_syncing)
                ViewModel.PackVersion = TextExportVersion.Text ?? string.Empty;
        };
        TextExportName.GotFocus += (_, _) =>
        {
            if (!string.IsNullOrEmpty(TextExportName.Text))
                return;
            var hint = ViewModel.PackNameHint;
            if (string.IsNullOrEmpty(hint))
                return;
            TextExportName.Text = hint;
            TextExportName.CaretIndex = hint.Length;
        };
        CheckAdvancedInclude.Change += (_, _) =>
        {
            if (_syncing)
                return;
            ViewModel.BundleFiles = CheckAdvancedInclude.Checked == true;
            SyncOptionsAndAdvanced();
        };
        CheckAdvancedModrinth.Change += (_, _) =>
        {
            if (_syncing)
                return;
            ViewModel.Modrinth = CheckAdvancedModrinth.Checked == true;
            SyncOptionsAndAdvanced();
        };
        BtnAdvancedImport.Click += (_, _) => ImportConfig();
        BtnAdvancedExport.Click += (_, _) => ExportConfig();

        DragDrop.SetAllowDrop(this, true);
        DragDrop.AddDragOverHandler(this, OnDragOver);
        DragDrop.AddDropHandler(this, OnDrop);

        SyncUiFromViewModel();
    }

    public PageInstanceExportViewModel ViewModel { get; } = new();

    public void Refresh()
    {
        RefreshAll();
    }

    public override void OnNavigatedTo(PageParameter? parameter)
    {
        var changed = ViewModel.AttachInstance(InstancePageHelper.ResolveInstance(parameter));
        PageEnterTask = RefreshOptionsAsync(changed);
    }

    public void RefreshAll()
    {
        PanScroll?.Offset = new Vector(0d, 0d);
        _ = RefreshOptionsAsync(true);
    }

    public override void OnNavigatedFrom()
    {
        _refresh?.Cancel();
    }

    private async Task RefreshOptionsAsync(bool reset)
    {
        var previous = _refresh;
        using var refresh = new CancellationTokenSource();
        _refresh = refresh;
        PanOptionsError.IsVisible = false;
        BtnAdvancedExport.IsEnabled = BtnExport.IsEnabled = false;
        try
        {
            if (previous is not null)
            {
                await previous.CancelAsync();
                refresh.Token.ThrowIfCancellationRequested();
            }

            var loading = ViewModel.RefreshOptionsAsync(reset, refresh.Token);
            ClearOptionTree();
            SyncUiFromViewModel();
            await loading;
            refresh.Token.ThrowIfCancellationRequested();
            BuildOptionTree();
            SyncOptionsAndAdvanced();
            BtnAdvancedExport.IsEnabled = true;
            BtnExport.IsEnabled = !ViewModel.IsExporting;
        }
        catch (OperationCanceledException) when (refresh.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (_refresh == refresh && !refresh.IsCancellationRequested)
            {
                ClearOptionTree();
                PanOptionsError.IsVisible = true;
            }
            LauncherCommon.Log(ex, "加载实例导出选项失败");
        }
        finally
        {
            if (_refresh == refresh) _refresh = null;
        }
    }

    private void SyncUiFromViewModel()
    {
        _syncing = true;
        try
        {
            if (TextExportName.Text != ViewModel.PackName)
                TextExportName.Text = ViewModel.PackName;
            if (TextExportVersion.Text != ViewModel.PackVersion)
                TextExportVersion.Text = ViewModel.PackVersion;
            TextExportName.HintText = ViewModel.PackNameHint;
            TextExportVersion.HintText = ViewModel.PackVersionHint;
            HintOptiFine.IsVisible = ViewModel.HasOptiFine;
            SyncOptionsAndAdvanced();
        }
        finally
        {
            _syncing = false;
        }
    }

    private void SyncOptionsAndAdvanced()
    {
        var previous = _syncing;
        _syncing = true;
        try
        {
            HintBundle.IsVisible = ViewModel.ShowBundleHint;
            CheckAdvancedInclude.Checked = ViewModel.BundleFiles;
            CheckAdvancedInclude.IsEnabled = ViewModel.BundleEnabled;
            CheckAdvancedModrinth.Checked = ViewModel.Modrinth;
            CheckAdvancedModrinth.IsEnabled = ViewModel.ModrinthEnabled;
            BtnOverrideCancel.IsVisible = ViewModel.ResetOverridesVisible;
            PanOptions.IsVisible = ViewModel.OptionsVisible;

            foreach (var (option, box) in _optionBoxes)
            {
                box.Checked = option.IsChecked;
                box.IsVisible = option.IsVisible;
                box.IsEnabled = option.IsEnabled;
            }

            foreach (var (option, panel) in _optionPanels)
                panel.IsVisible = option.IsVisible && option.IsChecked;
        }
        finally
        {
            _syncing = previous;
        }
    }

    private void ResetConfigOverrides()
    {
        ViewModel.ResetConfigOverrides();
        SyncOptionsAndAdvanced();
    }

    private async void ImportConfig()
    {
        try
        {
            if (await ViewModel.ImportConfig())
            {
                BuildOptionTree();
                SyncUiFromViewModel();
            }
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "导入配置失败");
        }
    }

    private async void ExportConfig()
    {
        try
        {
            await ViewModel.ExportConfig();
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "导出配置失败");
        }
    }

    private static string? GetSingleTxtFile(DragEventArgs e)
    {
        var files = e.DataTransfer.TryGetFiles();
        if (files is not { Length: 1 })
            return null;
        var path = files[0].TryGetLocalPath();
        return !string.IsNullOrEmpty(path)
            && path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)
                ? path
                : null;
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = GetSingleTxtFile(e) is not null
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        var path = GetSingleTxtFile(e);
        if (path is not null && ViewModel.ReadConfigFile(path))
        {
            BuildOptionTree();
            SyncUiFromViewModel();
        }

        e.Handled = true;
    }

    private async Task StartExportAsync()
    {
        if (ViewModel.IsExporting)
            return;
        BtnExport.IsEnabled = false;
        try
        {
            await ViewModel.StartExportAsync();
        }
        finally
        {
            BtnExport.IsEnabled = BtnAdvancedExport.IsEnabled;
        }
    }

    private void ClearOptionTree()
    {
        PanOptions.Children.Clear();
        _optionBoxes.Clear();
        _optionPanels.Clear();
    }

    private void BuildOptionTree()
    {
        ClearOptionTree();
        foreach (var option in ViewModel.Options)
            AddOptionControl(PanOptions, option);
    }

    private MyCheckBox CreateOptionBox(ExportOption option)
    {
        var box = new MyCheckBox
        {
            Height = 26d,
            Tag = option,
            Checked = option.IsChecked,
            IsVisible = option.IsVisible,
            IsEnabled = option.IsEnabled,
            Margin = option.IsIndented
                ? new Thickness(30d, 0d, 0d, 0d)
                : new Thickness(0d)
        };
        var title = new Run();
        if (string.IsNullOrEmpty(option.TitleKey))
            title.Text = option.Title;
        else
            title.SetLocalizedValue(Run.TextProperty, option.TitleKey);
        box.Inlines.Add(title);
        box.Bind(AutomationProperties.NameProperty, title.GetObservable(Run.TextProperty));
        if (!string.IsNullOrEmpty(option.DescriptionKey)
            || !string.IsNullOrEmpty(option.Description))
        {
            var description = new Run();
            description.Bind(
                TextElement.ForegroundProperty,
                new DynamicResourceExtension("ColorBrushGray5"));
            if (string.IsNullOrEmpty(option.DescriptionKey))
                description.Text = option.Description;
            else
                description.SetLocalizedValue(Run.TextProperty, option.DescriptionKey);
            box.Inlines.Add(new Run("   "));
            box.Inlines.Add(description);
            box.Bind(ToolTip.TipProperty, description.GetObservable(Run.TextProperty));
            ToolTip.SetShowOnDisabled(box, true);
        }
        box.Change += (_, _) =>
        {
            if (_syncing || option.IsChecked == (box.Checked == true)) return;
            ViewModel.SetOptionChecked(option, box.Checked == true);
            SyncOptionsAndAdvanced();
        };
        return box;
    }

    private void AddOptionControl(StackPanel parent, ExportOption option)
    {
        if (!option.IsVisible) return;
        var box = CreateOptionBox(option);
        _optionBoxes[option] = box;
        parent.Children.Add(box);
        if (option.Children.Count > 0)
        {
            var panel = new StackPanel
            {
                Margin = new Thickness(30d, 0d, 0d, 0d),
                IsVisible = option.IsChecked
            };
            parent.Children.Add(panel);
            _optionPanels[option] = panel;
            if (option.Children.Count > 32
                && option.Children.All(child => child.Children.Count == 0))
            {
                var visible = option.Children.Where(child => child.IsVisible).ToArray();
                panel.Children.Add(VirtualizedRows.Create(visible, CreateVirtualOption));
            }
            else
            {
                foreach (var child in option.Children)
                    AddOptionControl(panel, child);
            }
        }
    }

    private MyCheckBox CreateVirtualOption(ExportOption option)
    {
        var box = CreateOptionBox(option);
        box.AttachedToVisualTree += (_, _) =>
        {
            _optionBoxes[option] = box;
            box.Checked = option.IsChecked;
        };
        box.DetachedFromVisualTree += (_, _) =>
        {
            if (_optionBoxes.GetValueOrDefault(option) == box)
                _optionBoxes.Remove(option);
        };
        return box;
    }
}