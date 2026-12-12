using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;

namespace PCL.Core.IO.Download;

/// <summary>文件校验规则。哈希长度自动识别 MD5、SHA1、SHA256。</summary>
public sealed record FileExpectation(
    long ActualSize = -1,
    string? Hash = null,
    bool CanUseExistsFile = true,
    bool IsJson = false)
{
    public string? RequiredObjectProperty { get; init; }

    public string? Check(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
                return $"文件不存在：{path}";

            var errors = new List<string>();
            var hashOk = false;
            if (!string.IsNullOrWhiteSpace(Hash))
            {
                var actual = Hash.Length switch
                {
                    < 35 => Files.GetFileMd5(path),
                    64 => Files.GetFileSha256(path),
                    _ => Files.GetFileSha1(path)
                };
                hashOk = string.Equals(Hash, actual, StringComparison.OrdinalIgnoreCase);
                if (!hashOk)
                    errors.Add($"哈希不匹配：期望 {Hash}，实际 {actual}");
            }

            if (ActualSize >= 0 && info.Length != ActualSize && !hashOk)
                errors.Add($"文件大小不匹配：期望 {ActualSize}，实际 {info.Length}");

            if (IsJson)
            {
                var text = Files.ReadAllTextOrEmpty(path);
                if (string.IsNullOrWhiteSpace(text))
                    errors.Add("JSON 文件为空");
                else
                    try
                    {
                        var root = JsonNode.Parse(text);
                        if (RequiredObjectProperty != null
                            && root?[RequiredObjectProperty] is not JsonObject)
                            errors.Add($"JSON 缺少对象字段 {RequiredObjectProperty}");
                    }
                    catch (Exception ex)
                    {
                        errors.Add("JSON 解析失败：" + ex.Message);
                    }
            }

            return errors.Count == 0 ? null : string.Join("；", errors);
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    public bool IsSatisfied(string path)
    {
        return Check(path) is null;
    }
}