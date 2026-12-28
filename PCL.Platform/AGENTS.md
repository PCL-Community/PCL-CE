# PCL.Platform

本项目为 [PCL.Core 定义的平台接口](../PCL.Core/Platform/)提供各操作系统的具体实现。平台差异在服务内部处理，调用方通过统一接口访问系统功能。

## 平台服务的实现与注册

通用实现位于 [Shared](Shared/)，依赖 POSIX 的公共实现位于 [Posix](Posix/)。平台专用代码分别位于 [Windows](Windows/)、[Linux](Linux/) 和 [MacOS](MacOS/)。

[PlatformModuleFactory](PlatformModuleFactory.cs) 根据平台类型创建模块并指定平台能力。[AddPlatformServices](PlatformServiceRegistration.cs) 注册对应的服务实现。新增服务时，逐一核对三个平台的注册结果。对于不支持该功能的平台，参照已有的 `Unsupported*` 类型实现相应接口。

## 路径与外部命令

按平台规则选择目录或缩短路径时，使用 [IPlatformPathService](../PCL.Core/Platform/IPlatformPathService.cs)。调用外部程序时，优先复用 [ExternalCommandRunner](Shared/ExternalCommandRunner.cs)，将可执行文件路径与参数列表分别传入。

使用含空格或非 ASCII 字符的路径验证参数传递。分别检查程序不存在、进程以非零状态码退出和用户取消操作时的处理结果。

## 平台能力与验证范围

[PlatformCapabilities](../PCL.Core/Platform/PlatformCapabilities.cs) 描述平台支持的功能及默认值。调整能力声明时，须同时核对界面提供的选项和运行时行为。例如，修改 GPU 偏好或渲染器支持范围时，应检查设置页并运行[平台能力测试](../PCL.Test/Platform/PlatformCapabilitiesTest.cs)和[启动环境测试](../PCL.Test/Platform/LaunchEnvironmentTest.cs)。

[仓库检查](../tools/PCL.Checks/AGENTS.md)会创建服务容器并解析所需接口。新增必需服务时，更新[服务清单](../tools/PCL.Checks/Program.cs)。[平台行为测试](../PCL.Test/Platform/)验证依赖包分类、窗口坐标单位等实际行为。系统调用的实际效果仍需在相应操作系统上验证。报告结果时，应明确列出已验证的平台。
