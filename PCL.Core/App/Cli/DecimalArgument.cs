using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace PCL.Core.App.Cli;

public class DecimalArgument : CommandArgument<decimal>
{
    public override ArgumentValueKind ValueKind => ArgumentValueKind.Decimal;

    protected override decimal ParseValueText() => decimal.Parse(ValueText);

    public new decimal Value
    {
        get => base.Value;
        init => base.Value = value;
    }

    public override bool TryCastValue<T>([NotNullWhen(true)] out T value)
    {
        if (base.TryCastValue(out value)) return true;
        var type = typeof(T);
        T result = default!;
        try
        {
            if (type == typeof(int)) Unsafe.As<T, int>(ref result) = Convert.ToInt32(Value);
            else if (type == typeof(long)) Unsafe.As<T, long>(ref result) = Convert.ToInt64(Value);
            else if (type == typeof(double)) Unsafe.As<T, double>(ref result) = Convert.ToDouble(Value);
            else if (type == typeof(float)) Unsafe.As<T, float>(ref result) = Convert.ToSingle(Value);
            else if (type == typeof(short)) Unsafe.As<T, short>(ref result) = Convert.ToInt16(Value);
            else if (type == typeof(sbyte)) Unsafe.As<T, sbyte>(ref result) = Convert.ToSByte(Value);
            else if (type == typeof(ulong)) Unsafe.As<T, ulong>(ref result) = Convert.ToUInt64(Value);
            else if (type == typeof(uint)) Unsafe.As<T, uint>(ref result) = Convert.ToUInt32(Value);
            else if (type == typeof(ushort)) Unsafe.As<T, ushort>(ref result) = Convert.ToUInt16(Value);
            else if (type == typeof(byte)) Unsafe.As<T, byte>(ref result) = Convert.ToByte(Value);
            else if (type == typeof(nint)) Unsafe.As<T, nint>(ref result) = checked((nint)Convert.ToInt64(Value));
            else if (type == typeof(nuint)) Unsafe.As<T, nuint>(ref result) = checked((nuint)Convert.ToUInt64(Value));
            else return false;
            value = result!;
            return true;
        }
        catch (Exception ex) when (ex is OverflowException or InvalidCastException or FormatException)
        {
            return false;
        }
    }
}
