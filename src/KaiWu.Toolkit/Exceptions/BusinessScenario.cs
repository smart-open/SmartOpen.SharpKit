namespace KaiWu.Toolkit.Exceptions
{
/// <summary>业务场景分类（<see cref="KwBusinessException.Scenario"/> 取值）：
/// 同一个错误性质（如通信超时）可能发生在设备、网络、第三方等不同业务场景，按场景分流处理/上报时使用。</summary>
public enum BusinessScenario
{
    /// <summary>未指定（默认值）。</summary>
    Unspecified = 0,

    /// <summary>设备通信（PLC/串口/Modbus/TCP 等设备读写）。</summary>
    DeviceCommunication,

    /// <summary>网络请求（HTTP/Socket 服务调用、接口对接）。</summary>
    Network,

    /// <summary>文件读写（INI/CSV/Excel/日志落盘等本地文件）。</summary>
    FileIO,

    /// <summary>配置管理（配置加载/保存/校验）。</summary>
    Config,

    /// <summary>数据解析（报文解码、JSON/协议解析）。</summary>
    DataParse,

    /// <summary>配方管理（配方的下发、保存、切换）。</summary>
    Recipe,

    /// <summary>数据库存取（本地库/远端库读写）。</summary>
    Database,

    /// <summary>登录鉴权与权限（登录、Token、权限校验）。</summary>
    Auth,

    /// <summary>第三方服务/接口调用（厂商 SDK、外部系统）。</summary>
    ThirdParty,

    /// <summary>定时任务/后台作业（调度、周期任务）。</summary>
    BackgroundJob,

    /// <summary>其他业务场景（配合 <see cref="KwBusinessException.ScenarioDetail"/> 文字说明）。</summary>
    Other
}
}
