using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using PCL.Core.App;
using PCL.Core.App.DeviceInfo;
using PCL.Core.App.Localization;
using PCL.Core.Logging;
using PCL.Core.Platform;
using PCL.Core.UI;
using PCL.Core.UI.Hints;
using PCL.Core.Utils.OS;
using PCL.Core.Utils.OS.DeviceInfo;
using PCL.Navigation;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Setup;

/// <summary>日志设置页：顶部展示当前设备信息，下方列出日志文件、导出当前/全部日志、打开日志目录与清理非活动日志。</summary>
public partial class PageSetupLog : MyPageRight
{
    private string? _deviceInfoGamePath;
    private bool _deviceInfoLoaded;
    private Task<DeviceInfoSnapshot>? _deviceInfoTask;
    private int _deviceInfoVersion;
    private bool _loaded;
    private bool _refreshed;

    public PageSetupLog()
    {
        InitializeComponent();
        SetDeviceInfoActionsEnabled(false);
        PanScroll = PanBack;
        DataContext = ViewModel;
        Grid.SetIsSharedSizeScope(PanDeviceSections, true);

        BtnOpenDir.Click += (_, _) => PageSetupLogViewModel.OpenLogDirectory();
        BtnExport.Click += (_, _) => _ = ExportCurrentAsync();
        BtnExportAll.Click += (_, _) => _ = ExportAllAsync();
        BtnClear.Click += (_, _) => _ = CleanAsync();
        BtnExportDeviceInfo.Click += (_, _) => _ = ExportDeviceInfoAsync();
        BtnCopyDeviceInfo.Click += (_, _) => _ = CopyDeviceInfoAsync();

        Loaded += (_, _) =>
        {
            if (_loaded) return;
            _loaded = true;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            _refreshed = false;
            _deviceInfoVersion++;
            _deviceInfoTask = null;
        };
    }

    public PageSetupLogViewModel ViewModel { get; } = new();

    public override void OnNavigatedTo(PageParameter? parameter)
    {
        PanBack.ScrollToHome();
        Refresh();
    }

    public override void OnNavigatedFrom()
    {
    }

    private void Refresh()
    {
        if (_refreshed) return;
        _refreshed = true;
        LoadList();
        _ = RefreshDeviceInfoAsync();
    }

    private void LoadList()
    {
        _ = LoadListAsync();
    }

    private async Task LoadListAsync()
    {
        try
        {
            await ViewModel.LoadListAsync();
            PanList.Children.Clear();
            foreach (var entry in ViewModel.Entries)
            {
                var item = new MyListItem
                {
                    Type = MyListItem.CheckType.Clickable,
                    Info = entry.FilePath
                };
                item.Bind(
                    MyListItem.TitleProperty,
                    new Binding(nameof(SetupLogEntry.Title))
                    {
                        Source = entry
                    });
                var file = entry.FilePath;
                item.Click += (_, _) => Basics.OpenPath(file);
                PanList.Children.Add(item);
            }
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                "加载日志列表失败",
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Setup.Error.OperationFailed"));
        }
    }

