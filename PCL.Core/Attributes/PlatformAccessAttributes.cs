using System;

namespace PCL.Core.Platform;

[AttributeUsage(
    AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Field,
    AllowMultiple = true,
    Inherited = false)]
internal sealed class AllowPlatformApiAttribute(
    Type declaringType,
    string method,
    string reason,
    params Type[] parameterTypes)
    : Attribute
{
    public Type DeclaringType { get; } = declaringType;
    public string Method { get; } = method;
    public string Reason { get; } = reason;
    public Type[] ParameterTypes { get; } = parameterTypes;
}

[AttributeUsage(AttributeTargets.Method | AttributeTargets.Property, Inherited = false)]
internal sealed class AllowPlatformKindAttribute(string reason) : Attribute
{
    public string Reason { get; } = reason;
}

[AttributeUsage(AttributeTargets.Method, Inherited = false)]
internal sealed class AllowNativeImportAttribute(string reason) : Attribute
{
    public string Reason { get; } = reason;
}