using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Instance;

/// <summary>
/// 实例资源列表项，对齐 WPF <c>MyLocalCompItem</c>： 44px 单行、34px
/// 图标与状态角标、可压缩的标题/副标题、标签、更新按钮、悬停操作按钮。
/// </summary>
public partial class MyLocalModItem : Grid
{
    private static readonly CompositeEasing CheckEasing = new(
        (new FluentEaseOut(EasePower.Weak), TimeSpan.FromMilliseconds(200), 0.4d),
        (new BackEaseWithPowerOut(EasePower.Weak), TimeSpan.FromMilliseconds(300), 0.6d));

    private readonly ColumnDefinition _columnPaddingRight;
    private readonly int _uuid = LauncherCommon.GetUuid();
    private StackPanel? _buttonStack;
    private IReadOnlyList<MyIconButton> _buttons = [];
    private bool _checked;
    private Func<MyLocalModItem, IReadOnlyList<MyIconButton>>? _createButtons;
    private bool _entryAttached;
    private bool _entryPrepared = true;
    private bool _ignoreRelease;
    private bool _isMouseDown;
    private bool _keyboardActions;
    private DateTime _lastClick = DateTime.MinValue;
    private string? _pathHint;
    private string? _stateLast;
    private bool _suppressClick;
    private MyIconButton? _updateButton;

    public MyLocalModItem()
    {
        Entry = null!;
        ViewModel = null!;
        InitializeComponent();
        _columnPaddingRight = ColumnDefinitions[5];
    }

    public MyLocalModItem(LocalComp.LocalCompFile entry)
    {
        Entry = entry;
        ViewModel = new MyLocalModItemViewModel();
        InitializeComponent();

        _columnPaddingRight = ColumnDefinitions[5];

        Cursor = new Cursor(StandardCursorType.Hand);
        ViewModel.PropertyChanged += (_, args) =>
        {
            if (_entryAttached && string.IsNullOrEmpty(args.PropertyName))
                ApplyViewModel();
        };

        GotFocus += (_, e) =>
        {
            if (e.NavigationMethod is not (NavigationMethod.Tab or NavigationMethod.Directional))
                return;
            var reverse = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            var focusActions = ReferenceEquals(e.Source, this)
                || (reverse
                    && _createButtons is not null
                    && ReferenceEquals(e.Source, _updateButton));
            _keyboardActions = true;
            RefreshColors();
            if (focusActions && _buttons.Count > 0)
            {
                var button = reverse
                    ? _buttons[^1]
                    : _updateButton is { IsVisible: true }
                        ? _updateButton
                        : _buttons[0];
                button.Focus(e.NavigationMethod, e.KeyModifiers);
            }
        };
        LostFocus += (_, _) =>
        {
            if (!_keyboardActions || IsKeyboardFocusWithin) return;
            _keyboardActions = false;
            RefreshColors();
        };

        PointerEntered += (_, _) => RefreshColors();
        PointerExited += (_, _) =>
        {
            _isMouseDown = false;
            RefreshColors();
        };
        PointerPressed += OnPointerPressed;
        AddHandler(
            PointerReleasedEvent,
            (_, e) =>
            {
                if (_ignoreRelease)
                    e.Handled = true;
            },
            RoutingStrategies.Tunnel);
        PointerReleased += OnPointerReleased;
        PointerCaptureLost += (_, _) =>
        {
            _isMouseDown = false;
            RefreshColors();
        };
        AttachedToVisualTree += (_, _) => AttachEntry();
        DetachedFromVisualTree += (_, _) => DetachEntry();
    }

    public LocalComp.LocalCompFile Entry { get; private set; }

    public MyLocalModItemViewModel ViewModel { get; }

    public bool AllowFolderNavigation { get; set; } = true;

    public string? PathHint
    {
        get => _pathHint;
        set
        {
            if (_pathHint == value)
                return;
            _pathHint = value;
            UpdateToolTip();
        }
    }

    public bool Checked
    {
        get => _checked;
        set => SetChecked(value, true);
    }

    private double ActionColumnWidth => _buttons.Count == 0 ? 4d : 5d + _buttons.Count * 25d;

