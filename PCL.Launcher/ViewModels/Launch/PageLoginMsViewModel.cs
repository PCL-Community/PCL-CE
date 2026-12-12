using System.Security.Authentication;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCL.Core.App.Localization;
using PCL.Core.Minecraft.IdentityModel;
using PCL.Core.Minecraft.Profile;
using PCL.Core.Minecraft.Profile.Authentication;
using PCL.Core.Minecraft.Profile.Models;
using PCL.Core.UI.Profile;
using PCL.Core.UI.Hints;
using PCL.Core.ViewModel;
using PCL.Views.Pages.Launch;

namespace PCL;

/// <summary>微软登录页面的视图模型：登录状态与登录命令（授权代码流或设备代码流）。</summary>
public partial class PageLoginMsViewModel : ViewModelBase
{
    private bool _hasLoginProgress;
    private string _idleLoginTextKey = "Launch.Account.Microsoft.Start";
    private bool _isLoggingIn;
    private double _loginProgress;

    [ObservableProperty] public partial bool IsLoginEnabled { get; set; } = true;

    [ObservableProperty] public partial bool IsBackVisible { get; set; } = true;

    public string LoginText =>
        _isLoggingIn && _hasLoginProgress
            ? Lang.Number(_loginProgress, "P0")
            : Lang.Text(_idleLoginTextKey);

    public bool IsLoggingIn
    {
        get => _isLoggingIn;
        private set
        {
            if (_isLoggingIn == value)
                return;
            _isLoggingIn = value;
            if (!value)
                _hasLoginProgress = false;
            OnPropertyChanged();
            OnPropertyChanged(nameof(LoginText));
        }
    }

    /// <summary>请求返回上一层登录页。</summary>
    public event Action? BackRequested;

    /// <summary>登录成功后请求启动页刷新。</summary>
    public event Action? RefreshRequested;

    public void ResetLoginState()
    {
        if (IsLoggingIn)
            return;
        IsLoginEnabled = true;
        IsBackVisible = true;
        _idleLoginTextKey = "Launch.Account.Microsoft.Start";
        OnPropertyChanged(nameof(LoginText));
    }

    [RelayCommand]
    private void Back()
    {
        ProfileService.IsCreatingProfile = false;
        BackRequested?.Invoke();
    }

    [RelayCommand]
    private async Task LoginAsync()
    {
        if (IsLoggingIn)
            return;
        IsLoggingIn = true;
        IsLoginEnabled = false;
        IsBackVisible = false;

        var previousProfile = ProfileService.Current;
        var loginSucceeded = false;
        try
        {
            ProfileService.Select(null);
            UpdateLoginProgress(0.05d);
            try
            {
                var profile = await ProfileService.AuthenticateAsync(
                    ProfileType.Microsoft,
                    new AuthenticationRequest
                    {
                        ForceRefresh = true,
                        AuthorizationPrompt = ProfileUi.AuthorizationPrompt,
                        DeviceCodeHandler = ProfileUi.ShowDeviceCodeLoginAsync,
                        RefreshFailureHandler = (exception, token) =>
                        {
                            token.ThrowIfCancellationRequested();
                            return Task.FromResult(false);
                        }
                    },
                    null,
                    true,
                    CancellationToken.None);
                UpdateLoginProgress(0.95d);
                loginSucceeded = profile is not null;
            }
            catch (IdentityModelAuthenticationException ex)
                when (ProfileUi.HandleMicrosoftXstsError(ex)
                      || ProfileUi.HandleMicrosoftNotOwnedError(ex)
                      || ProfileUi.HandleMicrosoftCreateProfileError(ex))
            {
                return;
            }
            finally
            {
                ProfileService.IsCreatingProfile = false;
            }
        }
        catch (Exception ex) when (ex is ThreadInterruptedException
            || (ex is OperationCanceledException && ex is not TaskCanceledException))
        {
            if (!loginSucceeded && previousProfile is not null)
                ProfileService.Select(previousProfile);
            HintService.Show(Hints.Info(Lang.Text("Launch.Account.LoginCancelled")));
        }
        catch (Exception ex)
        {
            if (!loginSucceeded && previousProfile is not null)
                ProfileService.Select(previousProfile);
            if (ex is CancelledException or UserAlreadyNotifiedException)
                return;
            if (ex is AuthenticationException && ex.Message.Contains("SSL/TLS"))
            {
                LauncherCommon.Log(
                    ex,
                    $"{Lang.Text("Launch.Account.Microsoft.LoginFailed.Message")}\r\n{ex.Message}",
                    LauncherLogLevel.Msgbox,
                    userSummary: Lang.Text("Launch.Account.Microsoft.Error.OperationFailed"));
            }
            else
            {
                LauncherCommon.Log(
                    ex,
                    Lang.Text("Launch.Account.Microsoft.LoginFailed.Title"),
                    LauncherLogLevel.Msgbox,
                    userSummary: Lang.Text("Launch.Account.Microsoft.LoginFailed.Title"));
            }
        }
        finally
        {
            IsLoggingIn = false;
            IsLoginEnabled = true;
            IsBackVisible = true;
            _idleLoginTextKey = "Launch.Account.Login";
            OnPropertyChanged(nameof(LoginText));
            if (loginSucceeded)
                RefreshRequested?.Invoke();
            else
                ResetLoginState();
        }
    }

    private void UpdateLoginProgress(double progress)
    {
        _loginProgress = progress;
        _hasLoginProgress = true;
        OnPropertyChanged(nameof(LoginText));
    }
}