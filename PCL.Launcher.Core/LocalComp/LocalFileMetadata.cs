using System.Globalization;
using System.IO.Compression;
using System.Text;
using PCL.Core.IO;
using PCL.Core.Utils;

namespace PCL;

public static partial class LocalComp
{
    public partial class LocalCompFile
    {
        internal void LookupMetadata(ZipArchive jar, string? loaderType = null)
        {
            _TryParseMcmodInfo(jar);
            _TryParseFabricModJson(jar, loaderType);
            if (!_TryParseQuiltModJson(jar, loaderType) && !_TryParseModsToml(jar, loaderType))
            {
                _TryParseFmlCacheAnnotation(jar);
                _TryExtractResourcePackIcon(jar);
            }

            _NormalizeVersionFromManifest(jar);
        }

        private static string? _DetectLoader(ZipArchive jar)
        {
            var hasFabric = jar.GetEntry("fabric.mod.json") is not null;
            var hasQuilt = jar.GetEntry("quilt.mod.json") is not null;
            var hasNeoForge = jar.GetEntry("META-INF/neoforge.mods.toml") is not null;
            var hasForge = jar.GetEntry("META-INF/mods.toml") is not null
                || jar.GetEntry("mcmod.info") is not null;

            return hasFabric ? "Fabric"
                : hasQuilt ? "Quilt"
                : hasNeoForge ? "NeoForge"
                : hasForge ? "Forge"
                : null;
        }

        private void _TryParseMcmodInfo(ZipArchive jar)
        {
            try
            {
                var infoObject = _ReadMcmodInfoObject(jar);
                if (infoObject is null)
                    return;
                _ApplyMcmodInfoMetadata(infoObject, jar);
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(
                    ex,
                    $"读取 mcmod.info 时出现未知错误（{path}）",
                    LauncherLogLevel.Developer);
            }
        }

        private static JsonObject? _ReadMcmodInfoObject(ZipArchive jar)
        {
            var hasModernMetadata =
                jar.GetEntry("fabric.mod.json") is not null
                || jar.GetEntry("quilt.mod.json") is not null
                || jar.GetEntry("META-INF/mods.toml") is not null
                || jar.GetEntry("META-INF/neoforge.mods.toml") is not null;
            if (hasModernMetadata)
                return null;

            var infoEntry = jar.GetEntry("mcmod.info");
            if (infoEntry is null)
                return null;

            var infoString = Files.ReadAllTextOrEmpty(infoEntry.Open());
            if (infoString.Length < 15)
                return null;

            var jsonObject = LauncherCommon.GetJson(infoString);
            return jsonObject.GetValueKind() == JsonValueKind.Array
                ? jsonObject[0] as JsonObject
                : jsonObject["modList"]?[0] as JsonObject;
        }

        private void _ApplyMcmodInfoMetadata(JsonObject infoObject, ZipArchive jar)
        {
            Name = infoObject["name"]?.ToString() ?? "";
            Description = infoObject["description"]?.ToString();
            Version = infoObject["version"]?.ToString();
            Url = infoObject["url"]?.ToString();
            ModId = infoObject["modid"]?.ToString();

            if (infoObject["authorList"] is JsonArray authorJson)
            {
                var author = authorJson
                    .Select(token => token?.ToString())
                    .OfType<string>()
                    .ToList();

                if (author.Count != 0)
                    Authors = author.Join(", ");
            }

            var logoFile = infoObject["logoFile"]?.ToString();
            if (logoFile is not null)
            {
                var logoItem = jar.GetEntry(logoFile);
                if (logoItem is not null)
                    _SaveLogoFromEntry(logoItem);
            }

            if (infoObject["requiredMods"] is JsonArray requiredMods)
                _AddDependencyTokens(requiredMods);
            if (infoObject["dependencies"] is JsonArray dependencies)
                _AddDependencyTokens(dependencies);
        }

        private void _AddDependencyTokens(JsonArray tokens)
        {
            foreach (var item in tokens)
            {
                var rawToken = item?.ToString();
                if (!string.IsNullOrEmpty(rawToken))
                    _AddDependencyToken(rawToken);
            }
        }

        private void _AddDependencyToken(string token)
        {
            var id = token[(token.IndexOfF(":") + 1)..];
            if (id.Contains('@'))
            {
                var parts = id.Split("@");
                AddDependency(parts[0], parts[1]);
            }
            else
            {
                AddDependency(id);
            }
        }

