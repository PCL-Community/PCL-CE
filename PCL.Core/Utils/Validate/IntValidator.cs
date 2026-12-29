using System;
using FluentValidation;
using PCL.Core.App.Localization;

namespace PCL.Core.Utils.Validate;

public class IntValidator : AbstractValidator<string>
{
    private static readonly (Func<string, int, int, bool> Accepts, Func<int, int, string> Error)[]
        _Checks =
        [
            (static (text, _, _) => text.Length < 9,
                static (_, _) => Lang.Text("Common.Validate.Int.Unreasonable")),
            (static (text, _, _) => int.TryParse(text, out _),
                static (_, _) => Lang.Text("Common.Validate.Int.Invalid")),
            (static (text, max, _) => int.TryParse(text, out var value) && value <= max,
                static (max, _) => Lang.Text("Common.Validate.Int.Max", max)),
            (static (text, _, min) => int.TryParse(text, out var value) && value >= min,
                static (_, min) => Lang.Text("Common.Validate.Int.Min", min))
        ];

    public IntValidator() : this(int.MaxValue)
    {
    }

    public IntValidator(int max = int.MaxValue, int min = int.MinValue)
    {
        Max = max;
        Min = min;

        var rule = RuleFor(text => text);
        foreach (var (accepts, error) in _Checks)
            rule.Must(text => accepts(text, Max, Min)).WithMessage(_ => error(Max, Min));
    }

    public int Max { get; set; }
    public int Min { get; set; }

    public static string? GetFirstError(string text, int max, int min)
    {
        foreach (var (accepts, error) in _Checks)
            if (!accepts(text, max, min))
                return error(max, min);
        return null;
    }
}