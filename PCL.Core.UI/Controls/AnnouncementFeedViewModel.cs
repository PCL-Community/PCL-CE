using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCL.Core.ApiV3;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.Logging;
using PCL.Core.Updates;

namespace PCL.Core.UI.Controls;

public sealed partial class AnnouncementRow : ObservableObject
{
    public AnnouncementRow(ApiV3AnnouncementItem item, bool read)
    {
        Item = item;
        Read = read;
        OpenCommand = new AsyncRelayCommand(OpenAsync);
    }

    public ApiV3AnnouncementItem Item { get; }
    public string Id => Item.Id;

    public string Title =>
        string.IsNullOrWhiteSpace(Item.Title)
            ? Lang.Text("Setup.Update.Announcement.Title")
            : Item.Title.Trim();

    public string Info => Lang.Date(Item.PublishedAt.ToLocalTime(), "g");

    public string PublishedTime
    {
        get
        {
            var local = Item.PublishedAt.ToLocalTime();
            return local.Year == DateTimeOffset.Now.Year
                ? $"{Lang.Date(local, "M")} {Lang.Date(local, "t")}"
                : Info;
        }
    }

    public bool HasTags => Item.Pinned || !Read;

    public string ReadLabel =>
        Read
            ? Lang.Text("Setup.Update.Announcement.Read")
            : Lang.Text("Setup.Update.Announcement.Unread");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTags))]
    [NotifyPropertyChangedFor(nameof(ReadLabel))]
    public partial bool Read { get; set; }

    public IAsyncRelayCommand OpenCommand { get; }

    private async Task OpenAsync()
    {
        if (UpdateUi.Current is { } ui && await ui.ShowAnnouncementDialogAsync(Item))
            MarkRead();
    }

    public void MarkRead()
    {
        if (Read) return;
        AnnouncementManager.MarkAsShown([Id]);
        Read = AnnouncementManager.GetShowedAnnouncementIds().Contains(Id);
    }
}

public sealed partial class AnnouncementFeedViewModel : ObservableObject
{
    private readonly HashSet<string> _cursors = new(StringComparer.Ordinal);
    private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);
    private string? _cursor;
    private CancellationTokenSource? _request;
    private (UpdateChannel Channel, string Locale)? _scope;

    public ObservableCollection<AnnouncementRow> Rows { get; } = [];

    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial bool HasNext { get; set; }
    [ObservableProperty] public partial string Message { get; set; } = string.Empty;
    [ObservableProperty] public partial bool MoreFailed { get; set; }

    public void MarkRead(IReadOnlySet<string> read)
    {
        foreach (var row in Rows)
            if (!row.Read && read.Contains(row.Id))
                row.Read = true;
    }

    public void Stop()
    {
        _request?.Cancel();
        _request = null;
        IsLoading = false;
    }

    private void ClearItems()
    {
        Rows.Clear();
        _seen.Clear();
        _cursors.Clear();
        _cursor = null;
        HasNext = false;
    }

    public async Task LoadAsync(bool reset)
    {
        var channel = ApiV3Options.SelectedChannel;
        var scope = (channel, LocalizationService.CurrentLanguage.Code);
        if (_scope != scope)
        {
            _scope = scope;
            ClearItems();
            reset = true;
        }

        if (reset)
            Stop();
        else if (IsLoading || !HasNext)
            return;

        using var request = new CancellationTokenSource();
        _request = request;
        IsLoading = true;
        Message = Lang.Text("Common.State.Loading");
        try
        {
            var page = await UpdateManager.Announcements.BrowseAsync(
                channel,
                UpdateManager.Target,
                reset ? null : _cursor,
                request.Token);
            request.Token.ThrowIfCancellationRequested();
            if (reset)
                ClearItems();
            var read = AnnouncementManager.GetShowedAnnouncementIds();
            foreach (var item in page.Items)
                if (!string.IsNullOrWhiteSpace(item.Id) && _seen.Add(item.Id))
                    Rows.Add(new AnnouncementRow(item, read.Contains(item.Id)));

            _cursor = page.NextCursor;
            HasNext = !string.IsNullOrWhiteSpace(_cursor) && _cursors.Add(_cursor);
            MoreFailed = false;
            Message = Rows.Count == 0 ? Lang.Text("Setup.Update.Announcement.Empty") : string.Empty;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (!request.IsCancellationRequested)
            {
                LogWrapper.Debug(ex, "ApiV3", "加载公告失败");
                MoreFailed = !reset;
                Message = MoreFailed
                    ? Lang.Text("Setup.Update.Announcement.MoreFailed")
                    : Rows.Count > 0
                        ? Lang.Text("Setup.Update.Announcement.RefreshFailed")
                        : Lang.Text("Setup.Update.Announcement.Failed");
            }
        }
        finally
        {
            if (_request == request)
            {
                _request = null;
                IsLoading = false;
            }
        }
    }
}