    public IEnumerable<MyIconButton>? Buttons
    {
        set
        {
            _createButtons = null;
            SetButtons(value?.ToList() ?? []);
            if (this.IsAttachedToVisualTree())
            {
                _stateLast = null;
                RefreshColors();
            }
        }
    }

    internal void SetDeferredButtons(Func<MyLocalModItem, IReadOnlyList<MyIconButton>> create)
    {
        _createButtons = create;
        Focusable = true;
        IsTabStop = true;
    }

    private void SetButtons(IReadOnlyList<MyIconButton> buttons)
    {
        if (_buttonStack is not null)
        {
            Children.Remove(_buttonStack);
            _buttonStack = null;
        }

        _buttons = buttons;
        _columnPaddingRight.Width = new GridLength(4d);
        if (_buttons.Count == 0)
            return;

        _buttonStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Opacity = 0d,
            IsHitTestVisible = false,
            Margin = new Thickness(0d, 0d, 5d, 0d),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        foreach (var button in _buttons)
        {
            if (double.IsNaN(button.Height))
                button.Height = 25d;
            if (double.IsNaN(button.Width))
                button.Width = 25d;
            ToolTip.SetPlacement(button, PlacementMode.Center);
            ToolTip.SetVerticalOffset(button, 30d);
            ToolTip.SetHorizontalOffset(button, 2d);
            _buttonStack.Children.Add(button);
        }

        SetColumnSpan(_buttonStack, ColumnDefinitions.Count);
        SetRowSpan(_buttonStack, 99);
        Children.Add(_buttonStack);
    }

    public event Action<MyLocalModItem>? UpdateRequested;

    public event Action<MyLocalModItem>? ChangelogRequested;

    public event Action<MyLocalModItem>? InfoRequested;

    public event Action<MyLocalModItem>? OpenLocationRequested;

    public event Action<MyLocalModItem>? DeleteRequested;

    public event Action<MyLocalModItem>? EnableDisableRequested;

    public event Action<MyLocalModItem>? Clicked;

    public event Action<MyLocalModItem>? FolderEntered;

    public event Action<MyLocalModItem, bool>? CheckedChanged;

    public void SuppressNextClick()
    {
        _suppressClick = true;
    }

    internal void PrepareEntry(LocalComp.LocalCompFile entry, string? pathHint, bool selected)
    {
        DetachEntry();
        Entry = entry;
        _pathHint = pathHint;
        _checked = selected;
        ViewModel.IsChecked = selected;
        _entryPrepared = true;
        if (this.IsAttachedToVisualTree())
            AttachEntry();
    }

    internal void ClearEntry()
    {
        _entryPrepared = false;
        DetachEntry();
    }

    private void AttachEntry()
    {
        if (!_entryPrepared || _entryAttached)
            return;
        _entryAttached = true;
        Entry.OnCompUpdate += OnEntryUpdated;
        _stateLast = null;
        ViewModel.Initialize(Entry, ViewModel.Host ?? new ItemHost(this));
        ApplyViewModel();
    }

    private void DetachEntry()
    {
        if (!_entryAttached)
            return;
        _entryAttached = false;
        _keyboardActions = false;
        Entry.OnCompUpdate -= OnEntryUpdated;
        _isMouseDown = false;
        _lastClick = DateTime.MinValue;
        _suppressClick = false;
        _ignoreRelease = true;
        if (ToolTip.GetIsOpen(this))
            ToolTip.SetIsOpen(this, false);
        AnimationService.CancelAnimationByName($"LocalModItem Color {_uuid}");
        AnimationService.CancelAnimationByName($"MyLocalModItem Checked {_uuid}");
    }

    private void OnEntryUpdated(LocalComp.LocalCompFile entry)
    {
        LauncherCommon.RunInUi(() =>
        {
            if (_entryAttached && ReferenceEquals(entry, Entry))
                Refresh();
        });
    }

    public void Refresh()
    {
        var previousTags = ViewModel.TagKeys;
        ViewModel.Refresh();
        ApplyViewModel(!previousTags.SequenceEqual(ViewModel.TagKeys));
    }

    public void SetChecked(bool value, bool animate)
    {
        if (_checked == value)
            return;
        _checked = value;
        ViewModel.IsChecked = value;
        ApplyChecked(animate);
        CheckedChanged?.Invoke(this, value);
    }

