using System.Text.Json;
using System.Text.RegularExpressions;
using Kanban.Collector.Core.Models;

namespace MainAPP.Services;

public sealed record AssistantToolParam(string Name, string Description, bool Required);

public sealed record AssistantToolSpec(
    string Name,
    string Title,
    string Description,
    IReadOnlyList<AssistantToolParam> Parameters);

public sealed record AssistantToolCall(string Id, string Name, string ArgumentsJson);

public sealed record AssistantChatMessage(
    string Role,
    string? Content,
    IReadOnlyList<AssistantToolCall>? ToolCalls = null,
    string? ToolCallId = null,
    string? Name = null);

public readonly record struct AssistantChatDelta(string? Text, IReadOnlyList<AssistantToolCall>? ToolCalls);

public static class AssistantToolCatalog
{
    private static AssistantToolParam Period { get; } = new(
        "period",
        "问句里的时间，例如昨天、当前班次、近7天。",
        false);

    private static AssistantToolParam Device { get; } = new(
        "device",
        "设备名。这台表示当前选中的设备。",
        false);

    private static AssistantToolParam Database { get; } = new(
        "database",
        "数据库名：" + string.Join("、", AssistantSqlExecutor.Databases.Keys) + "。",
        true);

    private static AssistantToolParam Sql { get; } = new(
        "sql",
        "单条 SQL 语句。",
        true);

    private static AssistantToolParam LogDate { get; } = new(
        "date",
        "日志日期：今天、昨天、前天或 yyyy-MM-dd；留空看最近一份日志。",
        false);

    private static AssistantToolParam LogLevel { get; } = new(
        "level",
        "日志级别：信息、警告、错误、致命、调试；留空看全部。",
        false);

    private static AssistantToolParam Keyword { get; } = new(
        "keyword",
        "只保留包含这个词的行。",
        false);

    private static AssistantToolParam ExportName { get; } = new(
        "name",
        "导出文件名，可带 Exports/ 或 Reports/ 前缀；只写文件名，不能带路径。",
        true);

    private static AssistantToolParam ManualTopic { get; } = new(
        "topic",
        "手册章节标题或正文关键词；留空列出手册目录。",
        false);

    private static AssistantToolParam ChartType { get; } = new(
        "type",
        "图表类型：line 折线图、bar 柱状图、pie 饼图。",
        true);

    private static AssistantToolParam ChartTitle { get; } = new(
        "title",
        "图表标题，可留空。",
        false);

    private static AssistantToolParam ChartLabels { get; } = new(
        "labels",
        "JSON 字符串数组（或 JSON 数组），横轴类目或饼图分片名，如 [\"08:00\",\"09:00\"]，最多 60 项。",
        true);

    private static AssistantToolParam ChartSeries { get; } = new(
        "series",
        "JSON 数组，每项 {\"name\":\"序列名\",\"values\":[数值...]}，values 与 labels 等长，最多 6 个序列。数值必须来自本次查询结果，不得编造。",
        true);

    private static AssistantToolParam WebQuery { get; } = new(
        "query",
        "搜索关键词，尽量具体。",
        true);

    private static AssistantToolParam WebUrl { get; } = new(
        "url",
        "要打开的完整网页地址，以 http:// 或 https:// 开头。",
        true);

