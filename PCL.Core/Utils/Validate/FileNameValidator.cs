using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentValidation;
using PCL.Core.App.Localization;
using PCL.Core.Utils.Exts;

namespace PCL.Core.Utils.Validate;

public class FileNameValidator : FileSystemValidator
{
    private bool? _isParentFolderExists;

    public FileNameValidator() : this(null)
    {
    }

    public FileNameValidator(
        string? parentFolder = null,
        bool ignoreCase = true,
        bool useMinecraftCharCheck = true,
        bool requireParentFolderExists = true)
    {
        ParentFolder = parentFolder;
        IgnoreCase = ignoreCase;
        UseMinecraftCharCheck = useMinecraftCharCheck;
        RequireParentFolderExists = requireParentFolderExists;

        RuleFor(x => x)
            .Custom((name, context) =>
            {
                foreach (var error in _GetNameErrors(name, UseMinecraftCharCheck))
                    context.AddFailure(error);
            })
            .Must(x =>
            {
                _isParentFolderExists = null;
                if (ParentFolder is null) return true;

                if (!Directory.Exists(ParentFolder))
                {
                    _isParentFolderExists = false;
                    return !RequireParentFolderExists;
                }

                var comparison = IgnoreCase
                    ? StringComparison.OrdinalIgnoreCase
                    : StringComparison.Ordinal;
                return Directory
                    .EnumerateFiles(ParentFolder)
                    .All(file => !Path.GetFileName(file.AsSpan()).Equals(x, comparison));
            })
            .WithMessage(_ => _isParentFolderExists is not null
                ? Lang.Text("Common.Validate.FileName.ParentFolderMissing", ParentFolder)
                : Lang.Text("Common.Validate.FileName.Duplicate"));
    }

    public bool UseMinecraftCharCheck { get; set; }
    public bool IgnoreCase { get; set; }
    public string? ParentFolder { get; set; }
    public bool RequireParentFolderExists { get; set; }

    public static string? GetFirstError(string name)
    {
        return _GetNameErrors(name, true).FirstOrDefault();
    }

    private static IEnumerable<string> _GetNameErrors(string name, bool useMinecraftCharCheck)
    {
        if (string.IsNullOrWhiteSpace(name))
            yield return Lang.Text("Common.Validate.Empty");
        if (name.StartsWith(' '))
            yield return Lang.Text("Common.Validate.FileName.StartsWithSpace");
        if (name.EndsWith(' '))
            yield return Lang.Text("Common.Validate.FileName.EndsWithSpace");
        if (name.EndsWith('.'))
            yield return Lang.Text("Common.Validate.FileName.EndsWithDot");
        if (CheckInvalidStrings(name, useMinecraftCharCheck ? ["!;"] : []) is { } invalid)
            yield return Lang.Text("Common.Validate.FileName.InvalidChar", invalid);
        if (CheckReservedWord(name, []) is { } reserved)
            yield return Lang.Text("Common.Validate.FileName.ReservedWord", reserved);
        if (name.IsMatch(RegexPatterns.Ntfs83FileName))
            yield return Lang.Text("Common.Validate.FileName.SpecialFormat");
    }
}