using System.Diagnostics;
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
    Progress,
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
    /// <summary>单次问答工具调用轮次的绝对上限；实际预算按 <see cref="AssistantToolBudget"/> 分配。</summary>
    public const int MaxToolRounds = 50;

    /// <summary>事实校验失败后的最大重新生成次数，避免反复重试拖慢响应。</summary>
    private const int MaxValidationRetries = 1;

    /// <summary>单次问答中 query_sql / execute_sql 的累计上限，超过后只回提示、不再执行。</summary>
    public const int MaxSqlCallsPerQuestion = 12;

    /// <summary>SQL 次数用尽时回给模型的结果：必须作为 tool 消息返回，否则协议不完整。</summary>
    private static string SqlLimitReached(int limit)
        => string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.AssistantQ_SqlLimitReached, limit);

    private readonly ILocalLlamaChatClient _chat;
    private readonly IAssistantToolBroker? _tools;
    private readonly AssistantMemoryService? _memory;
    private readonly Func<DateTime> _clock;
    private readonly AssistantModelRouter _router;
    private readonly AssistantQueryCache? _cache;
    private readonly AssistantExecutionMetrics? _metrics;
    private readonly TimeSpan? _requestTimeout;
    private readonly List<AssistantChatMessage> _transcript = [];
    private int _maxInputTokens = AssistantPrompt.MaxInputTokens;

    public AssistantConversation(
        ILocalLlamaChatClient chat,
        IAssistantToolBroker? tools,
        AssistantMemoryService? memory = null,
        Func<DateTime>? clock = null,
        AssistantModelRouter? router = null,
        AssistantQueryCache? cache = null,
        AssistantExecutionMetrics? metrics = null,
        TimeSpan? requestTimeout = null)
    {
        _chat = chat;
        _tools = tools;
        _memory = memory;
        _clock = clock ?? (() => DateTime.Now);
        _router = router ?? new AssistantModelRouter();
        _cache = cache;
        _metrics = metrics;
        _requestTimeout = requestTimeout;
    }

    public async Task<AssistantAskAudit> AskAsync(
        LlmEndpoint endpoint,
        string question,
        string? contextLine,
        string? selectedDeviceName,
        Action<AssistantStreamEvent> emit,
        ICollection<string> toolNames,
        CancellationToken cancellationToken,
        ICollection<AssistantToolRecord>? toolRecords = null,
        ICollection<AssistantEvidence>? evidenceOut = null)
    {
        var stopwatch = Stopwatch.StartNew();
        var requestId = Guid.NewGuid().ToString("N");
        var now = _clock();
        var route = _router.Plan(question, endpoint, selectedDeviceName, _requestTimeout);
        var routedEndpoint = string.IsNullOrWhiteSpace(endpoint.ReasoningEffort) || string.IsNullOrWhiteSpace(route.ReasoningEffort)
            ? endpoint
            : endpoint with { ReasoningEffort = route.ReasoningEffort };
        var maxInputTokens = route.TokenBudget.MaxInputTokens;
        _maxInputTokens = maxInputTokens;
        // 工具目录有 60+ 个，全量 schema 接近 19K token，超过本地 16K 的输入预算，
        // 会把工具结果截断成兜底文案；按意图裁剪出够用的子集，既修掉截断也省 token。
        var selection = AssistantToolSelector.Select(_tools?.Tools ?? [], question, route.Intent, maxInputTokens);
        var specs = selection.Included;
        var overhead = AssistantPrompt.EstimateTokens(AssistantPrompt.FullSystem) + selection.SchemaTokens;
        var calledTools = new List<string>();
        var budget = Math.Min(route.MaxToolRounds, AssistantToolBudget.For(question));
        var rounds = 0;
        var sqlCalls = 0;
        var regenerations = 0;
        var toolCalls = 0;
        var duplicateCalls = 0;
        var modelCalls = 0;
        var promptTokens = 0;
        var completionTokens = 0;
        var toolStatuses = new List<string>();
        var retryMessages = new List<AssistantChatMessage>();
        var validation = "pass";
        var reply = new StringBuilder();
        var evidence = new AssistantEvidenceStore();
        var actionResults = new List<string>();
        var watchEvidence = new List<string>();
        var cacheHitsBefore = _cache?.Hits ?? 0;
        var cancelled = false;
        var timedOut = false;
        string? errorType = null;
        var scope = _tools as IAssistantEvidenceScope;
        scope?.Begin(evidence);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (route.TotalTimeout > TimeSpan.Zero)
            timeoutCts.CancelAfter(route.TotalTimeout);
        var token = timeoutCts.Token;
        try
        {
            // 三层持久化记忆（短期/用户/设备）只作为线索注入；关注任务会按任务重新查询最新数据。
            var memoryContext = _memory?.BuildContext(now, selectedDeviceName, question) ?? "";
            memoryContext = await AppendFreshWatchAsync(memoryContext, now, question, selectedDeviceName, token, watchEvidence)
                .ConfigureAwait(true);
            var current = new List<AssistantChatMessage>
            {
                AssistantPrompt.UserMessage(question, contextLine, memoryContext),
            };
            var executedCalls = new HashSet<string>(StringComparer.Ordinal);
            var toolsHalted = false;
        // 外层循环：工具轮次结束后做事实校验；校验失败时要求模型重生成一次（此时不再提供工具）。
        while (true)
        {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            budget = Math.Max(budget, Math.Min(route.MaxToolRounds, AssistantToolBudget.For(question, calledTools)));
            var allowTools = _tools != null && rounds < budget && regenerations == 0 && !toolsHalted;
            AssistantPrompt.ShrinkTools(current, overhead, maxInputTokens);
            var prompt = WithSystem(AssistantPrompt.Fit([.._transcript, ..current], overhead, maxInputTokens));
            emit(new AssistantStreamEvent(AssistantStreamKind.Answering));
            modelCalls++;
            promptTokens += AssistantPrompt.Estimate(prompt) + AssistantPrompt.EstimateTools(specs);
            IReadOnlyList<AssistantToolCall>? calls = null;
            var appended = 0;
            await foreach (var delta in _chat.StreamRoundAsync(routedEndpoint, prompt, specs, allowTools, token)
                .ConfigureAwait(true))
            {
                if (delta.ToolCalls is { Count: > 0 })
                {
                    calls = delta.ToolCalls;
                    foreach (var call in calls)
                    {
                        completionTokens += AssistantPrompt.EstimateTokens(call.Id)
                            + AssistantPrompt.EstimateTokens(call.Name)
                            + AssistantPrompt.EstimateTokens(call.ArgumentsJson);
                    }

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
                    completionTokens += AssistantPrompt.EstimateTokens(delta.Text);
                    emit(new AssistantStreamEvent(AssistantStreamKind.Text, delta.Text));
                    reply.Append(delta.Text);
                    appended += delta.Text.Length;
                }
            }

            if (calls is { Count: > 0 } && _tools != null && allowTools)
            {
            rounds++;
            emit(new AssistantStreamEvent(AssistantStreamKind.Querying, string.Join(",", calls.Select(call => call.Name))));
            current.Add(new AssistantChatMessage("assistant", "", calls));
            foreach (var call in calls)
            {
                var signature = call.Name + "\u001F" + AssistantQueryCache.NormalizeArguments(call.ArgumentsJson)
                    + "\u001F" + (selectedDeviceName ?? "");
                if (!executedCalls.Add(signature))
                {
                    // 相同参数重复调用：不再执行工具，明确告知模型并停止后续工具调用，防止原地打转。
                    duplicateCalls++;
                    toolsHalted = true;
                    var duplicate = AssistantRoutingVocabulary.DuplicateToolCall(call.Name);
                    toolStatuses.Add("duplicate");
                    current.Add(new AssistantChatMessage("tool", duplicate, ToolCallId: call.Id, Name: call.Name));
                    continue;
                }

                toolNames.Add(call.Name);
                calledTools.Add(call.Name);
                toolCalls++;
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
                    result = await _tools.ExecuteAsync(
                        call.Name, call.ArgumentsJson, now, selectedDeviceName, question, token)
                        .ConfigureAwait(true);
                    result = AssistantMemoryService.FormatToolResult(call.Name, result, now);
                }

                var status = ClassifyToolResult(result);
                toolStatuses.Add(status);
                if (status != "duplicate")
                {
                    var toolTitle = AssistantToolCatalog.DisplayTitle(call.Name);
                    toolRecords?.Add(new AssistantToolRecord(call.Name, toolTitle, call.ArgumentsJson, result, status));
                    emit(new AssistantStreamEvent(AssistantStreamKind.Progress, call.Name));
                }
                current.Add(new AssistantChatMessage("tool", result, ToolCallId: call.Id, Name: call.Name));
                if (AssistantActionPolicy.IsBusinessTool(call.Name))
                    actionResults.Add(result);
                if (string.Equals(call.Name, AssistantChartFactory.ToolName, StringComparison.Ordinal)
                    && AssistantChartFactory.TryBuild(call.ArgumentsJson, out var chart, out _))
                    emit(new AssistantStreamEvent(AssistantStreamKind.Chart, Chart: chart));
            }
            continue;
            }
        break; // 模型已给出回答，跳出工具轮次进入事实校验
        }

        var text = reply.ToString();
        if (text.Length == 0)
            throw new AssistantUserException(Strings.Assistant_Error_NoReply);
        if (evidence.IsEmpty)
        {
            // 没有结构化证据：只以工具结果为事实来源，用户问题与页面上下文不作为证据。
            var check = AssistantAnswerCheck.CheckFacts(text, AllToolTexts(current, _transcript, watchEvidence), question, contextLine);
            if (!check.IsValid)
            {
                validation = string.Join("；", check.Violations);
                if (TryCorrect(text, check.Violations, emit, reply, current, retryMessages, ref regenerations))
                    continue;
                emit(new AssistantStreamEvent(AssistantStreamKind.Notice, Strings.Assistant_Ungrounded));
            }
        }
        else
        {
            // 有结构化证据：逐条绑定校验；关键指标错误时先让模型重新生成一次，
            // 仍不通过则阻止发布错误回答，改用由证据生成的可靠文本。
            var verdict = AssistantAnswerValidator.Validate(text, evidence, now, allowedLiterals: actionResults);
            if (verdict.IsValid)
            {
                // 校验通过：把命中的证据来源与「查看原始数据」入口附到回答上，关键指标可追溯。
                var withSource = AssistantEvidenceFormatter.AppendVerifiedFooter(text, verdict, evidence);
                if (!string.Equals(withSource, text, StringComparison.Ordinal))
                {
                    Rewind(emit, reply);
                    emit(new AssistantStreamEvent(AssistantStreamKind.Text, withSource));
                    reply.Append(withSource);
                    text = reply.ToString();
                }
            }
            else
            {
                var reasons = string.Join("；", verdict.Violations.Select(violation => violation.Detail).Distinct(StringComparer.Ordinal));
                validation = reasons;
                if (TryCorrect(text, [reasons], emit, reply, current, retryMessages, ref regenerations))
                    continue;
                Rewind(emit, reply);
                var verified = AssistantEvidenceFormatter.FormatVerifiedAnswer(verdict, evidence);
                emit(new AssistantStreamEvent(AssistantStreamKind.Text, verified));
                reply.Append(verified);
                emit(new AssistantStreamEvent(AssistantStreamKind.Notice, Strings.Assistant_Ungrounded + " " + reasons));
                text = reply.ToString();
            }
        }

        current.RemoveAll(retryMessages.Contains);
        current.Add(new AssistantChatMessage("assistant", text));
        _memory?.NoteActivity(question, selectedDeviceName, toolNames.ToList(), now);
        // 写入多轮上下文时不保留这次的记忆块，避免过期记忆在后续提问里被当成本轮线索。
        current[0] = AssistantPrompt.UserMessage(question, contextLine);
        _transcript.AddRange(current);
        Replace(AssistantPrompt.Fit(_transcript, overhead, maxInputTokens));
        break;
        }
        if (evidenceOut is not null)
        {
            foreach (var item in evidence.All)
                evidenceOut.Add(item);
        }
        stopwatch.Stop();
        return new AssistantAskAudit(
            requestId,
            endpoint.ModelName,
            rounds,
            budget,
            toolCalls,
            toolStatuses,
            regenerations,
            validation,
            stopwatch.ElapsedMilliseconds,
            ModelCalls: modelCalls,
            DuplicateToolCalls: duplicateCalls,
            CacheHits: (int)Math.Max(0, (_cache?.Hits ?? cacheHitsBefore) - cacheHitsBefore),
            PromptTokens: promptTokens,
            CompletionTokens: completionTokens,
            TimedOut: false,
            BypassedModel: false,
            Route: route.RouteName,
            Intent: route.Intent.Name,
            Complexity: route.Complexity.Level.ToString());
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && timeoutCts.IsCancellationRequested)
        {
            timedOut = true;
            errorType = nameof(TimeoutException);
            throw new TimeoutException(AssistantRoutingVocabulary.RequestTimeout(
                (int)Math.Ceiling(route.TotalTimeout.TotalSeconds)));
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
            throw;
        }
        catch (Exception ex)
        {
            errorType = ex.GetType().Name;
            throw;
        }
        finally
        {
            scope?.End();
            stopwatch.Stop();
            _metrics?.Record(new AssistantExecutionRecord(
                requestId,
                endpoint.ModelName,
                route.Intent.Name,
                route.Complexity.Level.ToString(),
                route.RouteName,
                BypassedModel: false,
                Cancelled: cancelled,
                TimedOut: timedOut,
                ElapsedMs: stopwatch.ElapsedMilliseconds,
                Rounds: rounds,
                MaxRounds: budget,
                ModelCalls: modelCalls,
                ToolCalls: toolCalls,
                DuplicateToolCalls: duplicateCalls,
                CacheHits: (int)Math.Max(0, (_cache?.Hits ?? cacheHitsBefore) - cacheHitsBefore),
                PromptTokens: promptTokens,
                CompletionTokens: completionTokens,
                Error: errorType));
        }
    }

    /// <summary>撤回已流式显示的回答并要求模型严格依据工具结果重新生成，最多一次。</summary>
    private static bool TryCorrect(
        string text,
        IEnumerable<string> reasons,
        Action<AssistantStreamEvent> emit,
        StringBuilder reply,
        List<AssistantChatMessage> current,
        List<AssistantChatMessage> retryMessages,
        ref int regenerations)
    {
        if (regenerations >= MaxValidationRetries)
            return false;
        regenerations++;
        Rewind(emit, reply);
        var rejected = new AssistantChatMessage("assistant", text);
        var correction = new AssistantChatMessage(
            "user",
            "上一次回答与工具查询结果不一致：" + string.Join("；", reasons).Trim() +
            "。请只依据上面工具返回的数据重新回答，不要使用未出现的数字、指标、设备、时间或单位，也不要编造派生指标。");
        retryMessages.Add(rejected);
        retryMessages.Add(correction);
        current.Add(rejected);
        current.Add(correction);
        return true;
    }

    private static void Rewind(Action<AssistantStreamEvent> emit, StringBuilder reply)
    {
        if (reply.Length > 0)
        {
            emit(new AssistantStreamEvent(AssistantStreamKind.Rewind, Chars: reply.Length));
            reply.Clear();
        }
    }

    private static bool IsSqlLimitResult(string result)
    {
        var template = Strings.AssistantQ_SqlLimitReached;
        var markerEnd = template.IndexOf('{');
        var marker = markerEnd > 0 ? template[..markerEnd] : template;
        return result.StartsWith(marker, StringComparison.Ordinal);
    }

    private static string ClassifyToolResult(string result)
    {
        if (result.Contains("没有权限", StringComparison.Ordinal) || result.Contains("禁止", StringComparison.Ordinal))
            return "denied";
        if (IsSqlLimitResult(result))
            return "limit";
        if (result.Contains("超时", StringComparison.Ordinal))
            return "timeout";
        if (result.Contains("查询失败", StringComparison.Ordinal) || result.Contains("联网查询失败", StringComparison.Ordinal)
            || result.Contains("没有配置", StringComparison.Ordinal))
            return "failed";
        if (result.Contains("没有查到", StringComparison.Ordinal) || result.Contains("没有这个", StringComparison.Ordinal)
            || result.Contains("无法识别时间条件", StringComparison.Ordinal))
            return "empty";
        return "ok";
    }

    /// <summary>
    /// 对与当前问题相关的关注任务重新查询最新数据，并把带查询时间/有效期的结果附到记忆块后面。
    /// 重新查询走同一个工具入口，保证实时状态不是旧值、历史数据带查询时间与有效期。
    /// </summary>
    private async Task<string> AppendFreshWatchAsync(
        string memoryContext,
        DateTime now,
        string question,
        string? selectedDeviceName,
        CancellationToken cancellationToken,
        ICollection<string> watchEvidence)
    {
        if (_memory == null || _tools == null)
            return memoryContext;
        var tasks = _memory.MatchWatchTasks(now, question, selectedDeviceName);
        if (tasks.Count == 0)
            return memoryContext;
        var builder = new StringBuilder(memoryContext);
        foreach (var task in tasks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var validUntil = now.Add(AssistantMemoryService.ValidityFor(task.QueryTool));
            string result;
            try
            {
                result = await _tools.ExecuteAsync(
                    task.QueryTool,
                    task.QueryArgumentsJson,
                    now,
                    selectedDeviceName,
                    question,
                    cancellationToken).ConfigureAwait(true);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                result = "";
            }

            if (builder.Length > 0)
                builder.AppendLine();
            builder.AppendLine(AssistantMemoryVocabulary.WatchResultHeader(now, validUntil));
            builder.AppendLine(AssistantMemoryVocabulary.WatchResultTaskLine(task.Id, task.Device, task.Topic, task.CreatedAt, task.UpdatedAt));
            builder.AppendLine(AssistantMemoryVocabulary.WatchResultTimeLine(now, validUntil));
            if (string.IsNullOrWhiteSpace(result))
            {
                builder.AppendLine(AssistantMemoryVocabulary.WatchQueryFailedLine);
            }
            else
            {
                builder.AppendLine(AssistantMemoryVocabulary.WatchResultLead);
                builder.AppendLine(result.Trim());
                watchEvidence.Add(result.Trim());
            }

            _memory.MarkWatchRefreshed(task, now);
        }

        return builder.ToString().TrimEnd();
    }

    private static bool IsSqlTool(string name)
        => string.Equals(name, "query_sql", StringComparison.Ordinal)
           || string.Equals(name, "execute_sql", StringComparison.Ordinal);

    /// <summary>清空对话页时一并清掉多轮上下文，避免下一问仍带上旧历史。</summary>
    public void Clear() => _transcript.Clear();

    public IReadOnlyList<AssistantChatMessage> ExportTranscript() => _transcript.ToList();

    public void RestoreTranscript(IReadOnlyList<AssistantChatMessage>? messages)
    {
        _transcript.Clear();
        if (messages is { Count: > 0 })
            _transcript.AddRange(messages);
    }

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

    /// <summary>只收集工具返回的文本作为证据，不把用户问题与页面上下文当成事实来源。</summary>
    private static List<string> AllToolTexts(
        IReadOnlyList<AssistantChatMessage> current,
        IReadOnlyList<AssistantChatMessage> transcript,
        IEnumerable<string> watchEvidence)
    {
        var texts = new List<string>(watchEvidence);
        foreach (var message in transcript.Concat(current))
        {
            if (message.Role == "tool" && !string.IsNullOrWhiteSpace(message.Content))
                texts.Add(message.Content);
        }

        return texts;
    }
}
