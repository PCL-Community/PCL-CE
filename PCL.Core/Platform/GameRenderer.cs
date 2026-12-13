namespace PCL.Core.Platform;

/// <summary>游戏渲染器。数值与配置中的渲染器值一致。</summary>
public enum GameRenderer
{
    Default = 0,
    Llvmpipe = 1,
    D3D12 = 2,
    Zink = 3
}

/// <summary>平台接入渲染器的方式。</summary>
public enum RendererBackend
{
    None,
    MesaLoaderWindows,
    MesaEnvironment
}