using System;
using PCL.Core.Platform;

namespace PCL.Core.Updates;

public enum UpdateHintKind
{
    Info,
    Success,
    Warning,
    Error
}

public sealed record UpdateApplyResult(
    bool ShouldExit,
    string? Error = null);

public interface IUpdateUi
{
    int ShowMessageBox(
        string caption,
        string? title = null,
        string? button1 = null,
        string? button2 = "",
        string? button3 = "",
        bool isWarn = false,
        Action? button1Action = null,
        Action? button2Action = null,
        Action? button3Action = null);

    void ShowHint(string text, UpdateHintKind kind = UpdateHintKind.Info);

    void NavigateSetupUpdate();

    void ShowUpdateRestartButton(string tooltipKey, params object?[] args);

    void RefreshDownloadButton();

    void UpdateSetupButton(string textKey, bool enabled, params object?[] args);

    void ExitApplication(bool restart);
}

public static class UpdateUi
{
    public static IUpdateUi? Current => ApplicationRuntime.GetService<IUpdateUi>();
}

public interface IAnnouncementActionHandler
{
    void Execute(string command, string? parameter);
}

public static class AnnouncementActions
{
    public static IAnnouncementActionHandler? Current =>
        ApplicationRuntime.GetService<IAnnouncementActionHandler>();
}