    public static IReadOnlyList<AssistantToolSpec> All { get; } =
    [
        Tool("render_chart", "图表", "把查到的数据画成图表显示在回答气泡里。用户要求画图、看趋势、对比或占比时调用；labels 和 values 必须取自本次查询工具的结果，按原顺序填。", ChartType, ChartTitle, ChartLabels, ChartSeries),
        Tool("query_output", "产量", "查询产量和合格率。", Period, Device),
        Tool("query_alarm_duration", "报警时长", "查询状态为报警的小时。", Period, Device),
        Tool("query_oee", "OEE", "按时间窗查询每台设备的 OEE：良品率、性能率、开动率、综合 OEE，以及合格和不良件数、运行和报警时长。", Period, Device),
        Tool("query_downtime", "停机", "按时间窗查询停机：停机时长（报警加待机）、运行、报警、待机、离线时长，以及最长的停机报警。", Period, Device),
        Tool("list_alarms", "报警记录", "列出报警的触发和恢复，以及当前还没恢复的报警。", Period, Device),
        Tool("list_status", "状态记录", "列出运行、报警、暂停、离线的状态切换。", Period, Device),
        Tool("list_defects", "缺陷", "查询这段时间的缺陷件数。", Period, Device),
        Tool("list_work_orders", "工单", "查询工单。", Device),
        Tool("list_snapshots", "产量快照", "列出产量快照。", Period, Device),
        Tool("list_runtime", "当前运行", "查询当前班次、配方、性能率、开动率和综合 OEE。", Device),
        Tool("list_barcodes", "条码", "查询条码记录。", Period),
        Tool("list_accounts", "账号", "查询账号。"),
        Tool("list_audit", "审计", "查询审计。", Period),
        Tool("list_addresses", "设备地址", "查询设备点位地址。"),
        Tool("list_device_config", "设备配置", "查询设备配置：机型、连接档案、目标产能、复位地址和各类点位数量，以及各连接档案的 PLC 品牌、地址、端口和超时。", Device),
        Tool("list_recipes", "配方", "查询配方库：配方名称、适用机型、各参数项的值、范围和单位；带设备名时只看适合这台设备机型的配方。", Device),
        Tool("list_config", "系统配置", "查询系统配置：采集参数、运行与显示设置、日报设置、班次、KPI 阈值、授权状态和 AI 模型配置（密钥只显示是否已配置）。"),
        Tool("read_log", "运行日志", "读取本机运行日志：按日期取一份日志（默认最近一份），可按级别和关键词筛选，从新到旧显示最近一段。只读。", LogDate, LogLevel, Keyword),
        Tool("list_exports", "导出文件", "列出本机数据目录下 Exports（历史查询导出）和 Reports（自动日报）里的文件名称、大小和修改时间。只读。"),
        Tool("read_export", "读取导出文件", "读取一个导出文件的内容：CSV、JSON、TXT、MD 等文本文件显示开头若干行，可用关键词筛选；PDF 等非文本文件只返回文件名、大小和修改时间。只读。", ExportName, Keyword),
        Tool("read_manual", "使用手册", "读取内置用户使用手册：留空列出手册目录；带 topic 按章节标题或正文关键词返回匹配的章节内容。所有角色可读。", ManualTopic),
        Tool("query_sql", "SQL 查询", "在指定 SQLite 数据库上执行一条只读 SELECT / WITH 查询，最多返回 200 行。需要先看表名和字段时，查该库的 sqlite_master（如 SELECT name, sql FROM sqlite_master WHERE type='table'）。", Database, Sql),
        Tool("execute_sql", "SQL 写入", "在指定 SQLite 数据库上执行一条写入语句，只支持 INSERT / UPDATE / DELETE / REPLACE；UPDATE 和 DELETE 必须带 WHERE，单次最多影响 500 行，超过会回滚。", Database, Sql),
        Tool("web_search", "联网搜索", "联网搜索公开资料，返回若干条结果的标题、链接和摘要。用户问到本机看板数据之外的信息（新闻、标准规范、技术资料、常识等）时调用；摘要只是线索，需要细节时再用 web_fetch 打开链接。", WebQuery),
        Tool("web_fetch", "网页读取", "打开一个公网网页并读取正文文本（只带前面一段）。用于读取用户给出的链接或 web_search 结果里的链接；只能访问公网 http/https 地址。", WebUrl),
    ];

    private static AssistantToolSpec Tool(string name, string title, string description, params AssistantToolParam[] parameters)
        => new(name, title, description, parameters);

    /// <summary>审计、手册和联网搜索所有角色都能读；账号、系统配置、运行日志和直连 SQL 只给管理员，点位地址、设备配置、配方和导出文件只给工程师及以上。其余查询所有角色都能用。</summary>
    public static UserRole? RequiredRole(string name) => name switch
    {
        "list_accounts" or "list_config" or "read_log" or "query_sql" or "execute_sql" => UserRole.Admin,
        "list_addresses" or "list_device_config" or "list_recipes" or "list_exports" or "read_export" => UserRole.Engineer,
        _ => null,
    };

