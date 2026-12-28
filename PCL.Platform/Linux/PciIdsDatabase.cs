namespace PCL.Platform;

/// <summary>读取系统 pci.ids 数据库，把 PCI 厂商/设备 ID 转换成可读名称与核心代号。</summary>
internal sealed class PciIdsDatabase
{
    private static readonly string[] CandidatePaths =
    [
        "/usr/share/hwdata/pci.ids",
        "/usr/share/misc/pci.ids",
        "/usr/share/pci.ids",
        "/usr/local/share/pci.ids"
    ];

    private readonly Dictionary<string, Dictionary<string, string?>> _vendors =
        new(StringComparer.OrdinalIgnoreCase);

    private int _missing;

    public void Add(string vendorId, string deviceId)
    {
        var vendor = Normalize(vendorId);
        if (!_vendors.TryGetValue(vendor, out var devices))
            _vendors.Add(
                vendor,
                devices = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase));
        if (devices.TryAdd(Normalize(deviceId), null))
            _missing++;
    }

    public bool TryGetDevice(
        string vendorId,
        string deviceId,
        out string? codename,
        out string? model)
    {
        codename = null;
        model = null;
        if (!_vendors.TryGetValue(Normalize(vendorId), out var devices)
            || !devices.TryGetValue(Normalize(deviceId), out var name)
            || name is null)
            return false;

        var text = name.Trim();
        var bracket = text.IndexOf('[');
        if (bracket > 0 && text.EndsWith(']'))
        {
            codename = text[..bracket].Trim();
            model = text[(bracket + 1)..^1].Trim();
        }
        else
        {
            model = text;
        }

        return !string.IsNullOrWhiteSpace(model);
    }

    public void Load()
    {
        if (_missing == 0) return;
        foreach (var path in CandidatePaths)
            try
            {
                if (!File.Exists(path)) continue;
                using var reader = File.OpenText(path);
                if (Parse(reader)) return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
    }

    internal bool Parse(TextReader reader)
    {
        Span<char> buffer = stackalloc char[4096];
        var vendors = _vendors.GetAlternateLookup<ReadOnlySpan<char>>();
        Dictionary<string, string?>? devices = null;
        var hasVendor = false;
        var hasEntries = false;
        int length;
        while ((length = reader.ReadBlock(buffer)) > 0)
        {
            var remaining = buffer[..length];
            while (!remaining.IsEmpty)
            {
                var end = remaining.IndexOfAny('\r', '\n');
                scoped ReadOnlySpan<char> line;
                if (end < 0)
                {
                    line = string.Concat(remaining, reader.ReadLine());
                    remaining = [];
                }
                else
                {
                    line = remaining[..end];
                    remaining = remaining[(end + 1)..];
                }

                if (line.IsEmpty || line[0] == '#') continue;
                if (line.StartsWith("C ", StringComparison.Ordinal)) return hasEntries;
                if (line[0] != '\t')
                {
                    var separator = line.IndexOfAny(' ', '\t');
                    hasVendor = separator > 0;
                    devices = null;
                    if (hasVendor) vendors.TryGetValue(line[..separator], out devices);
                    continue;
                }

                if (!hasVendor
                    || (devices is null && hasEntries)
                    || line.Length < 7
                    || line[1..6].IndexOfAny(' ', '\t') != 4)
                    continue;

                var name = line[6..].Trim();
                if (name.IsEmpty) continue;
                hasEntries = true;
                if (devices is null) continue;

                var lookup = devices.GetAlternateLookup<ReadOnlySpan<char>>();
                if (!lookup.TryGetValue(line[1..5], out var key, out var existing)
                    || existing is not null)
                    continue;
                devices[key] = name.ToString();
                if (--_missing == 0) return true;
            }
        }

        return hasEntries;
    }

    private static string Normalize(string id)
    {
        var value = id.Trim();
        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            value = value[2..];
        return value;
    }
}