    private void ApplyViewModel(bool rebuildTags = true)
    {
        LabTitle.Text = ViewModel.TitleText;
        LabTitle.TextDecorations = ViewModel.IsTitleStrikethrough
            ? TextDecorations.Strikethrough
            : null;
        LabSubtitle.Text = ViewModel.SubTitleText;
        LabSubtitle.IsVisible = ViewModel.IsSubTitleVisible;
        LabInfo.Text = ViewModel.DescriptionText;
        UpdateToolTip();

        if (PathLogo.Source is { } previous && previous != ViewModel.Logo)
            PathLogo.Unload();
        PathLogo.FallbackSource = $"{LauncherPaths.ImageRoot}Icons/NoIcon.png";
        PathLogo.Source = ViewModel.Logo;
        ImgState.IsVisible = ViewModel.IsStateImageVisible;
        ImgState.Source = ViewModel.StateImage;

        if (rebuildTags && (ViewModel.IsTagsVisible || PanTags.Children.Count != 0))
            TagPanelHelper.FillLocalized(
                PanTags,
                ViewModel.TagKeys,
                ContainerTheme.TextSecondary(this));
        PanTags.IsVisible = ViewModel.IsTagsVisible;

        if (ViewModel.IsUpdateVisible)
        {
            var update = _updateButton ??= CreateUpdateButton();
            update.IsVisible = true;
            ToolTip.SetTip(
                update,
                string.IsNullOrEmpty(ViewModel.UpdateToolTip) ? null : ViewModel.UpdateToolTip);
        }
        else if (_updateButton is not null)
        {
            _updateButton.IsVisible = false;
            ToolTip.SetTip(_updateButton, null);
        }

        ApplyChecked(false);
    }

