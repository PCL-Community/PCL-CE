using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.ApiV3;
using PCL.Core.App;
using PCL.Core.UI.Controls;
using PCL.Core.Updates;

namespace PCL.Test.ApiV3;

[TestClass]
public sealed class AnnouncementManagerTests
{
    private static readonly UpdateTarget Target =
        new("linux", "x64", "tar-gz", UpdateInstallMode.Directory);

    public TestContext TestContext { get; set; }

    private static AnnouncementManager CreateManager(HttpClient http)
    {
        return new AnnouncementManager(
            new ApiV3Client(
                new ApiV3Options("https://api.test.local", "org", "project"),
                stateStore: new ApiV3StateStore(
                    Path.Combine(Path.GetTempPath(), Path.GetRandomFileName())),
                httpClientFactory: () => http));
    }

    private static ApiV3AnnouncementItem Item(string id, bool pinned = true)
    {
        return new ApiV3AnnouncementItem
        {
            Id = id,
            Title = id,
            Pinned = pinned
        };
    }

    private static Task<HttpResponseMessage> Page(
        string? cursor,
        params ApiV3AnnouncementItem[] items)
    {
        return Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(
                    new ApiV3AnnouncementListResponse
                    {
                        Items = items,
                        NextCursor = cursor
                    })
            });
    }

    [TestMethod]
    public void ReadNotificationsUpdateOnlyMatchingRowsAcrossPages()
    {
        var feed = new AnnouncementFeedViewModel();
        var pinned = new AnnouncementRow(Item("first"), false);
        var secondPage = new AnnouncementRow(Item("second", false), false);
        feed.Rows.Add(pinned);
        feed.Rows.Add(secondPage);
        feed.MarkRead(
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "FIRST"
            });
        Assert.IsTrue(pinned.Read);
        Assert.IsFalse(secondPage.Read);
        Assert.IsTrue(pinned.HasTags);
        Assert.IsTrue(secondPage.HasTags);
        feed.MarkRead(
            new HashSet<string>
            {
                "second"
            });
        Assert.IsTrue(secondPage.Read);
        Assert.IsFalse(secondPage.HasTags);
        Assert.IsTrue(pinned.Read);
    }

    [TestMethod]
    public async Task BrowsingShowsReadAndOrdinaryPostsInTheirOriginalScope()
    {
        string? query = null;
        using var http = new HttpClient(
            new StubHttpMessageHandler((request, _) =>
            {
                query = request.RequestUri!.Query;
                return Page("more", Item("read"), Item("ordinary", false));
            }));
        var page = await CreateManager(http)
            .BrowseAsync(
                UpdateChannel.Beta,
                Target,
                "next+page",
                TestContext.CancellationToken);
        CollectionAssert.AreEqual(
            new[]
            {
                "read",
                "ordinary"
            },
            page.Items.Select(x => x.Id).ToArray());
        Assert.AreEqual("more", page.NextCursor);
        Assert.Contains("cursor=next%2Bpage", query!);
        Assert.Contains("channel=beta", query!);
        Assert.Contains("platform=linux", query!);
        Assert.Contains("package=tar-gz", query!);
    }

    [TestMethod]
    [DataRow(UpdateChannel.Beta, "beta")]
    [DataRow(UpdateChannel.Nightly, "nightly")]
    public async Task ImportantOnlyContinuesPastReadItemsAndStopsAtUnpinnedItems(
        UpdateChannel channel,
        string slug)
    {
        var queries = new List<string>();
        using var http = new HttpClient(
            new StubHttpMessageHandler((request, _) =>
            {
                queries.Add(request.RequestUri!.Query);
                return queries.Count == 1
                    ? Page("page-2", Item("read"))
                    : Page("page-3", Item("READ"), Item("new"), Item("ordinary", false));
            }));

        var unread = await CreateManager(http)
            .FetchUnreadPagesAsync(
                channel,
                Target,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "read"
                },
                true,
                TestContext.CancellationToken);

        Assert.AreEqual("new", unread.Single().Id);
        Assert.HasCount(2, queries);
        Assert.Contains("cursor=page-2", queries[1]);
        Assert.Contains($"channel={slug}", queries[1]);
        Assert.Contains("platform=linux", queries[1]);
        Assert.Contains("package=tar-gz", queries[1]);
    }

    [TestMethod]
    public async Task RepeatedCursorStopsWithoutRepeatingAnnouncements()
    {
        var requests = 0;
        using var http = new HttpClient(
            new StubHttpMessageHandler((_, _) =>
                ++requests == 1
                    ? Page("same", Item("first"))
                    : Page("same", Item("FIRST"), Item("second", false))));

        var unread = await CreateManager(http)
            .FetchUnreadPagesAsync(
                UpdateChannel.Release,
                Target,
                new HashSet<string>(),
                false,
                TestContext.CancellationToken);

        Assert.AreEqual(2, requests);
        Assert.HasCount(2, unread);
        Assert.AreEqual("first", unread[0].Id);
        Assert.AreEqual("second", unread[1].Id);
    }

    [TestMethod]
    public async Task SkipsReadPinnedPagesAndStopsAtUnreadDisplayLimit()
    {
        var requests = 0;
        using var http = new HttpClient(
            new StubHttpMessageHandler((_, _) =>
                Page(
                    $"page-{++requests}",
                    requests <= 6 ? Item("already-read") : Item($"new-{requests}", false))));

        var unread = await CreateManager(http)
            .FetchUnreadPagesAsync(
                UpdateChannel.Release,
                Target,
                new HashSet<string>
                {
                    "already-read"
                },
                false,
                TestContext.CancellationToken);

        Assert.HasCount(20, unread);
        Assert.AreEqual(26, requests);
    }

    [TestMethod]
    public async Task FailedNextPageKeepsAlreadyFetchedAnnouncements()
    {
        var requests = 0;
        using var http = new HttpClient(
            new StubHttpMessageHandler((_, _) =>
                ++requests == 1
                    ? Page("next", Item("first"))
                    : Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))));

        var unread = await CreateManager(http)
            .FetchUnreadPagesAsync(
                UpdateChannel.Release,
                Target,
                new HashSet<string>(),
                false,
                TestContext.CancellationToken);

        Assert.AreEqual(2, requests);
        Assert.AreEqual("first", unread.Single().Id);
    }

    [TestMethod]
    public async Task CallerCancellationDiscardsPartialResults()
    {
        using var source =
            CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        var requests = 0;
        using var http = new HttpClient(
            new StubHttpMessageHandler((_, token) =>
            {
                if (++requests == 1)
                    return Page("next", Item("first"));

                source.Cancel();
                return Task.FromCanceled<HttpResponseMessage>(token);
            }));

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            CreateManager(http)
                .FetchUnreadPagesAsync(
                    UpdateChannel.Release,
                    Target,
                    new HashSet<string>(),
                    false,
                    source.Token));
        Assert.AreEqual(2, requests);
    }
}