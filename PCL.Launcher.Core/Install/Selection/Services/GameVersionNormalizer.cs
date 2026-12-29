namespace PCL.Install.Selection;

/// <summary>将特殊 Minecraft 版本名（如 <c>∞</c>、<c>Combat Test 7c</c>）转换为组件源识别的统一格式。</summary>
public sealed class GameVersionNormalizer : IGameVersionNormalizer
{
    public string Normalize(string version)
    {
        return version.Any(character =>
            char.IsAsciiLetterUpper(character) || !char.IsAscii(character))
            ? version
                .Replace("∞", "infinite")
                .Replace("Combat Test 7c", "1.16_combat-3")
                .ToLowerInvariant()
            : version;
    }
}