using System;
using System.Collections.Generic;
using System.Linq;

namespace PCL.Core.Minecraft.ModParser.Metadata;

/// <summary>
/// Reads the <c>[[mods]]</c> and <c>[[dependencies.&lt;modId&gt;]]</c> of a Forge <c>META-INF/mods.toml</c> or NeoForge
/// <c>META-INF/neoforge.mods.toml</c>. A <c>mods.toml</c> that depends on <c>neoforge</c> is attributed to NeoForge.
/// </summary>
internal sealed class ModsTomlReader(string entryPath, ModLoader loader) : IJarMetadataReader
{
    private const string DependencyTablePrefix = "dependencies.";

    public string EntryPath => entryPath;

    public void Read(ReadOnlySpan<byte> content, IJarMetadataSink sink)
    {
        var mods = new List<ModBuilder>(1);
        var dependencies = new List<(string Owner, DependencyBuilder Dependency)>();
        ModBuilder? mod = null;
        DependencyBuilder? dependency = null;
        var inRoot = true;
        string? rootLogoFile = null;

        var scanner = new TomlScanner(content);
        while (scanner.Read())
        {
            if (scanner.Token == TomlToken.ArrayTable && scanner.Name.SequenceEqual("mods"u8))
            {
                (mod, dependency, inRoot) = (new ModBuilder(), null, false);
                mods.Add(mod);
            }
            else if (scanner.Token == TomlToken.ArrayTable && scanner.Name.StartsWith("dependencies."u8))
            {
                (mod, dependency, inRoot) = (null, new DependencyBuilder(), false);
                var owner = System.Text.Encoding.UTF8.GetString(scanner.Name[DependencyTablePrefix.Length..]).Trim('"', '\'');
                dependencies.Add((owner, dependency));
            }
            else if (scanner.Token != TomlToken.KeyValue)
            {
                (mod, dependency, inRoot) = (null, null, false);
            }
            else if (mod is not null)
            {
                mod.Read(ref scanner);
            }
            else if (dependency is not null)
            {
                dependency.Read(ref scanner);
            }
            else if (inRoot && scanner.Name.SequenceEqual("logoFile"u8))
            {
                rootLogoFile = scanner.GetString();
            }
        }

        var modLoader = dependencies.Exists(d => d.Dependency.ModId == "neoforge") ? ModLoader.NeoForge : loader;
        foreach (var builder in mods)
        {
            if (builder.Id is null)
            {
                continue;
            }

            // Dependencies belong to the mod named by their table; a lone mod also takes unmatched ones (unexpanded templates).
            var owned = dependencies
                .Where(d => d.Owner == builder.Id || (mods.Count == 1 && !mods.Exists(m => m.Id == d.Owner)))
                .Select(d => d.Dependency.Build())
                .OfType<ModDependency>()
                .ToArray();
            sink.AddMod(new ModInfo
            {
                Loader = modLoader,
                Id = builder.Id,
                Version = builder.Version,
                Name = builder.Name,
                Description = builder.Description?.Trim(),
                Authors = builder.Authors,
                Url = builder.Url,
                IconPath = TrimOrNull(builder.LogoFile) ?? TrimOrNull(rootLogoFile),
                Dependencies = owned,
            });
        }
    }

    private sealed class ModBuilder
    {
        public string? Id { get; private set; }

        public string? Version { get; private set; }

        public string? Name { get; private set; }

        public string? Description { get; private set; }

        public List<string> Authors { get; private set; } = [];

        public string? Url { get; private set; }

        public string? LogoFile { get; private set; }

        public void Read(ref TomlScanner scanner)
        {
            var key = scanner.Name;
            if (key.SequenceEqual("modId"u8))
            {
                Id = scanner.GetString();
            }
            else if (key.SequenceEqual("version"u8))
            {
                Version = scanner.GetString();
            }
            else if (key.SequenceEqual("displayName"u8))
            {
                Name = scanner.GetString();
            }
            else if (key.SequenceEqual("description"u8))
            {
                Description = scanner.GetString();
            }
            else if (key.SequenceEqual("authors"u8))
            {
                Authors = scanner.GetStrings();
            }
            else if (key.SequenceEqual("displayURL"u8))
            {
                Url = scanner.GetString();
            }
            else if (key.SequenceEqual("logoFile"u8))
            {
                LogoFile = scanner.GetString();
            }
        }
    }

    private static string? TrimOrNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private sealed class DependencyBuilder
    {
        private string? _type;
        private bool? _mandatory;
        private string? _versionRange;
        private string? _side;

        public string? ModId { get; private set; }

        public void Read(ref TomlScanner scanner)
        {
            var key = scanner.Name;
            if (key.SequenceEqual("modId"u8))
            {
                ModId = scanner.GetString();
            }
            else if (key.SequenceEqual("type"u8))
            {
                _type = scanner.GetString();
            }
            else if (key.SequenceEqual("mandatory"u8))
            {
                _mandatory = scanner.GetBoolean();
            }
            else if (key.SequenceEqual("versionRange"u8))
            {
                _versionRange = scanner.GetString();
            }
            else if (key.SequenceEqual("side"u8))
            {
                _side = scanner.GetString();
            }
        }

        /// <summary>NeoForge's <c>type</c> takes precedence over Forge's <c>mandatory</c>; both default to required.</summary>
        public ModDependency? Build() => ModId is null ? null : new ModDependency(
            ModId,
            _versionRange,
            _type?.ToUpperInvariant() switch
            {
                "OPTIONAL" => DependencyKind.Optional,
                "INCOMPATIBLE" => DependencyKind.Incompatible,
                "DISCOURAGED" => DependencyKind.Discouraged,
                "REQUIRED" => DependencyKind.Required,
                _ => _mandatory == false ? DependencyKind.Optional : DependencyKind.Required,
            },
            _side?.ToUpperInvariant() switch
            {
                "CLIENT" => DependencySide.Client,
                "SERVER" => DependencySide.Server,
                _ => DependencySide.Both,
            });
    }
}
