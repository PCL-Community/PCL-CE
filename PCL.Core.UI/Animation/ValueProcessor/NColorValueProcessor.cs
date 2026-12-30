namespace PCL.Core.UI.Animation.ValueProcessor;

public class NColorValueProcessor : IValueProcessor<NColor>
{
    public NColor Filter(NColor value)
    {
        if (value.A < 0) value.A = 0;
        if (value.ScR < 0) value.ScR = 0;
        if (value.ScG < 0) value.ScG = 0;
        if (value.ScB < 0) value.ScB = 0;

        return value;
    }

    public NColor Add(NColor value1, NColor value2)
    {
        return value1 + value2;
    }

    public NColor Subtract(NColor value1, NColor value2)
    {
        return value1 - value2;
    }

    public NColor Scale(NColor value, double factor)
    {
        return value * (float)factor;
    }

    public NColor DefaultValue()
    {
        return new NColor();
    }

    public bool Equal(NColor value1, NColor value2)
    {
        return value1 == value2;
    }
}