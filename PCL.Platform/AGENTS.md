# PCL.Platform

- 先在 [PCL.Core/Platform](../PCL.Core/Platform/) 查契约。复用 [Shared](Shared/) 和 [Posix](Posix/)
  中的公共实现，系统差异留在 [Windows](Windows/)、[Linux](Linux/) 或 [MacOS](MacOS/)。本项目依赖核心契约并实现系统行为，UI
  逻辑留在上层。
- [PlatformModuleFactory](PlatformModuleFactory.cs)
  组装平台类型和能力。[PlatformServiceRegistration](PlatformServiceRegistration.cs) 的 `AddPlatformServices`
  注册具体服务。新增服务时逐一检查三种平台的解析结果，对不支持的能力参照现有 `Unsupported*` 实现处理。
- GPU 偏好的可用性、默认值和支持的渲染器由 [PlatformCapabilities](../PCL.Core/Platform/PlatformCapabilities.cs)
  描述，具体行为由服务实现。调整这些能力时同步检查设置页、实际启动行为与 [PlatformCapabilitiesTest](../PCL.Test/Platform/PlatformCapabilitiesTest.cs)。
- 业务层通过接口调用系统能力。路径处理使用 `IPlatformPathService`
  ，执行外部命令优先复用 [ExternalCommandRunner](Shared/ExternalCommandRunner.cs)。检查空格、非 ASCII 路径和命令不可用的情况。
- 改注册时参考 [PlatformServiceRegistrationTest](../PCL.Test/Platform/PlatformServiceRegistrationTest.cs)
  。容器解析成功只能验证服务装配，交付时说明实际验证过的操作系统。
