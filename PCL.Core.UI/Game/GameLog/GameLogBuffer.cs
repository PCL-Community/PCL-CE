using Avalonia.Collections;

namespace PCL.Core.UI.Game.Log;

/// <summary>单个游戏会话的显示缓冲区。</summary>
public sealed class GameLogBuffer
{
    public AvaloniaList<GameLogEntry> Lines { get; } = [];

    internal void Append(IReadOnlyList<GameLogEntry> entries, ulong limit)
    {
        var keep = (int)Math.Min(limit, (ulong)entries.Count);
        Trim(limit - (ulong)keep);
        if (keep == 0) return;
        Lines.AddRange(keep == entries.Count ? entries : entries.Skip(entries.Count - keep));
    }

    internal void Trim(ulong limit)
    {
        if ((ulong)Lines.Count > limit)
            Lines.RemoveRange(0, Lines.Count - (int)limit);
    }
}