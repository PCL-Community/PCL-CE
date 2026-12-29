using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.UI.Animation.Core;
using PCL.Core.UI.Controls.Markdown;
using PCL.Core.UI.Dialogs;
using PCL.Navigation;
using PCL.UI.Controls;
using PCL.UI.Dialogs;
using PCL.Views.Pages.Setup;

namespace PCL.Test.UI;

[TestClass]
[DoNotParallelize]
public sealed class MarkdownInteractionTest
{
    [TestMethod]
    public Task EnterActivatesMarkdownBeforeTheDefaultDialogButton()
    {
        return InWindow(window =>
        {
            var model = new DialogViewModel(
                new MarkdownDialogRequest
                {
                    Title = "更新日志",
                    Content =
                        "[详情](#target)\n\n<details><summary>日志</summary>\n\n# target\n\n</details>"
                });
            var dialog = new MyMsgMarkdown(model);
            window.Content = dialog;
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var disclosure = dialog.GetVisualDescendants().OfType<MarkdownDisclosure>().Single();
            var link = dialog.GetVisualDescendants().OfType<MarkdownText>().First();
            Assert.IsTrue(link.Focus(NavigationMethod.Tab));
            Assert.IsFalse(disclosure.Expanded);
            Enter(window);
            Assert.IsFalse(model.IsClosed);
            Assert.IsTrue(disclosure.Expanded);

            Assert.IsTrue(disclosure.GetVisualDescendants().OfType<Button>().First().Focus());
            Enter(window);
            Assert.IsFalse(disclosure.Expanded);
            Assert.IsFalse(model.IsClosed);

            Assert.IsTrue(dialog.FocusInitial());
            Enter(window);
            Assert.AreEqual(1, model.Result?.Button);
        });
    }

    [TestMethod]
    public Task ShiftWheelScrollsWideCodeWithoutScrollingTheHomepage()
    {
        return InWindow(window =>
        {
            var markdown = new MyMarkdown
            {
                Text = "```\n" + new string('X', 150) + "\n```\n\n" + LongBody
            };
            var outer = new MyScrollViewer
            {
                Content = markdown
            };
            window.Content = outer;
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var inner = markdown
                .GetVisualDescendants()
                .OfType<MarkdownHorizontalScrollViewer>()
                .Single();
            Assert.IsGreaterThan(outer.Viewport.Height, outer.Extent.Height);
            Assert.IsGreaterThan(inner.Viewport.Width, inner.Extent.Width);
            var point = inner.TranslatePoint(new Point(20, 12), window)!.Value;
            window.MouseWheel(point, new Vector(0, -1), RawInputModifiers.Shift);
            Assert.IsGreaterThan(0d, inner.Offset.X);
            Assert.AreEqual(0d, outer.Offset.Y);

            window.MouseWheel(point, new Vector(0, -1));
            Assert.IsGreaterThan(0d, outer.Offset.Y);
        });
    }

    [TestMethod]
    public Task OnlyReturningToTheSameFeedbackRouteRestoresReadingState()
    {
        return InWindow(window =>
        {
            var item = new FeedbackItem
            {
                Id = "128",
                Title = "Issue",
                Content = "<details><summary>日志</summary>Contents</details>\n\n" + LongBody,
                User = "author",
                Type = "Bug",
                LabelIds = [],
                Url = "https://github.com/PCL-Community/PCL-CE/issues/128"
            };
            var route = new FeedbackDetailParameter(item, null);
            var viewport = new PageViewport();
            var page = new PageFeedbackDetail();
            var scroll = page.PanScroll!;
            window.Content = viewport;
            window.Show();
            NavigateTo(route);
            Disclosure().Expanded = true;
            window.UpdateLayout();
            scroll.Offset = new Vector(0, 300);
            window.UpdateLayout();
            Assert.AreEqual(300d, scroll.Offset.Y);

            Leave();
            NavigateTo(route);
            Assert.IsTrue(Disclosure().Expanded);
            Assert.AreEqual(300d, scroll.Offset.Y);

            Leave();
            NavigateTo(new FeedbackDetailParameter(item, null));
            Assert.IsFalse(Disclosure().Expanded);
            Assert.AreEqual(0d, scroll.Offset.Y);

            MarkdownDisclosure Disclosure()
            {
                return page.GetVisualDescendants().OfType<MarkdownDisclosure>().Single();
            }

            void NavigateTo(FeedbackDetailParameter parameter)
            {
                viewport.Content = page;
                page.OnNavigatedTo(parameter);
                window.UpdateLayout();
                page.GetVisualDescendants().OfType<SelectableTextBlock>().First().Focus();
                Dispatcher.UIThread.RunJobs();
            }

            void Leave()
            {
                page.OnNavigatedFrom();
                viewport.Content = new Border();
                Dispatcher.UIThread.RunJobs();
                Assert.IsEmpty(page.GetLogicalDescendants().OfType<MarkdownView>());
            }
        });
    }

    private static string LongBody => string.Join("\n\n", Enumerable.Repeat("正文", 30));

    private static void Enter(Window window)
    {
        window.KeyPress(Key.Enter, RawInputModifiers.None, default, null);
        window.KeyRelease(Key.Enter, RawInputModifiers.None, default, null);
    }

    private static async Task InWindow(Action<Window> test)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Application));
        await session.Dispatch(
            () =>
            {
                var styles = Application.Current!.Styles;
                styles.Add(new FluentTheme());
                var uri = new Uri("avares://PCL.Launcher/UI/Styles/Controls/ScrollBars.axaml");
                styles.Add(
                    new StyleInclude(uri)
                    {
                        Source = uri
                    });
                var window = new Window
                {
                    Width = 540,
                    Height = 300
                };
                try
                {
                    AnimationService.Speed = 0;
                    test(window);
                }
                finally
                {
                    window.Close();
                    AnimationService.ResetSpeed();
                }
            },
            CancellationToken.None);
    }
}