        private void _AddFabricDependencies(JsonObject? dependencies)
        {
            if (dependencies is null)
                return;
            foreach (var dep in dependencies)
                AddDependency(dep.Key, _ParseFabricDependencyVersion(dep.Value));
        }

        private static string? _ParseFabricDependencyVersion(JsonNode? value)
        {
            var version = value is JsonArray arr
                ? string.Join(
                    " || ",
                    arr.Select(x => x?.ToString()).Where(x => !string.IsNullOrEmpty(x)))
                : value?.ToString();
            return string.IsNullOrEmpty(version) ? null : version;
        }

        private void _TryParseFabricModJson(ZipArchive jar, string? loaderType)
        {
            try
            {
                var fabricObject = _ReadFabricModObject(jar, loaderType);
                if (fabricObject is null)
                    return;
                _ApplyFabricModMetadata(fabricObject, jar);
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(
                    ex,
                    $"读取 fabric.mod.json 时出错（{path}）",
                    LauncherLogLevel.Developer);
            }
        }

        private static JsonObject? _ReadFabricModObject(ZipArchive jar, string? loaderType)
        {
            var fabricEntry = string.Equals(
                loaderType,
                "Fabric",
                StringComparison.OrdinalIgnoreCase)
                ? jar.GetEntry("fabric.mod.json")
                : null;
            if (fabricEntry is null)
                return null;

            var fabricText = Files.ReadAllTextOrEmpty(fabricEntry.Open(), Encoding.UTF8);
            return !fabricText.Contains("schemaVersion")
                ? null
                : LauncherCommon.GetJson(fabricText) as JsonObject;
        }

        private void _ApplyFabricModMetadata(JsonObject fabricObject, ZipArchive jar)
        {
            if (fabricObject.ContainsKey("name"))
                Name = fabricObject["name"]?.ToString() ?? "";
            if (fabricObject.ContainsKey("version"))
                Version = fabricObject["version"]?.ToString();
            if (fabricObject.ContainsKey("description"))
                Description = fabricObject["description"]?.ToString();
            if (fabricObject.ContainsKey("id"))
                ModId = fabricObject["id"]?.ToString();
            if (fabricObject["contact"]?["homepage"] is not null)
                Url = fabricObject["contact"]?["homepage"]?.ToString();

            if (fabricObject["authors"] is JsonArray authorJson)
            {
                var authorList = authorJson
                    .Select(t => t?.ToString())
                    .Where(t => t is not null)
                    .ToList();
                if (authorList.Count != 0)
                    Authors = string.Join(", ", authorList);
            }

            var logoFile = fabricObject["icon"]?.ToString();
            if (logoFile != null)
            {
                var logoItem = jar.GetEntry(logoFile);
                if (logoItem is not null)
                    _SaveLogoFromEntry(logoItem);
            }

            if (fabricObject["depends"] is JsonObject depends)
                _AddFabricDependencies(depends);
        }

        private bool _TryParseQuiltModJson(ZipArchive jar, string? loaderType)
        {
            try
            {
                var quiltObject = _ReadQuiltLoaderObject(jar, loaderType);
                if (quiltObject is null)
                    return false;

                _ApplyQuiltMetadata(quiltObject, jar);
                return true;
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(
                    ex,
                    $"读取 quilt.mod.json 时出现未知错误（{path}）",
                    LauncherLogLevel.Developer);
                return false;
            }
        }

        private static JsonObject? _ReadQuiltLoaderObject(ZipArchive jar, string? loaderType)
        {
            var quiltEntry = string.Equals(loaderType, "Quilt", StringComparison.OrdinalIgnoreCase)
                ? jar.GetEntry("quilt.mod.json")
                : null;
            if (quiltEntry is null)
                return null;

            var quiltText = Files.ReadAllTextOrEmpty(quiltEntry.Open(), Encoding.UTF8);
            return !quiltText.Contains("schema_version")
                ? null
                : (LauncherCommon.GetJson(quiltText) as JsonObject)?["quilt_loader"] as JsonObject;
        }

