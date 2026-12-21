using System.Text;
using MainAPP.Resources;
using OxyPlot;

namespace MainAPP.Services;

public enum AssistantStreamKind
{
    Answering,
    Querying,
    Text,
    Chart,
    Rewind,
    Notice,
}

public readonly record struct AssistantStreamEvent(
    AssistantStreamKind Kind,
    string? Text = null,
    int Chars = 0,
    PlotModel? Chart = null);

/// <summary>
/// 一次问答里的多轮工具调用，以及跨问题保留的对话。
/// 历史里留下工具结果和当时的页面上下文，下一问还能接着用。
/// </summary>
public sealed class AssistantConversation
{
    /// <summary>单次问答允许的工具调用轮次。复杂查询（多表对比、跨月统计、联网检索）需要多轮取数。</summary>
    public const int MaxToolRounds = 50;

    /// <summary>单次问答中 query_sql / execute_sql 的累计上限，超过后只回提示、不再执行。</summary>
    public const int MaxSqlCallsPerQuestion = 12;

    /// <summary>SQL 次数用尽时回给模型的结果：必须作为 tool 消息返回，否则协议不完整。</summary>
    private static string SqlLimitReached(int limit)
        => $"本次问答的 SQL 查询次数已达上限（{limit} 次）。请基于上面已经查到的数据回答，或改用产量、OEE、停机等专用工具；不要再调用 query_sql 或 execute_sql。";

    private readonly ILocalLlamaChatClient _chat;
    private readonly IAssistantToolBroker? _tools;
    private readonly List<AssistantChatMessage> _transcript = [];
    private int _maxInputTokens = AssistantPrompt.MaxInputTokens;

    public AssistantConversation(ILocalLlamaChatClient chat, IAssistantToolBroker? tools)
    {
        _chat = chat;
        _tools = tools;
    }

    public async Task AskAsync(
        LlmEndpoint endpoint,
        string question,
        string? contextLine,
        string? selectedDeviceName,
        Action<AssistantStreamEvent> emit,
        ICollection<string> toolNames,
        CancellationToken cancellationToken)
    {
        var current = new List<AssistantChatMessage> { AssistantPrompt.UserMessage(question, contextLine) };
        var specs = _tools?.Tools ?? [];
        var overhead = AssistantPrompt.EstimateTokens(AssistantPrompt.FullSystem) + AssistantPrompt.EstimateTools(specs);
        var maxInputTokens = AssistantPrompt.InputBudget(endpoint);
        _maxInputTokens = maxInputTokens;
        var rounds = 0;
        var sqlCalls = 0;
        var reply = new StringBuilder();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var allowTools = _tools != null && rounds < MaxToolRounds;
            AssistantPrompt.ShrinkTools(current, overhead, maxInputTokens);
            var prompt = WithSystem(AssistantPrompt.Fit([.._transcript, ..current], overhead, maxInputTokens));
            emit(new AssistantStreamEvent(AssistantStreamKind.Answering));
            IReadOnlyList<AssistantToolCall>? calls = null;
            var appended = 0;
            await foreach (var delta in _chat.StreamRoundAsync(endpoint, prompt, specs, allowTools, cancellationToken)
                .ConfigureAwait(true))
            {
                if (delta.ToolCalls is { Count: > 0 })
                {
                    calls = delta.ToolCalls;
                    if (appended > 0)
                    {
                        emit(new AssistantStreamEvent(AssistantStreamKind.Rewind, Chars: appended));
                        if (reply.Length >= appended)
                            reply.Length -= appended;
                        appended = 0;
                    }
                }
                else if (!string.IsNullOrEmpty(delta.Text))
                {
                    emit(new AssistantStreamEvent(AssistantStreamKind.Text, delta.Text));
                    reply.Append(delta.Text);
                    appended += delta.Text.Length;
                }
            }

            if (calls is not { Count: > 0 } || _tools == null || !allowTools)
                break;
            rounds++;
            emit(new AssistantStreamEvent(AssistantStreamKind.Querying, string.Join(",", calls.Select(call => call.Name))));
            current.Add(new AssistantChatMessage("assistant", "", calls));
            foreach (var call in calls)
            {
                toolNames.Add(call.Name);
                var isSql = IsSqlTool(call.Name);
                string result;
                if (isSql && sqlCalls >= MaxSqlCallsPerQuestion)
                {
                    // 已达上限：仍回一条 tool 消息保持协议完整，但不再碰数据库，
                    // 并明确告诉模型用已有数据收尾，避免它继续逐表试探把轮次耗光。
                    result = SqlLimitReached(MaxSqlCallsPerQuestion);
                }
                else
                {
                    if (isSql)
                        sqlCalls++;
                    result = await Task.Run(
                        () => _tools.Execute(call.Name, call.ArgumentsJson, DateTime.Now, selectedDeviceName, question, cancellationToken),
                        cancellationToken).ConfigureAwait(true);
                }
                current.Add(new AssistantChatMessage("tool", result, ToolCallId: call.Id, Name: call.Name));
                if (string.Equals(call.Name, AssistantChartFactory.ToolName, StringComparison.Ordinal)
                    && AssistantChartFactory.TryBuild(call.ArgumentsJson, out var chart, out _))
                    emit(new AssistantStreamEvent(AssistantStreamKind.Chart, Chart: chart));
            }
        }

        var text = reply.ToString();
        if (text.Length == 0)
            throw new InvalidOperationException("模型没有返回文字");
        if (AssistantAnswerCheck.HasNumberOutside(text, AllowedFacts(question, contextLine, current)))
            emit(new AssistantStreamEvent(AssistantStreamKind.Notice, Strings.Assistant_Ungrounded));
        current.Add(new AssistantChatMessage("assistant", text));
        _transcript.AddRange(current);
        Replace(AssistantPrompt.Fit(_transcript, overhead, maxInputTokens));
    }

    private static bool IsSqlTool(string name)
        => string.Equals(name, "query_sql", StringComparison.Ordinal)
           || string.Equals(name, "execute_sql", StringComparison.Ordinal);

    /// <summary>清空对话页时一并清掉多轮上下文，避免下一问仍带上旧历史。</summary>
    public void Clear() => _transcript.Clear();

    /// <summary>这一问没有正常结束时，把已经显示出来的问题和回答记进下一问的历史。</summary>
    public void Remember(string question, string? contextLine, string? answer)
    {
        _transcript.Add(AssistantPrompt.UserMessage(question, contextLine));
        if (!string.IsNullOrWhiteSpace(answer))
            _transcript.Add(new AssistantChatMessage("assistant", answer.Trim()));
        Replace(AssistantPrompt.Fit(_transcript, 0, _maxInputTokens));
    }

    private void Replace(List<AssistantChatMessage> messages)
    {
        _transcript.Clear();
        _transcript.AddRange(messages);
    }

    private static List<AssistantChatMessage> WithSystem(IReadOnlyList<AssistantChatMessage> messages)
    {
        var prompt = new List<AssistantChatMessage> { new("system", AssistantPrompt.FullSystem) };
        prompt.AddRange(messages);
        return prompt;
    }

    private static IEnumerable<string> AllowedFacts(
        string question,
        string? contextLine,
        IReadOnlyList<AssistantChatMessage> current)
    {
        yield return question;
        if (!string.IsNullOrWhiteSpace(contextLine))
            yield return contextLine;
        foreach (var message in current)
        {
            if (message.Role == "tool" && !string.IsNullOrEmpty(message.Content))
                yield return message.Content;
        }
    }
}
