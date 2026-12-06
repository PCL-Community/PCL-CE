using System;
using System.IO;
using FluentValidation;
using FluentValidation.Results;
using PCL.Core.App.Localization;
using PCL.Core.Utils.Exts;

namespace PCL.Core.Utils.Validate;

public class FolderNameValidator(
    string? parentFolder = null,
    bool useMinecraftCharCheck = true,
    bool ignoreCase = true,
    bool ignoreSameNameInParentFolder = false)
    : FileSystemValidator
{
    public FolderNameValidator() : this(null)
    {
    }

    public bool UseMinecraftCharCheck { get; set; } = useMinecraftCharCheck;
    public bool IgnoreCase { get; set; } = ignoreCase;
    public bool IgnoreSameNameInParentFolder { get; set; } = ignoreSameNameInParentFolder;
    public string? ParentFolder { get; set; } = parentFolder;

    private void _BuildRules()
    {
        RuleFor(x => x)
            .Must(x => !string.IsNullOrWhiteSpace(x))
            .WithMessage(_ => Lang.Text("Common.Validate.Empty"))
            .Must(x => !x.StartsWith(' '))
            .WithMessage(_ => Lang.Text("Common.Validate.FolderName.StartsWithSpace"))
            .Must(x => !x.EndsWith(' '))
            .WithMessage(_ => Lang.Text("Common.Validate.FolderName.EndsWithSpace"))
            .Must(x => !x.EndsWith('.'))
            .WithMessage(_ => Lang.Text("Common.Validate.FolderName.EndsWithDot"))
            .Custom((fileName, context) =>
            {
                var invalidChar = CheckInvalidStrings(
                    fileName,
                    UseMinecraftCharCheck ? ["!;"] : []);
                if (invalidChar is not null)
                    context.AddFailure(
                        Lang.Text("Common.Validate.FolderName.InvalidChar", invalidChar));
            })
            .Custom((fileName, context) =>
            {
                var reservedWord = CheckReservedWord(fileName, []);
                if (reservedWord is not null)
                    context.AddFailure(
                        Lang.Text("Common.Validate.FolderName.ReservedWord", reservedWord));
            })
            .Must(x => !x.IsMatch(RegexPatterns.Ntfs83FileName))
            .WithMessage(_ => Lang.Text("Common.Validate.FolderName.SpecialFormat"))
            .Must(x =>
            {
                if (ParentFolder is null) return true;
                if (!Directory.Exists(ParentFolder)) return true;
                if (IgnoreSameNameInParentFolder) return true;

                var comparison = IgnoreCase
                    ? StringComparison.OrdinalIgnoreCase
                    : StringComparison.Ordinal;
                foreach (var folder in new DirectoryInfo(ParentFolder).EnumerateDirectories())
                    if (string.Equals(folder.Name, x, comparison))
                        return false;
                return true;
            })
            .WithMessage(_ => Lang.Text("Common.Validate.FolderName.Duplicate"));
    }

    protected override bool PreValidate(ValidationContext<string> context, ValidationResult result)
    {
        _BuildRules();
        return base.PreValidate(context, result);
    }
}