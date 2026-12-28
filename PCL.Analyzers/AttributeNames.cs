namespace PCL.Diagnostics;

internal static class AttributeNames
{
    public const string AppNamespace = "PCL.Core.App";
    public const string IocNamespace = $"{AppNamespace}.IoC";
    private const string Configuration = $"{AppNamespace}.Configuration";
    private const string Platform = "PCL.Core.Platform";

    public const string AllowPlatformApi = $"{Platform}.AllowPlatformApiAttribute";
    public const string AllowPlatformKind = $"{Platform}.AllowPlatformKindAttribute";
    public const string AllowNativeImport = $"{Platform}.AllowNativeImportAttribute";

    public const string ConfigItem = $"{Configuration}.ConfigItemAttribute`1";
    public const string AnyConfigItem = $"{Configuration}.AnyConfigItemAttribute`1";
    public const string ConfigGroup = $"{Configuration}.ConfigGroupAttribute";
    public const string RegisterConfigEvent = $"{Configuration}.RegisterConfigEventAttribute";

    public const string DependencyCollector = $"{IocNamespace}.DependencyCollectorAttribute`1";

    public const string DependencyInjectionPoint =
        $"{IocNamespace}.DependencyInjectionPointAttribute";

    public const string LifecycleService = $"{IocNamespace}.LifecycleServiceAttribute";
    public const string LifecycleScope = $"{IocNamespace}.LifecycleScopeAttribute";
    public const string LifecycleStart = $"{IocNamespace}.LifecycleStartAttribute";
    public const string LifecycleStop = $"{IocNamespace}.LifecycleStopAttribute";

    public const string LifecycleCommandHandler =
        $"{IocNamespace}.LifecycleCommandHandlerAttribute";

    public const string LifecycleDependencyInjection =
        $"{IocNamespace}.LifecycleDependencyInjectionAttribute";

    public const string LocalizedProperty =
        $"{AppNamespace}.Localization.LocalizedPropertyAttribute";
}