using System;

namespace PCL.Core.Utils.Exts;

public static class ByteExtension
{
    extension(ReadOnlySpan<byte> bytes)
    {
        public string ToHexString() => Convert.ToHexString(bytes).ToLower();
    }
}
