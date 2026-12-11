using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.Minecraft.Launch;
using PCL.Core.Minecraft.Profile;
using PCL.UI;

namespace PCL.Services;

/// <summary>PCL 启动前的产品策略。</summary>
public static class LaunchPolicy
{
    private const string PurchaseUrl =
        "https://www.xbox.com/zh-cn/games/store/minecraft-java-bedrock-edition-for-pc/9nxp44l49shj";

    private static readonly HashSet<int> DonateLaunchCounts =
    [
        10, 20, 40, 60, 80, 100, 120, 150, 200, 250, 300, 350, 400, 500,
        600, 700, 800, 900, 1000, 1200, 1400, 1600, 1800, 2000
    ];

    /// <summary>返回 null 表示用户取消启动。</summary>
    public static LaunchOverrides? Run(LaunchOverrides overrides)
    {
#if BETA
        _ShowDonateHint();
#endif
#if !DEBUG && !DEBUGCI
        var purchase = _ShowPurchaseHint(overrides);
        if (purchase is null)
            return null;
        overrides = purchase;
#endif
        return overrides;
    }

#if BETA
    private static void _ShowDonateHint()
    {
        if (!DonateLaunchCounts.Contains(States.System.LaunchCount)) return;
        LauncherCommon.RunInNewThread(
            () =>
            {
                if (UiInteraction.MessageBlockingOnWorkerThread(
                        Lang.Text("Minecraft.Launch.Donate.Message", States.System.LaunchCount),
                        Lang.Text("Minecraft.Launch.Donate.Title", States.System.LaunchCount),
                        Lang.Text("Minecraft.Launch.Donate.Support"),
                        Lang.Text("Minecraft.Launch.Donate.Decline"))
                    == 1)
                    UiInteraction.OpenWebsite("https://afdian.com/a/LTCat");
            },
            "Donate");
    }
#endif

#if !DEBUG && !DEBUGCI
    private static LaunchOverrides? _ShowPurchaseHint(LaunchOverrides overrides)
    {
        if (ProfileService.HasMicrosoftProfile)
            return overrides;

        if (Lang.IsFeaturesUnrestricted)
        {
            if (UiInteraction.MessageBlockingOnWorkerThread(
                    Lang.Text("Minecraft.Launch.PurchaseHint.Message"),
                    Lang.Text("Minecraft.Launch.PurchaseHint.Title"),
                    Lang.Text("Minecraft.Launch.PurchaseHint.Purchase"),
                    Lang.Text("Minecraft.Launch.PurchaseHint.Later"))
                == 1)
                UiInteraction.OpenWebsite(PurchaseUrl);
            return overrides;
        }

        var result = UiInteraction.MessageBlockingOnWorkerThread(
            Lang.Text("Minecraft.Launch.AccountVerification.Message"),
            Lang.Text("Minecraft.Launch.AccountVerification.Title"),
            Lang.Text("Minecraft.Launch.AccountVerification.Purchase"),
            Lang.Text("Minecraft.Launch.AccountVerification.Demo"),
            Lang.Text("Minecraft.Launch.AccountVerification.Back"));
        switch (result)
        {
            case 1:
                UiInteraction.OpenWebsite(PurchaseUrl);
                return overrides;
            case 2:
                return overrides with
                {
                    UseDemoMode = true
                };
            default:
                return null;
        }
    }
#endif
}