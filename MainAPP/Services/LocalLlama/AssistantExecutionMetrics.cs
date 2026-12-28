namespace MainAPP.Services;

/// <summary>一次问答（含本地确定性直答）的执行度量记录。</summary>
public sealed record AssistantExecutionRecord(
    string RequestId,
    string? Model,
    string Intent,
    string Complexity,
    string Route,
    bool BypassedModel,
    bool Cancelled,
    bool TimedOut,
    long ElapsedMs,
    int Rounds,
    int MaxRounds,
    int ModelCalls,
    int ToolCalls,
    int DuplicateToolCalls,
    int CacheHits,
    int PromptTokens,
    int CompletionTokens,
    string? Error)
{
    public int TotalTokens => PromptTokens + CompletionTokens;
}

public sealed record AssistantExecutionSummary(
    int Count,
    long TotalElapsedMs,
    double AverageElapsedMs,
    int ModelCalls,
    int ToolCalls,
    int PromptTokens,
    int CompletionTokens,
    int Cancelled,
    int TimedOut,
    int BypassedModel)
{
    public int TotalTokens => PromptTokens + CompletionTokens;
}

public sealed record AssistantHealthSummary(
    int TotalRequests,
    int SucceededRequests,
    int ErrorRequests,
    int CacheHits,
    double SuccessRate,
    double LocalBypassRate,
    double AverageElapsedMs,
    double AverageTokensPerRequest);

/// <summary>
/// 进程内的问答执行度量（P1-07）：记录每次请求耗时、模型调用次数、工具调用次数、
/// 重复调用/缓存命中与估算 Token 用量。内存环形缓冲，供审计与测试读取。
/// </summary>
public sealed class AssistantExecutionMetrics
{
    public const int DefaultCapacity = 200;

    private readonly object _gate = new();
    private readonly Queue<AssistantExecutionRecord> _records = new();
    private readonly int _capacity;

    public AssistantExecutionMetrics(int capacity = DefaultCapacity)
        => _capacity = Math.Max(1, capacity);

    public void Record(AssistantExecutionRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        lock (_gate)
        {
            _records.Enqueue(record);
            while (_records.Count > _capacity)
                _records.Dequeue();
        }
    }

    public IReadOnlyList<AssistantExecutionRecord> Recent(int count = 20)
    {
        if (count <= 0)
            return [];
        lock (_gate)
            return _records.Reverse().Take(count).ToList();
    }

    public AssistantExecutionRecord? Latest
    {
        get
        {
            lock (_gate)
                return _records.Count == 0 ? null : _records.Last();
        }
    }

    public AssistantExecutionSummary Summary()
    {
        lock (_gate)
        {
            var list = _records.ToList();
            return new AssistantExecutionSummary(
                list.Count,
                list.Sum(item => item.ElapsedMs),
                list.Count == 0 ? 0 : list.Average(item => (double)item.ElapsedMs),
                list.Sum(item => item.ModelCalls),
                list.Sum(item => item.ToolCalls),
                list.Sum(item => item.PromptTokens),
                list.Sum(item => item.CompletionTokens),
                list.Count(item => item.Cancelled),
                list.Count(item => item.TimedOut),
                list.Count(item => item.BypassedModel));
        }
    }

    public AssistantHealthSummary GetHealthSummary()
    {
        lock (_gate)
        {
            var list = _records.ToList();
            if (list.Count == 0)
                return new AssistantHealthSummary(0, 0, 0, 0, 1.0, 0.0, 0.0, 0.0);

            var errors = list.Count(item => !string.IsNullOrEmpty(item.Error) || item.TimedOut);
            var succeeded = list.Count - errors - list.Count(item => item.Cancelled);
            var cacheHits = list.Sum(item => item.CacheHits);
            var bypassed = list.Count(item => item.BypassedModel);
            var avgMs = list.Average(item => (double)item.ElapsedMs);
            var avgTokens = list.Average(item => (double)item.TotalTokens);
            return new AssistantHealthSummary(
                list.Count,
                Math.Max(0, succeeded),
                errors,
                cacheHits,
                (double)Math.Max(0, succeeded) / list.Count,
                (double)bypassed / list.Count,
                avgMs,
                avgTokens);
        }
    }

    public void Clear()
    {
        lock (_gate)
            _records.Clear();
    }
}