    public static bool IsAllowed(string name, UserRole role)
    {
        var required = RequiredRole(name);
        return required == null || role.AtLeast(required.Value);
    }

    public static IReadOnlyList<AssistantToolSpec> ForRole(UserRole role)
        => All.Where(tool => IsAllowed(tool.Name, role)).ToList();
}

public static class AssistantToolQuestions
{
    public static string ForMetric(string tool, string? period, string? device, string userQuestion)
    {
        var metric = tool == "query_alarm_duration" ? "报警时长" : "产量";
        var when = string.IsNullOrWhiteSpace(period) ? "" : period.Trim();
        var who = string.IsNullOrWhiteSpace(device) ? "" : device.Trim();
        if (who is "全厂" or "整个厂")
            who = "";
        if (when.Length == 0 && who.Length == 0)
            return string.IsNullOrWhiteSpace(userQuestion) ? "今天的" + metric : userQuestion.Trim();
        if (when.Contains("产量", StringComparison.Ordinal)
            || when.Contains("合格率", StringComparison.Ordinal)
            || when.Contains("报警时长", StringComparison.Ordinal))
            return who.Length == 0 ? when : who + when;
        var head = who.Length == 0 ? when : who + when;
        return head + "的" + metric;
    }
}

public static class AssistantToolXml
{
    private static readonly Regex FunctionPattern = new(
        "<function\\s+name=\"([^\"]+)\">(.*?)</function>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex ParamPattern = new(
        "<param\\s+name=\"([^\"]+)\">(.*?)</param>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static IReadOnlyList<AssistantToolCall> ReadCalls(string? text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains("<function", StringComparison.Ordinal))
            return [];
        var calls = new List<AssistantToolCall>();
        var index = 0;
        foreach (Match function in FunctionPattern.Matches(text))
        {
            var arguments = new Dictionary<string, string>();
            foreach (Match param in ParamPattern.Matches(function.Groups[2].Value))
            {
                var value = param.Groups[2].Value.Trim();
                const string start = "<![CDATA[";
                if (value.StartsWith(start, StringComparison.Ordinal) && value.EndsWith("]]>", StringComparison.Ordinal))
                    value = value[start.Length..^3];
                arguments[param.Groups[1].Value.Trim()] = value;
            }

            calls.Add(new AssistantToolCall(
                "call_" + index,
                function.Groups[1].Value.Trim(),
                JsonSerializer.Serialize(arguments)));
            index++;
        }

        return calls;
    }
}

public interface IAssistantToolBroker
{
    IReadOnlyList<AssistantToolSpec> Tools { get; }

    string Execute(
        string name,
        string argumentsJson,
        DateTime now,
        string? selectedDeviceName,
        string userQuestion,
        CancellationToken cancellationToken);
}

public sealed class AssistantToolBroker : IAssistantToolBroker
{
    /// <summary>单次工具结果的字符上限。再长就截断，避免一轮查询把上下文撑满。</summary>
    public const int MaxResultChars = 1500;

    /// <summary>联网工具（搜索摘要 / 网页正文）的字符上限，比本机查询结果放宽一些。</summary>
    public const int MaxWebResultChars = 4200;

    private readonly IAssistantQueryEngine _engine;
    private readonly IAssistantFactSheet _facts;
    private readonly IAuthorizationService _authorization;
    private readonly IAssistantSqlExecutor? _sql;
    private readonly IAssistantFileReader? _files;
    private readonly IAssistantWebTools? _web;

    public AssistantToolBroker(
        IAssistantQueryEngine engine,
        IAssistantFactSheet facts,
        IAuthorizationService authorization,
        IAssistantSqlExecutor? sql = null,
        IAssistantFileReader? files = null,
        IAssistantWebTools? web = null)
    {
        _engine = engine;
        _facts = facts;
        _authorization = authorization;
        _sql = sql;
        _files = files;
        _web = web;
    }

    public IReadOnlyList<AssistantToolSpec> Tools => AssistantToolCatalog.ForRole(CurrentRole);

