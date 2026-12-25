using System;

namespace PCL.Core.App.Configuration;

/// <summary>标记一个 partial 属性，以添加对应配置项并自动生成访问器。</summary>
/// <param name="key">配置键</param>
/// <param name="defaultValue">默认值</param>
/// <param name="source">配置来源</param>
/// <typeparam name="TValue">值类型</typeparam>
[AttributeUsage(AttributeTargets.Property)]
#pragma warning disable CS9113 // Parameter is unread.
public sealed class ConfigItemAttribute<TValue>(
    string key,
    TValue? defaultValue,
    ConfigSource source = default)
    : Attribute;
#pragma warning restore CS9113
/// <summary>标记一个 partial 属性，以添加对应配置项并自动生成访问器。 生成器通过公共无参构造函数创建默认值。</summary>
/// <param name="key">配置键</param>
/// <param name="source">配置来源</param>
/// <typeparam name="TValue">值类型</typeparam>
[AttributeUsage(AttributeTargets.Property)]
#pragma warning disable CS9113 // Parameter is unread.
public sealed class AnyConfigItemAttribute<TValue>(
    string key,
    ConfigSource source = default)
    : Attribute;
#pragma warning restore CS9113
/// <summary>标记一个 partial 类为配置组，以自动实现 <see cref="IConfigScope" /> 并生成对应的作用域检查方法。</summary>
/// <param name="name">组名，需符合 C# 标识符规范</param>
/// <param name="source">组级别的默认配置来源</param>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
#pragma warning disable CS9113 // Parameter is unread.
public sealed class ConfigGroupAttribute(string name, ConfigSource source = default) : Attribute;
#pragma warning restore CS9113

/// <summary>标记一个类型为 <see cref="ConfigEventRegistry" /> 的 public static 属性，以注册配置项事件。</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class RegisterConfigEventAttribute : Attribute;