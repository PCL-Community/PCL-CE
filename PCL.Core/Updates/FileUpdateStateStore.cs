using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using PCL.Core.App;
using PCL.Core.Logging;
using PCL.Core.Utils;

namespace PCL.Core.Updates;

public sealed class FileUpdateStateStore(string? statePath = null)
{
    private const string FileName = "update-state.json";

    private static readonly Lock _SyncRoot = new();

    private string _StatePath { get; } = statePath ?? Path.Combine(Paths.State, FileName);

    public static void ClearDefault()
    {
        new FileUpdateStateStore().Clear();
    }

    public UpdateState? Load()
    {
        lock (_SyncRoot)
        {
            if (!File.Exists(_StatePath))
                return null;

            try
            {
                var state = JsonSerializer.Deserialize<UpdateState>(
                    File.ReadAllText(_StatePath),
                    JsonCompat.SerializerOptions);
                if (state is null)
                    return null;

                if (string.IsNullOrWhiteSpace(state.ArtifactPath)
                    || !File.Exists(state.ArtifactPath))
                {
                    Clear();
                    return null;
                }

                return state;
            }
            catch (Exception ex)
            {
                LogWrapper.Warn(ex, "Update", "读取更新状态失败，已丢弃本地状态");
                Clear();
                return null;
            }
        }
    }

    public void Save(UpdateState state)
    {
        lock (_SyncRoot)
        {
            try
            {
                var directory = Path.GetDirectoryName(_StatePath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

                var tempPath = $"{_StatePath}.tmp";
                File.WriteAllText(
                    tempPath,
                    JsonSerializer.Serialize(state, JsonCompat.SerializerOptions));
                File.Move(tempPath, _StatePath, true);
            }
            catch (Exception ex)
            {
                LogWrapper.Warn(ex, "Update", "写入更新状态失败");
            }
        }
    }

    public void Clear()
    {
        lock (_SyncRoot)
        {
            try
            {
                if (File.Exists(_StatePath)) File.Delete(_StatePath);

                var tempPath = $"{_StatePath}.tmp";
                if (File.Exists(tempPath)) File.Delete(tempPath);
            }
            catch (Exception ex)
            {
                LogWrapper.Warn(ex, "Update", "清理更新状态失败");
            }
        }
    }
}