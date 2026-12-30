using PCL.Core.UI.Animation.Animatable;
using PCL.Core.UI.Animation.ValueProcessor;

namespace PCL.Core.UI.Animation.Core;

public readonly struct FromToAnimationFrame<T>(
    IAnimatable target,
    T value,
    T startValue,
    bool isRelative = false) : IAnimationFrame
{
    public IAnimatable Target { get; init; } = target;
    public T Value { get; init; } = value;
    public T StartValue { get; init; } = startValue;
    public bool IsRelative { get; init; } = isRelative;

    public void Apply()
    {
        if (Target is ITypedAnimatable<T> typed)
        {
            var start = IsRelative ? typed.GetValue() : StartValue;
            typed.SetValue(ValueProcessorManager.Add(start, Value));
            return;
        }

        var current = IsRelative ? Target.GetValue() : null;
        switch (current)
        {
            case null:
                Target.SetValue(ValueProcessorManager.Add(StartValue, Value)!);
                break;
            case T value:
                Target.SetValue(ValueProcessorManager.Add(value, Value)!);
                break;
            default:
                Target.SetValue(ValueProcessorManager.Add(current, Value!));
                break;
        }
    }

    public Action GetAction()
    {
        return Apply;
    }
}