    public string Execute(
        string name,
        string argumentsJson,
        DateTime now,
        string? selectedDeviceName,
        string userQuestion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!AssistantToolCatalog.IsAllowed(name, CurrentRole))
            return "没有权限查询这项。";
        try
        {
            var (period, device) = ReadArgs(argumentsJson);
            var text = name switch
            {
                "query_output" or "query_alarm_duration" => Metric(name, period, device, userQuestion, now, selectedDeviceName, cancellationToken),
                "query_sql" or "execute_sql" => ExecuteSql(name, argumentsJson, cancellationToken),
                "read_log" or "list_exports" or "read_export" or "read_manual" => ReadFile(name, argumentsJson),
                "web_search" or "web_fetch" => ExecuteWeb(name, argumentsJson, cancellationToken),
                "render_chart" => AssistantChartFactory.Describe(argumentsJson),
                _ => _facts.ReadSection(name, now, selectedDeviceName, period, device),
            };
            return Limit(text, name is "web_search" or "web_fetch" ? MaxWebResultChars : MaxResultChars);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return "这次没有查到。";
        }
    }

    private UserRole CurrentRole
        => _authorization.IsInRole(UserRole.Admin) ? UserRole.Admin
        : _authorization.IsInRole(UserRole.Engineer) ? UserRole.Engineer
        : UserRole.Operator;

    private string Metric(
        string name,
        string period,
        string device,
        string userQuestion,
        DateTime now,
        string? selectedDeviceName,
        CancellationToken cancellationToken)
    {
        var question = AssistantToolQuestions.ForMetric(name, period, device, userQuestion);
        var text = _engine.Answer(now, question, selectedDeviceName, cancellationToken);
        return text;
    }

    private string ExecuteSql(string name, string argumentsJson, CancellationToken cancellationToken)
    {
        if (_sql == null)
            return "SQL 工具没有配置。";
        var (database, sql) = ReadSqlArgs(argumentsJson);
        return _sql.Execute(name, database, sql, cancellationToken);
    }

    private string ExecuteWeb(string name, string argumentsJson, CancellationToken cancellationToken)
    {
        if (_web == null)
            return "联网工具没有配置。";
        var task = name == "web_search"
            ? _web.SearchAsync(Arg(argumentsJson, "query"), cancellationToken)
            : _web.FetchAsync(Arg(argumentsJson, "url"), cancellationToken);
        return task.GetAwaiter().GetResult();
    }

    private string ReadFile(string name, string argumentsJson)
    {
        if (_files == null)
            return "文件读取工具没有配置。";
        return name switch
        {
            "read_log" => _files.ReadLog(Arg(argumentsJson, "date"), Arg(argumentsJson, "level"), Arg(argumentsJson, "keyword")),
            "list_exports" => _files.ListExports(),
            "read_export" => _files.ReadExport(Arg(argumentsJson, "name"), Arg(argumentsJson, "keyword")),
            _ => _files.ReadManual(Arg(argumentsJson, "topic")),
        };
    }

    private static string Arg(string? json, string name)
    {
        if (string.IsNullOrWhiteSpace(json))
            return "";
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return "";
            return Text(document.RootElement, name);
        }
        catch (JsonException)
        {
            return "";
        }
    }

    private static (string Database, string Sql) ReadSqlArgs(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return ("", "");
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return ("", "");
            return (Text(document.RootElement, "database"), Text(document.RootElement, "sql"));
        }
        catch (JsonException)
        {
            return ("", "");
        }
    }

    private static (string Period, string Device) ReadArgs(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return ("", "");
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return ("", "");
            return (Text(document.RootElement, "period"), Text(document.RootElement, "device"));
        }
        catch (JsonException)
        {
            return ("", "");
        }
    }

    private static string Text(JsonElement root, string name)
        => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    internal static string Limit(string? text, int maxChars = MaxResultChars)
    {
        var lines = (text ?? "").Split('\n').Select(AssistantPrompt.CleanFact).OfType<string>().ToList();
        var joined = string.Join("\n", lines);
        if (joined.Length == 0)
            return "这次没有查到。";
        if (joined.Length <= maxChars)
            return joined;
        return joined[..maxChars] + "\n（后面还有，这次只带了前面一段。）";
    }
}
