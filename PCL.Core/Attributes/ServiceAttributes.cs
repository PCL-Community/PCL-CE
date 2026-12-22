using System;
using PCL.Core.App.IoC;

namespace PCL.Core.App.Essentials;

/// <summary>
/// 标记一个方法或属性，使其成为 RPC 函数/属性。<br /> 方法签名需兼容 <see cref="RpcFunction" /> 委托，属性仅支持
/// <see langword="string" /> 类型。
/// </summary>
/// <param name="name">该 RPC 函数/属性的名称</param>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Method)]
[DependencyCollector<RpcFunction>("rpc-function", AttributeTargets.Method)]
[DependencyCollector<string>("rpc-property", AttributeTargets.Property)]
#pragma warning disable CS9113 // Parameter is unread.
public sealed class RegisterRpc(string name) : Attribute;
#pragma warning restore CS9113

/// <summary>标记一个方法，使其能够被提权进程调用，方法签名需符合 <see cref="PromoteOperationFunction" />。</summary>
/// <param name="name">提权操作名</param>
[DependencyCollector<PromoteOperationFunction>("promote", AttributeTargets.Method)]
[AttributeUsage(AttributeTargets.Method)]
#pragma warning disable CS9113 // Parameter is unread.
public sealed class PromoteOperationAttribute(string name) : Attribute;
#pragma warning restore CS9113