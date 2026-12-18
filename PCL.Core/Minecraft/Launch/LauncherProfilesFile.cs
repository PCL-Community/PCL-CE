using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using PCL.Core.IO;
using PCL.Core.Logging;
using PCL.Core.Utils;

namespace PCL.Core.Minecraft.Launch;

/// <summary>维护 Minecraft 根目录的 launcher_profiles.json。</summary>
public static class LauncherProfilesFile
{
    public static void EnsureExists(string gameDirectory)
    {
        var path = Path.Combine(gameDirectory, "launcher_profiles.json");
        if (File.Exists(path)) return;
        var now = DateTime.Now;
        var json = new JsonObject
        {
            ["profiles"] = new JsonObject
            {
                ["PCL"] = new JsonObject
                {
                    ["icon"] = "Grass",
                    ["name"] = "PCL CE",
                    ["lastVersionId"] = "latest-release",
                    ["type"] = "latest-release",
                    ["lastUsed"] = now.ToString(
                        "yyyy'-'MM'-'dd'T'HH':'mm':'ss'.0000Z'",
                        CultureInfo.InvariantCulture)
                }
            },
            ["selectedProfile"] = "PCL",
            ["clientToken"] = "23323323323323323323323323323333"
        };
        Files.WriteAllText(
            path,
            json.ToJsonString(),
            Encoding.GetEncoding("GB18030"));
    }

    public static void MergeMicrosoftProfile(string gameDirectory, LaunchCredential credential)
    {
        if (!string.Equals(credential.Type, "Microsoft", StringComparison.OrdinalIgnoreCase))
            return;

        var path = Path.Combine(gameDirectory, "launcher_profiles.json");
        try
        {
            EnsureExists(gameDirectory);
            var root = JsonCompat.ParseNode(Files.ReadAllTextOrEmpty(path)) as JsonObject
                ?? new JsonObject();
            var replacement = new JsonObject
            {
                ["authenticationDatabase"] = new JsonObject
                {
                    ["00000111112222233333444445555566"] = new JsonObject
                    {
                        ["username"] = credential.Name.Replace("\"", "-"),
                        ["profiles"] = new JsonObject
                        {
                            ["66666555554444433333222221111100"] = new JsonObject
                            {
                                ["displayName"] = credential.Name
                            }
                        }
                    }
                },
                ["clientToken"] = credential.ClientToken,
                ["selectedUser"] = new JsonObject
                {
                    ["account"] = "00000111112222233333444445555566",
                    ["profile"] = "66666555554444433333222221111100"
                }
            };

            var merged = Files.MergeJson(root, replacement);
            Files.WriteAllText(path, merged.ToJsonString(), Encoding.GetEncoding("GB18030"));
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Launch", "更新 launcher_profiles.json 失败");
        }
    }
}