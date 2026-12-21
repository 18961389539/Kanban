using System.IO;
using System.Text;
using System.Text.Json;
using Kanban.Collector.Core.Services;
using Kanban.Contracts.Dtos;

namespace MainAPP.Services;

/// <summary>
/// 检验规格模板本地存储（quality_spec_templates.json，位于配置目录）：
/// 供检验单对话框加载/保存/删除常用检验项规格，避免每次手工录入规格限。
/// 名称唯一（忽略大小写）；写入 UTF-8 BOM 便于人工查看。
/// </summary>
public sealed class QualitySpecTemplateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly AppSettings _settings;
    private readonly object _lock = new();

    public QualitySpecTemplateStore(AppSettings settings)
    {
        _settings = settings;
    }

    /// <summary>模板文件完整路径。</summary>
    public string FilePath => Path.IsPathRooted(_settings.ConfigDirectory)
        ? Path.Combine(_settings.ConfigDirectory, "quality_spec_templates.json")
        : _settings.GetFilePath("quality_spec_templates.json");

    public IReadOnlyList<QualitySpecTemplateDto> GetAll()
    {
        lock (_lock)
        {
            return Load();
        }
    }

    /// <summary>按名称新增或覆盖模板；名称为空或无有效检验项时返回 false。</summary>
    public bool Upsert(QualitySpecTemplateDto template)
    {
        if (template is null || string.IsNullOrWhiteSpace(template.Name))
            return false;
        var items = (template.Items ?? [])
            .Where(item => !string.IsNullOrWhiteSpace(item.ItemName))
            .Select(item => item with { Measurements = [], Result = default, Id = 0 })
            .ToList();
        if (items.Count == 0)
            return false;

        var normalized = template with { Name = template.Name.Trim(), Items = items };
        lock (_lock)
        {
            var list = Load().ToList();
            var index = list.FindIndex(x => string.Equals(x.Name, normalized.Name, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
                list[index] = normalized;
            else
                list.Add(normalized);
            Save(list);
        }
        return true;
    }

    /// <summary>按名称删除模板；不存在返回 false。</summary>
    public bool Delete(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;
        lock (_lock)
        {
            var list = Load().ToList();
            var removed = list.RemoveAll(x => string.Equals(x.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (removed == 0)
                return false;
            Save(list);
            return true;
        }
    }

    private List<QualitySpecTemplateDto> Load()
    {
        try
        {
            if (!File.Exists(FilePath))
                return [];
            var json = File.ReadAllText(FilePath);
            return JsonSerializer.Deserialize<List<QualitySpecTemplateDto>>(json, JsonOptions) ?? [];
        }
        catch
        {
            // 模板文件损坏/不可读时视为空列表，不阻塞检验单录入。
            return [];
        }
    }

    private void Save(List<QualitySpecTemplateDto> templates)
    {
        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(templates, JsonOptions), new UTF8Encoding(true));
    }
}
