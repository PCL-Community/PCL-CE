using PCL.Core.App.Localization;
using PCL.Core.Minecraft.Versioning;

namespace PCL;

/// <summary>
///     某个 Minecraft 实例的版本名、附加组件信息。
/// </summary>
public class McInstanceInfo
{
    public const string UnknownVanillaName = McVersionNormalizer.UnknownVersion;

    /// <summary>
    ///     Cleanroom 版本号，如 0.2.4-alpha。未安装或无法确定时为 <see langword="null" />。
    /// </summary>
    public string? Cleanroom;

    /// <summary>
    ///     Fabric 版本号，如 0.7.2.175。未安装或无法确定时为 <see langword="null" />。
    /// </summary>
    public string? Fabric;

    /// <summary>
    ///     Forge 版本号，如 31.1.2、14.23.5.2847。未安装或无法确定时为 <see langword="null" />。
    /// </summary>
    public string? Forge;

    /// <summary>
    ///     该实例是否安装了 Cleanroom。
    /// </summary>
    public bool HasCleanroom;

    /// <summary>
    ///     该实例是否安装了 Fabric。
    /// </summary>
    public bool HasFabric;

    /// <summary>
    ///     该实例是否安装了 Forge。
    /// </summary>
    public bool HasForge;

    /// <summary>
    ///     该实例是否安装了 LabyMod。
    /// </summary>
    public bool HasLabyMod;

    /// <summary>
    ///     该实例是否安装了 Legacy Fabric。
    /// </summary>
    public bool HasLegacyFabric;

    /// <summary>
    ///     该实例是否安装了 LiteLoader。
    /// </summary>
    public bool HasLiteLoader;

    /// <summary>
    ///     该实例是否安装了 NeoForge。
    /// </summary>
    public bool HasNeoForge;

    /// <summary>
    ///     该实例是否通过 JSON 安装了 OptiFine。
    /// </summary>
    public bool HasOptiFine;

    /// <summary>
    ///     该实例是否安装了 Quilt。
    /// </summary>
    public bool HasQuilt;

    /// <summary>
    ///     LabyMod 版本号，如 4.2.59。未安装或无法确定时为 <see langword="null" />。
    /// </summary>
    public string? LabyMod;

    /// <summary>
    ///     Legacy Fabric 版本号，如 0.7.2.175。未安装或无法确定时为 <see langword="null" />。
    /// </summary>
    public string? LegacyFabric;

    /// <summary>
    ///     NeoForge 版本号，如 21.0.2-beta、47.1.79。未安装或无法确定时为 <see langword="null" />。
    /// </summary>
    public string? NeoForge;

    /// <summary>
    ///     OptiFine 版本号，如 C8、C9_pre10。未安装或无法确定时为 <see langword="null" />。
    /// </summary>
    public string? OptiFine;

    /// <summary>
    ///     Quilt 版本号，如 0.26.1-beta.1、0.26.0。未安装或无法确定时为 <see langword="null" />。
    /// </summary>
    public string? Quilt;

    /// <summary>
    ///     指示原版版本号是否可靠（不是通过猜测获取）。
    /// </summary>
    public bool Reliable = true;

    /// <summary>
    ///     原版版本名，如 <c>26.4.1</c>、<c>26.1-snapshot-1</c>、<c>1.12.2</c>、<c>16w01a</c>、<c>b1.7.3</c>。
    /// </summary>
    public string VanillaName = UnknownVanillaName;

    /// <summary>
    ///     是否已识别出有效的原版版本名（非空且非 <see cref="UnknownVanillaName" />）。
    /// </summary>
    public bool HasValidVanillaName => !McVersionNormalizer.IsUnknown(VanillaName);

    /// <summary>
    ///     该实例对应的主版本/系列键（如 <c>1.21.4</c> → <c>1.21</c>，<c>26.9.1</c> → <c>26.9</c>）；
    ///     周快照、远古版或未知版本返回 <see langword="null" />。
    /// </summary>
    public string? VersionFamily =>
        McVersionNormalizer.TryGetReleaseFamily(VanillaName, out var family, allowPrerelease: true)
            ? family
            : null;

