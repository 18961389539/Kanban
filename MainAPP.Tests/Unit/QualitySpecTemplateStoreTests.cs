using System.IO;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using Kanban.Contracts.Dtos;
using Kanban.Contracts.Enums;
using MainAPP.Services;
using Xunit;

namespace MainAPP.Tests.Unit;

/// <summary>检验规格模板本地 JSON 存储（唯一名、覆盖、删除、清洗测量值、损坏容错）。</summary>
[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public sealed class QualitySpecTemplateStoreTests : IDisposable
{
    private readonly string _tempDir;

    public QualitySpecTemplateStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "KanbanSpecTpl_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tempDir, true);
        }
        catch
        {
            // 清理失败不影响结论
        }
    }

    private QualitySpecTemplateStore CreateStore()
        => new(new AppSettings { ConfigDirectory = _tempDir });

    private static QualitySpecTemplateDto Template(string name, string itemName = "外径") => new()
    {
        Name = name,
        Items =
        [
            new QualityInspectionItemDto
            {
                Id = 7,
                ItemName = itemName,
                Unit = "mm",
                Nominal = 10.0,
                LowerLimit = 9.8,
                UpperLimit = 10.2,
                Measurements = [10.0, 10.1],
                Result = QualityInspectionResult.Pass,
            },
        ],
    };

    [Fact]
    public void GetAll_WhenFileMissing_ReturnsEmpty()
        => Assert.Empty(CreateStore().GetAll());

    [Fact]
    public void Upsert_TrimsName_StripsMeasurementsAndPersistsAcrossInstances()
    {
        var store = CreateStore();
        Assert.True(store.Upsert(Template("  外径模板  ")));

        Assert.True(File.Exists(store.FilePath));
        Assert.Equal([0xEF, 0xBB, 0xBF], File.ReadAllBytes(store.FilePath)[..3]);

        var loaded = Assert.Single(CreateStore().GetAll());
        Assert.Equal("外径模板", loaded.Name);
        var item = Assert.Single(loaded.Items);
        Assert.Equal("外径", item.ItemName);
        Assert.Empty(item.Measurements);
        Assert.Equal(0, item.Id);
        Assert.Equal(default, item.Result);
    }

    [Fact]
    public void Upsert_SameNameIgnoringCase_OverwritesExisting()
    {
        var store = CreateStore();
        Assert.True(store.Upsert(Template("Outer", "外径")));
        Assert.True(store.Upsert(Template("outer", "长度")));

        var loaded = Assert.Single(store.GetAll());
        Assert.Equal("outer", loaded.Name);
        Assert.Equal("长度", Assert.Single(loaded.Items).ItemName);
    }

    [Fact]
    public void Upsert_InvalidNameOrNoValidItems_ReturnsFalse()
    {
        var store = CreateStore();
        Assert.False(store.Upsert(Template("   ")));
        Assert.False(store.Upsert(Template("空项", "  ")));
        Assert.False(store.Upsert(new QualitySpecTemplateDto { Name = "x", Items = [] }));
        Assert.Empty(store.GetAll());
    }

    [Fact]
    public void Delete_ByNameCaseInsensitive_RemovesAndReportsMissing()
    {
        var store = CreateStore();
        Assert.True(store.Upsert(Template("Outer")));
        Assert.True(store.Upsert(Template("Length", "长度")));

        Assert.True(store.Delete("outer"));
        Assert.Equal("Length", Assert.Single(store.GetAll()).Name);
        Assert.False(store.Delete("outer"));
        Assert.False(store.Delete(" "));
    }

    [Fact]
    public void GetAll_CorruptFile_ReturnsEmpty()
    {
        var store = CreateStore();
        File.WriteAllText(store.FilePath, "{ not valid json");
        Assert.Empty(store.GetAll());
    }
}