    private MyIconButton CreateUpdateButton()
    {
        var button = new MyIconButton
        {
            Width = 21d,
            Height = 21d,
            Margin = new Thickness(-2d, -1.6d, 0d, 0d),
            SvgIcon = "lucide/upload",
            Opacity = 0.4d,
            Theme = MyIconButton.Themes.Black
        };
        SetColumn(button, 1);
        ToolTip.SetShowDelay(button, 100);
        ToolTip.SetPlacement(button, PlacementMode.Right);
        ToolTip.SetVerticalOffset(button, -9d);
        button.Click += (_, _) => ViewModel.UpdateCommand.Execute(null);
        button.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(button).Properties.IsRightButtonPressed) return;
            e.Handled = true;
            ViewModel.ShowUpdateLogCommand.Execute(null);
        };
        PanTitle.Children.Add(button);
        return button;
    }

    private void UpdateToolTip()
    {
        var info = string.IsNullOrWhiteSpace(ViewModel.InfoToolTip) ? null : ViewModel.InfoToolTip;
        ToolTip.SetTip(
            this,
            string.IsNullOrWhiteSpace(_pathHint)
                ? info
                : info is null
                    ? _pathHint
                    : $"{_pathHint}\r\n{info}");
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _ignoreRelease = false;
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed || IsPointerOnActionButton(e.Source as Visual))
            return;
        _isMouseDown = true;
        RefreshColors();
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Right
            && !IsPointerOnActionButton(e.Source as Visual))
        {
            e.Handled = true;
            InfoRequested?.Invoke(this);
            return;
        }

        var wasMouseDown = _isMouseDown;
        _isMouseDown = false;
        if (e.InitialPressMouseButton != MouseButton.Left
            || !wasMouseDown
            || IsPointerOnActionButton(e.Source as Visual))
        {
            RefreshColors();
            return;
        }

        if (_suppressClick)
        {
            _suppressClick = false;
            RefreshColors();
            return;
        }

        var now = DateTime.UtcNow;
        if (Entry.IsFolder
            && AllowFolderNavigation
            && (now - _lastClick).TotalMilliseconds <= 300d)
        {
            _lastClick = DateTime.MinValue;
            SetChecked(false, true);
            FolderEntered?.Invoke(this);
            RefreshColors();
            return;
        }

        _lastClick = now;
        SetChecked(!Checked, true);
        Clicked?.Invoke(this);
        RefreshColors();
    }

    private void RefreshColors()
    {
        var stateNew = _isMouseDown
            ? "MouseDown"
            : IsPointerOver || _keyboardActions
                ? "MouseOver"
                : Checked
                    ? "Checked"
                    : "Idle";
        if (_stateLast == stateNew)
            return;
        var initial = _stateLast is null;
        _stateLast = stateNew;

        var showButtons = stateNew is "MouseOver" or "MouseDown";
        if (showButtons && _createButtons is { } create)
        {
            _createButtons = null;
            IsTabStop = false;
            SetButtons(create(this));
        }

        var time = IsPointerOver ? 120 : 180;
        if (initial || !ContainerAnimation.CanAnimate(this))
        {
            ApplyColorStateInstant(stateNew, showButtons);
            return;
        }

        var animations = new List<IAnimation>();
        AddButtonAnimations(animations, showButtons, time);
        var scale = EnsureBackScale();

        if (stateNew is "MouseOver" or "MouseDown" or "Checked")
        {
            animations.Add(
                new ColorAnimation(
                    RectBack,
                    Border.BackgroundProperty,
                    stateNew == "MouseDown" ? "ColorBrush6" : "ColorBrushBg1",
                    time));
            animations.Add(
                new OpacityAnimation(
                    RectBack,
                    1d - RectBack.Opacity,
                    time,
                    ease: new FluentEaseOut()));
            animations.Add(
                new ScaleTransformAnimation(
                    RectBack,
                    (stateNew == "MouseDown" ? 0.996d : 1d) - scale.ScaleX,
                    (int)Math.Round(time * 1.2d),
                    ease: new FluentEaseOut()));
        }
        else
        {
            animations.Add(new OpacityAnimation(RectBack, -RectBack.Opacity, time));
            animations.Add(
                new ColorAnimation(RectBack, Border.BackgroundProperty, "ColorBrush7", time));
            animations.Add(
                new ScaleTransformAnimation(
                    RectBack,
                    0.996d - scale.ScaleX,
                    time,
                    ease: new FluentEaseOut()));
            animations.Add(new ScaleTransformAnimation(RectBack, -0.196d, 1, after: true));
        }

        AnimationService.Run(animations, $"LocalModItem Color {_uuid}");
    }

    private void ApplyColorStateInstant(string stateNew, bool showButtons)
    {
        AnimationService.CancelAnimationByName($"LocalModItem Color {_uuid}");
        if (_buttonStack is not null)
        {
            _buttonStack.Opacity = showButtons ? 1d : 0d;
            _buttonStack.IsHitTestVisible = showButtons;
            _columnPaddingRight.Width = new GridLength(showButtons ? ActionColumnWidth : 4d);
        }

        var showBack = stateNew is not "Idle";
        RectBack.Opacity = showBack ? 1d : 0d;
        ContainerTheme.BindDynamic(
            RectBack,
            Border.BackgroundProperty,
            stateNew == "MouseDown"
                ? "ColorBrush6"
                : showBack
                    ? "ColorBrushBg1"
                    : "ColorBrush7");

        var scale = EnsureBackScale();
        var scaleValue = stateNew switch
        {
            "MouseDown" => 0.996d,
            "Idle" => 0.8d,
            _ => 1d
        };
        scale.ScaleX = scaleValue;
        scale.ScaleY = scaleValue;
    }

    private void AddButtonAnimations(List<IAnimation> animations, bool showButtons, int time)
    {
        if (_buttonStack is null)
            return;

        _buttonStack.IsHitTestVisible = showButtons;

        var opacityDelta = (showButtons ? 1d : 0d) - _buttonStack.Opacity;
        if (opacityDelta != 0d)
            animations.Add(
                new OpacityAnimation(
                    _buttonStack,
                    opacityDelta,
                    (int)Math.Round(time * (showButtons ? 0.7d : 0.4d)),
                    showButtons ? (int)Math.Round(time * 0.3d) : 0));
        var widthDelta = (showButtons ? ActionColumnWidth : 4d) - _columnPaddingRight.Width.Value;
        if (widthDelta != 0d)
            animations.Add(
                new DoubleAnimation(
                    delta => _columnPaddingRight.Width =
                        new GridLength(Math.Max(4d, _columnPaddingRight.Width.Value + delta)),
                    widthDelta,
                    (int)Math.Round(time * (showButtons ? 0.3d : 0.4d)),
                    showButtons ? (int)Math.Round(time * 0.7d) : 0));
    }

    private void ApplyChecked(bool animate)
    {
        var titleKey = _checked
            ? Entry.State == LocalComp.LocalCompFile.LocalFileStatus.Fine
                ? "ColorBrush2"
                : "ColorBrush5"
            : Entry.State == LocalComp.LocalCompFile.LocalFileStatus.Fine
                ? "ColorBrush1"
                : "ColorBrushGray4";

        if (!animate || !ContainerAnimation.CanAnimate(this))
        {
            AnimationService.CancelAnimationByName($"MyLocalModItem Checked {_uuid}");
            RectCheck.Opacity = _checked ? 1d : 0d;
            if (RectCheck.RenderTransform is ScaleTransform current)
                current.ScaleY = RectCheck.Opacity;
            ContainerTheme.BindDynamic(LabTitle, TextBlock.ForegroundProperty, titleKey);
            RefreshColors();
            return;
        }

        var scale = ContainerAnimation.EnsureScale(RectCheck, 1d, RectCheck.Opacity);
        var animations = new List<IAnimation>(4);
        if (_checked)
        {
            animations.Add(
                new DoubleAnimation(
                    delta => scale.ScaleY += delta,
                    1d - scale.ScaleY,
                    300,
                    ease: CheckEasing));
            animations.Add(new OpacityAnimation(RectCheck, 1d - RectCheck.Opacity, 30));
            animations.Add(
                new ColorAnimation(LabTitle, TextBlock.ForegroundProperty, titleKey, 200));
        }
        else
        {
            animations.Add(
                new DoubleAnimation(
                    delta => scale.ScaleY = Math.Max(0d, scale.ScaleY + delta),
                    -scale.ScaleY,
                    120,
                    ease: new FluentEaseIn(EasePower.Weak)));
            animations.Add(new OpacityAnimation(RectCheck, -RectCheck.Opacity, 70, 40));
            animations.Add(
                new ColorAnimation(LabTitle, TextBlock.ForegroundProperty, titleKey, 120));
            animations.Add(new ActionAnimation(() => scale.ScaleY = 0d, true));
        }

        RefreshColors();
        AnimationService.Run(animations, $"MyLocalModItem Checked {_uuid}");
    }

    private ScaleTransform EnsureBackScale()
    {
        if (RectBack.RenderTransform is ScaleTransform scale)
            return scale;

        scale = new ScaleTransform(0.8d, 0.8d);
        RectBack.RenderTransformOrigin = RelativePoint.Center;
        RectBack.RenderTransform = scale;
        return scale;
    }

    private bool IsPointerOnActionButton(Visual? source)
    {
        for (var current = source;
             current is not null && current != this;
             current = current.GetVisualParent())
            if (current is MyIconButton or MyIconTextButton)
                return true;
        return false;
    }

    /// <summary>把 ViewModel 的命令转回控件现有的公开事件，保持页面构造方式不变。</summary>
    private sealed class ItemHost(MyLocalModItem owner) : ILocalModItemHost
    {
        public Comp.CompType CompType => owner.Entry.Comp?.Type ?? Comp.CompType.Mod;

        public void OpenFileLocation(LocalComp.LocalCompFile entry)
        {
            owner.OpenLocationRequested?.Invoke(owner);
        }

        public void ShowInfo(LocalComp.LocalCompFile entry)
        {
            owner.InfoRequested?.Invoke(owner);
        }

        public void Delete(LocalComp.LocalCompFile entry)
        {
            owner.DeleteRequested?.Invoke(owner);
        }

        public void ToggleEnabled(LocalComp.LocalCompFile entry)
        {
            owner.EnableDisableRequested?.Invoke(owner);
        }

        public void EnterFolder(string path)
        {
            owner.FolderEntered?.Invoke(owner);
        }

        public void Update(LocalComp.LocalCompFile entry)
        {
            owner.UpdateRequested?.Invoke(owner);
        }

        public void ShowChangelog(LocalComp.LocalCompFile entry)
        {
            owner.ChangelogRequested?.Invoke(owner);
        }
    }
}