    /// <summary>
    ///     可供比较的 OptiFine 版本序数。
    /// </summary>
    public int OptiFineCode
    {
        get
        {
            if (string.IsNullOrEmpty(OptiFine))
                return 0;
            // 合法 OptiFine 版本形如 C8、C9_pre10、G5；
            // 旧版本缓存可能保存本地化的「未知版本」文本，不能把首字符当作版本字母参与排序。
            if (OptiFine.Length < 2
                || !char.IsAsciiLetter(OptiFine[0])
                || !char.IsAsciiDigit(OptiFine[1]))
                return 0;
            // 字母编号，如 G2 中的 G（7）
            var result = char.ToUpperInvariant(OptiFine.First()) - 'A' + 1;
            // 末尾数字，如 C5 beta4 中的 5
            result *= 100;
            result = (int)Math.Round(result + LauncherText.Val(OptiFine[1..].RegexSeek("[0-9]+") ?? ""));
            // 测试标记（正式版为 99，Pre[x] 为 50+x，Beta[x] 为 x）
            result *= 100;
            if (OptiFine.ContainsF("pre", true))
                result += 50;
            if (OptiFine.ContainsF("pre", true) || OptiFine.ContainsF("beta", true))
            {
                var lastChar = OptiFine[^1..];
                if (LauncherText.Val(lastChar) == 0d && lastChar != "0")
                    result += 1; // 为 pre 或 beta 结尾，视作 1
                else
                    result =
                        (int)Math.Round(
                            result
                            + LauncherText.Val(
                                OptiFine
                                    .ToLower()
                                    .RegexSeek("(?<=((pre)|(beta)))[0-9]+") ?? ""));
            }
            else
            {
                result += 99;
            }

            return result;
        }
    }

    /// <summary>
    ///     该版本是否安装了 Forgelike 加载器。
    /// </summary>
    public bool HasForgelike => HasForge || HasNeoForge || HasCleanroom;

    /// <summary>
    ///     可供比较的类 Forge 版本序数。
    /// </summary>
    public int ForgelikeCode
    {
        get
        {
            if (!HasForgelike)
                return 0;
            var forgelikeVersion = !string.IsNullOrEmpty(Forge) ? Forge : NeoForge;
            if (string.IsNullOrEmpty(forgelikeVersion))
                return 0;
            var segments = forgelikeVersion.RegexSearch(@"\d+");
            if (segments.Count == 0)
                return 0;
            return segments.Count switch
            {
                > 4 => (int)Math.Round(
                    LauncherText.Val(segments[0]) * 1000000d
                    + LauncherText.Val(segments[1]) * 10000d
                    + LauncherText.Val(segments[3])),
                3 => (int)Math.Round(
                    LauncherText.Val(segments[0]) * 1000000d
                    + LauncherText.Val(segments[1]) * 10000d
                    + LauncherText.Val(segments[2])),
                2 => (int)Math.Round(
                    LauncherText.Val(segments[0]) * 1000000d
                    + LauncherText.Val(segments[1]) * 10000d),
                _ => (int)Math.Round(LauncherText.Val(segments[0]) * 1000000d)
            };
        }
    }

    /// <summary>
    ///     该版本是否安装了 Fabriclike 加载器。
    /// </summary>
    public bool HasFabriclike => HasFabric || HasQuilt || HasLegacyFabric;

    /// <summary>
    ///     生成对此实例信息的用户友好的描述性字符串。
    /// </summary>
    public override string ToString()
    {
        var toStringRet = "";
        if (HasForge)
            toStringRet += ", Forge" + FormatVersion(Forge);
        if (HasNeoForge)
            toStringRet += ", NeoForge" + FormatVersion(NeoForge);
        if (HasCleanroom)
            toStringRet += ", Cleanroom" + FormatVersion(Cleanroom);
        if (HasFabric)
            toStringRet += ", Fabric" + FormatVersion(Fabric);
        if (HasLegacyFabric)
            toStringRet += ", LegacyFabric" + FormatVersion(LegacyFabric);
        if (HasQuilt)
            toStringRet += ", Quilt" + FormatVersion(Quilt);
        if (HasLabyMod)
            toStringRet += ", LabyMod" + FormatVersion(LabyMod);
        if (HasOptiFine)
            toStringRet += ", OptiFine" + FormatVersion(OptiFine);
        if (HasLiteLoader)
            toStringRet += ", LiteLoader";
        if (string.IsNullOrEmpty(toStringRet))
            return Lang.Text("Minecraft.Version.Vanilla") + " " + VanillaName;

        return VanillaName + toStringRet;
    }

    /// <summary>
    ///     将加载器版本号格式化为描述文本中的一段，例如 <c>" 47.2.0"</c>。
    ///     版本号未知时返回空字符串，便于调用方直接拼接。
    /// </summary>
    public static string FormatVersion(string? version, bool normalize = false)
    {
        if (string.IsNullOrEmpty(version)) return "";
        return " " + (normalize ? version.Replace("-", " ").Replace("_", " ") : version);
    }

    /// <summary>
    ///     版本字符串是否符合标准 Minecraft 原版格式，例如 <c>1.x</c>、<c>26.x</c>。
    /// </summary>
    public static bool IsFormatFit(string? version) =>
        McVersionNormalizer.IsStandardVersionFormat(version);

    /// <summary>
    ///     获取原版版本名用于展示；无法识别时返回当前语言的「未知版本」。
    /// </summary>
    public static string GetVanillaNameDisplay(string? vanillaName)
    {
        return McVersionNormalizer.IsUnknown(vanillaName)
            ? Lang.Text("Minecraft.Version.Unknown")
            : vanillaName!;
    }
}
