namespace Kanban.Client;

/// <summary>
/// 连接尚未建立时抛出的异常。调用方应按类型识别"连接未就绪"瞬态，
/// 不要把 Message 直接展示给用户（界面用本地化提示）。
/// </summary>
public sealed class KanbanNotConnectedException : InvalidOperationException
{
    /// <summary>开发诊断消息（非界面文案，不随语言本地化）。</summary>
    public const string DefaultMessage =
        "SignalR connection is not established. Call ConnectAsync and wait for success first.";

    public KanbanNotConnectedException() : base(DefaultMessage)
    {
    }
}