        private void _ApplyQuiltMetadata(JsonObject quiltObject, ZipArchive jar)
        {
            if (quiltObject.ContainsKey("id"))
                ModId = quiltObject["id"]?.ToString();
            if (quiltObject.ContainsKey("version"))
                Version = quiltObject["version"]?.ToString();
            if (quiltObject["metadata"] is JsonObject quiltMetadata)
            {
                if (quiltMetadata.ContainsKey("name"))
                    Name = quiltMetadata["name"]?.ToString() ?? "";
                if (quiltMetadata.ContainsKey("description"))
                    Description = quiltMetadata["description"]?.ToString();
                if (quiltMetadata.ContainsKey("contact"))
                    Url = quiltMetadata["contact"]?["homepage"]?.ToString();
            }

            if (!quiltObject.ContainsKey("icon"))
                return;

            var logoFile = quiltObject["icon"]?.ToString();
            if (logoFile is null)
                return;

            var logoItem = jar.GetEntry(logoFile);
            if (logoItem is not null)
                _SaveLogoFromEntry(logoItem);
        }

        private bool _TryParseModsToml(ZipArchive jar, string? loaderType)
        {
            try
            {
                var tomlText = _ReadModsTomlText(jar, loaderType);
                if (tomlText is null)
                    return false;

                var lines = _ReadTomlLines(tomlText);
                var tomlData = _ParseTomlData(lines);

                var modSection = tomlData.FirstOrDefault(section => section.Name == "mods");
                if (modSection is null
                    || !modSection.Values.TryGetValue("modId", out var value))
                    return false;

                ModId = value?.ToString();
                if (_modId is null)
                    return false;

                _ApplyModsTomlMetadata(modSection, tomlData);
                return true;
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(
                    ex,
                    $"读取 mods.toml 时出现未知错误（{path}）",
                    LauncherLogLevel.Developer);
            }

            return false;
        }

        private static string? _ReadModsTomlText(ZipArchive jar, string? loaderType)
        {
            ZipArchiveEntry? tomlEntry = null;
            if (string.Equals(loaderType, "NeoForge", StringComparison.OrdinalIgnoreCase))
                tomlEntry =
                    jar.GetEntry("META-INF/neoforge.mods.toml")
                    ?? jar.GetEntry("META-INF/mods.toml");
            else if (string.Equals(loaderType, "Forge", StringComparison.OrdinalIgnoreCase))
                tomlEntry =
                    jar.GetEntry("META-INF/mods.toml")
                    ?? jar.GetEntry("META-INF/neoforge.mods.toml");

            if (tomlEntry is null)
                return null;

            string tomlText;
            using (var reader = new StreamReader(tomlEntry.Open()))
            {
                tomlText = reader.ReadToEnd();
            }

            return tomlText.Length < 15
                ? null
                : tomlText;
        }

        private static List<string> _ReadTomlLines(string tomlText)
        {
            var lines = new List<string>();
            var rawLines = tomlText
                .Replace("\r\n", "\n")
                .Replace("\r", "\n")
                .Split('\n');

            foreach (var rawLine in rawLines)
            {
                var line = rawLine;
                if (line.StartsWithF("#"))
                    continue;

                if (line.Contains('#'))
                    line = line[..line.IndexOfF("#")];

                line = line.Trim(' ', '\t', '　');
                if (!string.IsNullOrEmpty(line))
                    lines.Add(line);
            }

            return lines;
        }

        private static List<TomlSection> _ParseTomlData(List<string> lines)
        {
            var tomlData = new List<TomlSection>
            {
                new("", new Dictionary<string, object>())
            };

            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                if (line.StartsWithF("[") && line.EndsWithF("]"))
                {
                    var header = line.Trim('[', ']');
                    tomlData.Add(new TomlSection(header, new Dictionary<string, object>()));
                    continue;
                }

                if (!line.Contains('='))
                    continue;

                var key = line[..line.IndexOfF("=")].TrimEnd(' ', '\t', '　');
                var rawValue = line[(line.IndexOfF("=") + 1)..].TrimStart(' ', '\t', '　');
                var value = _ParseTomlValue(lines, ref i, rawValue);

                var lastPair = tomlData[^1];
                lastPair.Values[key] = value;
            }

            return tomlData;
        }

        private static object _ParseTomlValue(List<string> lines, ref int index, string rawValue)
        {
            if (rawValue.StartsWithF("\"") && rawValue.EndsWithF("\""))
                return rawValue.Trim('\"');

            if (rawValue.StartsWithF("'''"))
                return _ParseMultilineTomlString(lines, ref index, rawValue);

            if (rawValue.Equals("true", StringComparison.CurrentCultureIgnoreCase)
                || rawValue.Equals("false", StringComparison.CurrentCultureIgnoreCase))
                return rawValue.Equals("true", StringComparison.CurrentCultureIgnoreCase);