    private async Task RefreshDeviceInfoAsync()
    {
        var version = ++_deviceInfoVersion;
        SetDeviceInfoActionsEnabled(false);
        if (!_deviceInfoLoaded)
            LabDeviceOs.Text = Lang.Text("Setup.Log.Device.Collecting");

        try
        {
            var snapshot = await BuildCurrentSnapshotAsync();
            if (version != _deviceInfoVersion) return;
            RenderDeviceInfo(snapshot);
            _deviceInfoLoaded = true;
        }
        catch (Exception ex)
        {
            if (version != _deviceInfoVersion) return;
            if (_deviceInfoLoaded)
            {
                LogWrapper.Warn(ex, "DeviceInfo", "刷新设备信息失败");
                return;
            }

            LabDeviceOs.Text = Lang.Text("Common.State.Unknown");
            LauncherCommon.Log(
                ex,
                "加载设备信息失败",
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Setup.Error.OperationFailed"));
        }
        finally
        {
            if (version == _deviceInfoVersion)
                SetDeviceInfoActionsEnabled(true);
        }
    }

    private void SetDeviceInfoActionsEnabled(bool enabled)
    {
        BtnExportDeviceInfo.IsEnabled = enabled;
        BtnCopyDeviceInfo.IsEnabled = enabled;
    }

    private void RenderDeviceInfo(DeviceInfoSnapshot snapshot)
    {
        LabDeviceOs.Text = snapshot.Title;
        var lines = snapshot.SummaryLines;
        LabDeviceLine1.Text = lines.Count > 0 ? lines[0] : string.Empty;
        LabDeviceLine2.Text = lines.Count > 1 ? lines[1] : string.Empty;
        LabDeviceLine3.Text = lines.Count > 2 ? lines[2] : string.Empty;
        LabDeviceLine4.Text = lines.Count > 3 ? lines[3] : string.Empty;

        PanDeviceSections.Children.Clear();
        foreach (var section in snapshot.Sections)
            PanDeviceSections.Children.Add(CreateSection(section));
    }

    private static Grid CreateSection(DeviceInfoSection section)
    {
        var grid = new Grid
        {
            RowSpacing = 1d,
            ColumnSpacing = 24d
        };
        grid.ColumnDefinitions.Add(
            new ColumnDefinition
            {
                Width = GridLength.Auto,
                SharedSizeGroup = "DeviceInfoLabel"
            });
        grid.ColumnDefinitions.Add(
            new ColumnDefinition
            {
                Width = new GridLength(1d, GridUnitType.Star)
            });

        var header = new TextBlock
        {
            Text = Lang.Text(section.TitleKey),
            FontSize = 15d,
            FontWeight = FontWeight.Bold,
            Margin = new Thickness(0d, 0d, 0d, 3d)
        };
        Grid.SetColumnSpan(header, 2);
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        grid.Children.Add(header);
        foreach (var row in section.Rows)
        {
            var i = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var label = CreateCell(i);
            label.Opacity = 0.7d;
            label.Text = row.LabelArgs is { Length: > 0 }
                ? Lang.Text(row.LabelKey, row.LabelArgs)
                : Lang.Text(row.LabelKey);
            var value = CreateCell(i);
            value.Text = row.Value;
            Grid.SetColumn(value, 1);
            grid.Children.Add(label);
            grid.Children.Add(value);
        }

        return grid;
    }

    private static TextBlock CreateCell(int row)
    {
        var cell = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Top,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0d, 2d, 0d, 2d)
        };
        Grid.SetRow(cell, row);
        return cell;
    }

    private DeviceInfoSection? BuildDisplaySection()
    {
        try
        {
            var kind = ApplicationRuntime.Current.Platform.Kind;
            var rows = new List<DeviceInfoRow>
            {
                new("Setup.Log.Device.Field.DisplayProtocol", GetDisplayProtocol(kind)),
                new("Setup.Log.Device.Field.Dpi", GetDpiText())
            };
            var desktop = GetDesktopEnvironment(kind);
            if (!string.IsNullOrWhiteSpace(desktop))
                rows.Add(new DeviceInfoRow("Setup.Log.Device.Field.DesktopEnvironment", desktop));

            var screens = TopLevel.GetTopLevel(this)?.Screens?.All;
            if (screens is { Count: > 0 })
            {
                rows.Add(
                    new DeviceInfoRow(
                        "Setup.Log.Device.Field.DisplayCount",
                        screens.Count.ToString(CultureInfo.CurrentCulture)));
                var index = 0;
                foreach (var screen in screens.OrderByDescending(screen => screen.IsPrimary))
                {
                    index++;
                    var displayName = string.IsNullOrWhiteSpace(screen.DisplayName)
                        ? Lang.Text("Setup.Log.Device.Field.DisplayName", index)
                        : screen.DisplayName!;
                    var primarySuffix = screen.IsPrimary
                        ? Lang.Text("Setup.Log.Device.Value.PrimarySuffix")
                        : string.Empty;
                    var resolution = $"{screen.Bounds.Width} × {screen.Bounds.Height}";
                    var workArea = $"{screen.WorkingArea.Width} × {screen.WorkingArea.Height}";
                    var scaling = $"{Lang.Number(screen.Scaling * 100d, "N0")}%";
                    var value = $"{displayName}{primarySuffix}\n"
                        + $"{Lang.Text("Setup.Log.Device.Field.DisplayResolution")}: {resolution}\n"
                        + $"{Lang.Text("Setup.Log.Device.Field.DisplayWorkArea")}: {workArea} · "
                        + $"{Lang.Text("Setup.Log.Device.Field.DisplayScaling")}: {scaling}";
                    rows.Add(
                        new DeviceInfoRow(
                            "Setup.Log.Device.Field.DisplayName",
                            value,
                            [index]));
                }
            }
            else
            {
                rows.Add(
                    new DeviceInfoRow(
                        "Setup.Log.Device.Field.DisplayCount",
                        Lang.Text("Common.State.Unknown")));
            }

            return new DeviceInfoSection(
                DeviceInfoSectionKind.Display,
                "Setup.Log.Device.Section.Display",
                rows);
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "DeviceInfo", "读取显示信息失败");
            return null;
        }
    }

    private static string GetDisplayProtocol(PlatformKind kind)
    {
        return kind switch
        {
            PlatformKind.Windows => "DWM",
            PlatformKind.MacOs => "Quartz",
            PlatformKind.Linux => GetLinuxDisplayProtocol(),
            _ => Lang.Text("Common.State.Unknown")
        };
    }

    private static string GetLinuxDisplayProtocol()
    {
        var session = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE");
        return session switch
        {
            _ when string.Equals(session, "wayland", StringComparison.OrdinalIgnoreCase)
                => "Wayland",
            _ when string.Equals(session, "x11", StringComparison.OrdinalIgnoreCase)
                => "X11",
            _ when !string.IsNullOrWhiteSpace(session)
                => session,
            _ when !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"))
                => "Wayland",
            _ when !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DISPLAY"))
                => "X11",
            _ => Lang.Text("Common.State.Unknown")
        };
    }

    private static string? GetDesktopEnvironment(PlatformKind kind)
    {
        return kind switch
        {
            PlatformKind.Windows => "Windows Shell",
            PlatformKind.MacOs => "Aqua",
            PlatformKind.Linux => Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP"),
            _ => null
        };
    }

    private static string GetDpiText()
    {
        var scale = LauncherCommon.Dpi / 96d;
        return $"{LauncherCommon.Dpi} ({Lang.Number(scale * 100d, "N0")}%)";
    }

    private Task<DeviceInfoSnapshot> BuildCurrentSnapshotAsync()
    {
        var gamePath = GameFolders.mcFolderSelected;
        if (_deviceInfoTask is { IsCompleted: false } pending && gamePath == _deviceInfoGamePath)
            return pending;

        var display = BuildDisplaySection();
        _deviceInfoGamePath = gamePath;
        _deviceInfoTask = Task.Run(() =>
        {
            if (!HardwareInfo.HasCollectedHardware)
                HardwareInfo.GetHardwareInfo();
            var facts = DeviceInfoFactsCollector.Collect(Paths.Data, gamePath);
            return DeviceInfoSectionBuilder.Build(facts, display);
        });
        return _deviceInfoTask;
    }

    private async Task ExportDeviceInfoAsync()
    {
        try
        {
            var text = DeviceInfoTextFormatter.Format(await BuildCurrentSnapshotAsync());
            var fileName = "PCL_CE_DeviceInfo_"
                + DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)
                + ".txt";
            var path = await SystemDialogs.SelectSaveFileAsync(
                Lang.Text("Setup.Log.Device.Export.SaveTitle"),
                fileName,
                Lang.Text("Setup.Log.Device.Export.Filter"),
                Environment.GetFolderPath(Environment.SpecialFolder.Desktop));
            if (string.IsNullOrEmpty(path))
                return;

            await File.WriteAllTextAsync(path, text);
            HintService.Show(Hints.Success(Lang.Text("Setup.Log.Device.Export.Success")));
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                "导出设备信息失败",
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Setup.Log.Device.Export.Failed"));
        }
    }

    private async Task CopyDeviceInfoAsync()
    {
        try
        {
            var text = DeviceInfoTextFormatter.Format(await BuildCurrentSnapshotAsync());
            var clipboard = ApplicationRuntime.GetService<IClipboardService>()
                ?? throw new InvalidOperationException("剪贴板服务不可用");
            await clipboard.SetTextAsync(text);
            HintService.Show(Hints.Success(Lang.Text("Common.Hint.Copied")));
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "DeviceInfo", "复制设备信息失败");
            HintService.Show(Hints.Error(Lang.Text("Common.Hint.CopyFailed")));
        }
    }

    private async Task CleanAsync()
    {
        var ctl = BtnClear;
        ctl.IsEnabled = false;
        try
        {
            if (await ViewModel.CleanAsync())
                await LoadListAsync();
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                "清理日志文件失败",
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Setup.Error.OperationFailed"));
        }
        finally
        {
            ctl.IsEnabled = true;
        }
    }

    private async Task ExportAllAsync()
    {
        try
        {
            await ViewModel.ExportAllAsync();
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                Lang.Text("Setup.Log.ExportFailed"),
                LauncherLogLevel.Hint,
                userSummary: Lang.Text("Setup.Log.ExportFailed"));
        }
    }

    private async Task ExportCurrentAsync()
    {
        try
        {
            await ViewModel.ExportCurrentAsync();
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                Lang.Text("Setup.Log.ExportFailed"),
                LauncherLogLevel.Hint,
                userSummary: Lang.Text("Setup.Log.ExportFailed"));
        }
    }
}