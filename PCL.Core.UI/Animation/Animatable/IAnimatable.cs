namespace PCL.Core.UI.Animation.Animatable;

internal interface ITypedAnimatable<T> : IAnimatable
{
    new T GetValue();
    void SetValue(T value);
}

public interface IAnimatable
{
    public object? GetValue();
    public void SetValue(object value);
    public void SetValue<T>(T value);
}