namespace MainAPP.Services;

/// <summary>
/// 助手流程中可以直接展示给用户的错误（Message 已按界面语言本地化）。
/// 其他异常只记日志，界面显示通用失败提示，避免中文异常消息穿透到非中文界面。
/// </summary>
public sealed class AssistantUserException : Exception
{
    public AssistantUserException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
