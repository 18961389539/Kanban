using System.IO;
using System.Text.Json;
using Kanban.Collector.Core.Services;

namespace MainAPP.Services;

/// <summary>一条分析结果的人工反馈：分析正确 / 分析错误。</summary>
public sealed class AssistantFeedbackRecord
{
    public string Id { get; set; } = "";
    public string Question { get; set; } = "";
    public string AnswerFingerprint { get; set; } = "";
    public string Verdict { get; set; } = "";
    public string DeviceName { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class AssistantFeedbackData
{
    public List<AssistantFeedbackRecord> Records { get; set; } = [];
}

/// <summary>
/// 分析结果反馈存储（配置目录下 assistant_feedback.json）：
/// 记录用户对某条回答“标记分析正确 / 标记分析错误”的结果，按问题与回答指纹去重，
/// 再次修改标记时更新原记录而不重复追加。
/// </summary>
public sealed class AssistantFeedbackStore
{
    public const string FileName = "assistant_feedback.json";
    public const string VerdictCorrect = "correct";
    public const string VerdictWrong = "wrong";
    public const int MaxEntries = 500;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly string _path;
    private readonly object _gate = new();

    public AssistantFeedbackStore(AppSettings settings)
        : this(settings.GetFilePath(FileName))
    {
    }

    public AssistantFeedbackStore(string path)
    {
        _path = path;
    }

    public string FilePath => _path;

    public IReadOnlyList<AssistantFeedbackRecord> Snapshot()
    {
        lock (_gate)
        {
            return Load().Records.OrderByDescending(record => record.UpdatedAt).ToList();
        }
    }

    public AssistantFeedbackRecord Save(string? question, string? answer, bool correct, string? deviceName, DateTime now)
    {
        var q = (question ?? "").Trim();
        var fingerprint = AssistantAnswerFingerprint.Of(question, answer);
        var verdict = correct ? VerdictCorrect : VerdictWrong;
        lock (_gate)
        {
            var data = Load();
            var existing = data.Records.FirstOrDefault(record =>
                string.Equals(record.AnswerFingerprint, fingerprint, StringComparison.Ordinal)
                && string.Equals(record.Question, q, StringComparison.Ordinal));
            if (existing != null)
            {
                existing.Verdict = verdict;
                existing.UpdatedAt = now;
                if (!string.IsNullOrWhiteSpace(deviceName))
                    existing.DeviceName = deviceName.Trim();
                Save(data);
                return existing;
            }

            var record = new AssistantFeedbackRecord
            {
                Id = "FB-" + Guid.NewGuid().ToString("N")[..8],
                Question = q,
                AnswerFingerprint = fingerprint,
                Verdict = verdict,
                DeviceName = (deviceName ?? "").Trim(),
                CreatedAt = now,
                UpdatedAt = now,
            };
            data.Records.Add(record);
            if (data.Records.Count > MaxEntries)
                data.Records.RemoveRange(0, data.Records.Count - MaxEntries);
            Save(data);
            return record;
        }
    }

    private AssistantFeedbackData Load()
    {
        if (!File.Exists(_path))
            return new AssistantFeedbackData();
        try
        {
            var json = File.ReadAllText(_path);
            return JsonSerializer.Deserialize<AssistantFeedbackData>(json, JsonOptions) ?? new AssistantFeedbackData();
        }
        catch (IOException)
        {
            return new AssistantFeedbackData();
        }
        catch (UnauthorizedAccessException)
        {
            return new AssistantFeedbackData();
        }
        catch (JsonException)
        {
            return new AssistantFeedbackData();
        }
    }

    private void Save(AssistantFeedbackData data)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(data, JsonOptions));
        File.Move(temp, _path, overwrite: true);
    }
}
