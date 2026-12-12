using System;
using System.Runtime.Serialization;

namespace KaiWu.Toolkit.Exceptions
{
/// <summary>
/// 业务场景异常：在 <see cref="KwException"/> 之上叠加"业务场景"维度（<see cref="BusinessScenario"/> 枚举）——
/// 同一个错误性质可能发生在设备、网络、第三方等不同业务场景，按场景分流处理/上报时使用。
/// <para>
/// 典型用法：<c>throw new KwBusinessException("PLC 读取失败", BusinessScenario.DeviceCommunication, "读取 DB1.DBW0");</c>
/// 捕获侧按 <see cref="Scenario"/> 分流（<c>when (biz.Scenario == BusinessScenario.DeviceCommunication)</c>）。</para>
/// <para>支持二进制序列化（完整还原场景与场景说明）。</para>
/// </summary>
[Serializable]
public class KwBusinessException : KwException
{
    private const string ScenarioFieldName = "Kw.Scenario";
    private const string ScenarioDetailFieldName = "Kw.ScenarioDetail";

    /// <summary>业务场景。</summary>
    public BusinessScenario Scenario { get; }

    /// <summary>场景补充说明（可空，如 "读取 DB1.DBW0"、"配方切换到 A 线体"；配合 <see cref="BusinessScenario.Other"/> 标注自定义场景）。</summary>
    public string? ScenarioDetail { get; }

    /// <summary>构造业务场景异常。</summary>
    /// <param name="message">异常消息。</param>
    /// <param name="scenario">业务场景。</param>
    /// <param name="scenarioDetail">场景补充说明（可空）。</param>
    /// <param name="errorCode">业务错误码（可空）。</param>
    /// <param name="innerException">内部异常（可空）。</param>
    public KwBusinessException(string message, BusinessScenario scenario, string? scenarioDetail = null,
        string? errorCode = null, Exception? innerException = null)
        : base(message, errorCode, innerException)
    {
        Scenario = scenario;
        ScenarioDetail = scenarioDetail;
    }

    /// <summary>用消息、业务场景与内部异常构造。</summary>
    public KwBusinessException(string message, BusinessScenario scenario, Exception? innerException)
        : this(message, scenario, null, null, innerException)
    {
    }

    /// <summary>二进制反序列化构造。</summary>
    protected KwBusinessException(SerializationInfo info, StreamingContext context) : base(info, context)
    {
        Scenario = (BusinessScenario)info.GetInt32(ScenarioFieldName);
        ScenarioDetail = info.GetString(ScenarioDetailFieldName);
    }

    /// <summary>二进制序列化。</summary>
    public override void GetObjectData(SerializationInfo info, StreamingContext context)
    {
        base.GetObjectData(info, context);
        info.AddValue(ScenarioFieldName, (int)Scenario);
        info.AddValue(ScenarioDetailFieldName, ScenarioDetail);
    }
}
}