            if (double.TryParse(rawValue, out var num))
                return num;

            return rawValue;
        }

        private static string _ParseMultilineTomlString(
            List<string> lines,
            ref int index,
            string rawValue)
        {
            var valueLines = new List<string>
            {
                rawValue.Replace("'''", "")
            };
            if (!rawValue.EndsWithF("'''") || rawValue.Length == 3)
                while (index < lines.Count - 1)
                {
                    index++;
                    var valueLine = lines[index];
                    if (valueLine.EndsWithF("'''"))
                    {
                        valueLines.Add(valueLine.Replace("'''", ""));
                        break;
                    }

                    valueLines.Add(valueLine);
                }

            return string
                .Join("\n", valueLines)
                .Trim('\n')
                .Replace("\n", "\r\n");
        }

        private void _ApplyModsTomlMetadata(
            TomlSection modSection,
            List<TomlSection> tomlData)
        {
            _ApplyTomlDisplayMetadata(modSection.Values, tomlData);

            var ownModId = _modId?.ToLowerInvariant();
            if (string.IsNullOrEmpty(ownModId))
                return;

            foreach (var (name, depEntry) in tomlData)
            {
                var headerL = name.ToLowerInvariant();
                string declarerId;
                if (headerL == "dependencies")
                    declarerId = ownModId;
                else if (headerL.StartsWithF("dependencies."))
                    declarerId = headerL["dependencies.".Length..].Trim('"');
                else
                    continue;

                if (!string.Equals(declarerId, ownModId, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!depEntry.TryGetValue("modId", out var value))
                    continue;

                var depModId = value?.ToString();
                if (string.IsNullOrWhiteSpace(depModId))
                    continue;

                var type = depEntry.TryGetValue("type", out var typeValue)
                    ? typeValue?.ToString()?.ToLowerInvariant()
                    : null;
                if (type is "incompatible" or "discouraged")
                    continue;
                if (depEntry.TryGetValue("side", out var side)
                    && string.Equals(
                        side?.ToString(),
                        "server",
                        StringComparison.OrdinalIgnoreCase))
                    continue;
                if (type == "optional"
                    || (depEntry.TryGetValue("mandatory", out var mandatoryValue)
                        && string.Equals(
                            mandatoryValue?.ToString(),
                            "false",
                            StringComparison.OrdinalIgnoreCase)))
                    continue;

                var range = depEntry.TryGetValue("versionRange", out var rangeValue)
                    ? rangeValue?.ToString()
                    : null;
                AddDependency(depModId, range);
            }
        }

        private void _ApplyTomlDisplayMetadata(
            Dictionary<string, object> modEntry,
            List<TomlSection> tomlData)
        {
            if (modEntry.TryGetValue("displayName", out var displayName))
                Name = displayName?.ToString() ?? "";
            if (modEntry.TryGetValue("description", out var description))
                Description = description?.ToString();
            if (modEntry.TryGetValue("version", out var version))
                Version = version?.ToString();

            if (tomlData[0].Values.TryGetValue("displayURL", out var value))
                Url = value?.ToString();
            if (tomlData[0].Values.TryGetValue("authors", out var value1))
                Authors = value1?.ToString();
        }

        private void _TryParseFmlCacheAnnotation(ZipArchive jar)
        {
            try
            {
                var fmlObject = _FindFmlModAnnotation(jar);
                if (fmlObject is null)
                    return;
                _ApplyFmlAnnotation(fmlObject);
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(ex, $"读取 fml_cache_annotation.json 时出现未知错误（{path}）");
            }
        }

        private static JsonObject? _FindFmlModAnnotation(ZipArchive jar)
        {
            var fmlEntry = jar.GetEntry("META-INF/fml_cache_annotation.json");
            if (fmlEntry is null)
                return null;

            var fmlText = Files.ReadAllTextOrEmpty(fmlEntry.Open(), Encoding.UTF8);
            if (!fmlText.Contains("Lnet/minecraftforge/fml/common/Mod;"))
                return null;

            if (LauncherCommon.GetJson(fmlText) is not JsonObject fmlJson)
                return null;

            foreach (var modFilePair in fmlJson)
            {
                if (modFilePair.Value?["annotations"] is not JsonArray modFileAnnos)
                    continue;

                foreach (var modFileAnno in modFileAnnos)
                {
                    var name = modFileAnno?["name"]?.ToString();
                    if (name != "Lnet/minecraftforge/fml/common/Mod;")
                        continue;

                    if (modFileAnno?["values"] is JsonObject values)
                        return values;

                    break;
                }
            }

            return null;
        }

        private void _ApplyFmlAnnotation(JsonObject fmlObject)
        {
            if (fmlObject["useMetadata"]?["value"]?.ToString()?.ToLower() == "true")
            {
                var value = fmlObject["modid"]?["value"]?.ToString();
                if (value is null)
                    return;

                value = value.ToLower().RegexSeek(RegexPatterns.ModIdMatch);
                if (value is not null
                    && !value.Equals("name", StringComparison.InvariantCulture)
                    && value.Length > 1
                    && LauncherText.Val(value).ToString(CultureInfo.InvariantCulture) != value
                    && !possibleModId.Contains(value))
                    possibleModId.Add(value);
                return;
            }

            if (fmlObject.ContainsKey("name"))
                Name = fmlObject["name"]?["value"]?.ToString() ?? "";
            if (fmlObject.ContainsKey("version"))
                Version = fmlObject["version"]?["value"]?.ToString();
            if (fmlObject.ContainsKey("modid"))
                ModId = fmlObject["modid"]?["value"]?.ToString();

            if (fmlObject["serverSideOnly"]?["value"]?.ToObject<bool>() == true)
                return;

            var depMinecraft = fmlObject["acceptedMinecraftVersions"]?["value"]?.ToString();
            if (!string.IsNullOrEmpty(depMinecraft))
                AddDependency("minecraft", depMinecraft);

            var deps = fmlObject["dependencies"]?["value"]?.ToString();
            if (string.IsNullOrEmpty(deps))
                return;

            foreach (var item in deps.Split(";"))
            {
                if (string.IsNullOrEmpty(item) || !item.StartsWithF("required-"))
                    continue;

                _AddDependencyToken(item);
            }
        }

        private void _TryExtractResourcePackIcon(ZipArchive jar)
        {
            try
            {
                var packPngEntry = jar.GetEntry("pack.png");
                if (packPngEntry is null)
                    return;

                try
                {
                    _SaveLogoFromEntry(packPngEntry);
                    LauncherCommon.Log($"成功提取资源包图标：{path}", LauncherLogLevel.Developer);
                }
                catch (Exception logoEx)
                {
                    LauncherCommon.Log(
                        logoEx,
                        $"提取 pack.png 图标失败（{path}）",
                        LauncherLogLevel.Developer);
                }
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(
                    ex,
                    $"识别资源包图标时出现未知错误（{path}）",
                    LauncherLogLevel.Developer);
            }
        }

        private void _SaveLogoFromEntry(ZipArchiveEntry logoItem)
        {
            var md5 = LauncherCommon.GetStringMd5(
                logoItem.Length + logoItem.CompressedLength + path);
            Logo = Path.Combine(LauncherPaths.Temp, "Cache", "Images", $"{md5}.png");
            using var entryStream = logoItem.Open();
            Files.WriteAllStream(Logo, entryStream);
        }

        private void _NormalizeVersionFromManifest(ZipArchive jar)
        {
            if (_version == "version")
                _NormalizeVersionFromManifestCore(jar);

            if (_version is not null
                && !(_version.Contains('.') || _version.Contains('-')))
                Version = null;
        }

        private void _NormalizeVersionFromManifestCore(ZipArchive jar)
        {
            try
            {
                var metaEntry = jar.GetEntry("META-INF/MANIFEST.MF");
                if (metaEntry is null)
                    return;

                var metaString = Files
                    .ReadAllTextOrEmpty(metaEntry.Open())
                    .Replace(" :", ":")
                    .Replace(": ", ":");
                const string versionHeader = "Implementation-Version:";
                if (!metaString.Contains(versionHeader))
                    return;

                metaString = metaString[
                    (metaString.IndexOfF(versionHeader) + versionHeader.Length)..
                ];
                metaString = metaString[..metaString.IndexOfAny(['\r', '\n'])].Trim();
                Version = metaString;
            }
            catch (Exception)
            {
                LauncherCommon.Log($"获取 META-INF 中的版本信息失败（{path}）", LauncherLogLevel.Developer);
                Version = null;
            }
        }

        private sealed record TomlSection(
            string Name,
            Dictionary<string, object> Values);
    }
}