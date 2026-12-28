using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using MainAPP.Resources;
using MainAPP.Services;
using Xunit;

namespace MainAPP.Tests.Unit;

[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public sealed class KnowledgeTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 11, 0, 0);

    private const string TxtAlarmTable = """
        第1章 气压系统报警
        E-1023 气压低报警：检查气源压力是否低于 0.45 MPa，检查过滤减压阀和供气管路。
        E-1024 夹具伸出超时：检查夹具电磁阀和到位传感器。
        第2章 机器人报警
        E-2010 机器人等待超时：检查上游工件是否到位以及安全回路。
        """;

    private const string MdRobotManual = """
        # ABB 机器人操作手册
        ## 3 气源系统
        气源压力应保持在 0.5 MPa 到 0.7 MPa 之间，气压低报警触发后先检查气源压力与过滤减压阀。
        ## 4 夹具系统
        夹具伸出超时通常由电磁阀卡滞或到位传感器故障引起。
        """;

    private const string DocxMechanical = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
          <w:body>
            <w:p><w:pPr><w:pStyle w:val="Heading1"/></w:pPr><w:r><w:t>机械使用手册</w:t></w:r></w:p>
            <w:p><w:r><w:t>本手册适用于 ABB 机器人工作站的机械结构与维护。</w:t></w:r></w:p>
            <w:p><w:pPr><w:pStyle w:val="Heading1"/></w:pPr><w:r><w:t>第2章 夹具维护</w:t></w:r></w:p>
            <w:p><w:r><w:t>夹具夹爪每月检查一次润滑，导轨缺油会导致夹具动作迟缓。</w:t></w:r></w:p>
            <w:p><w:pPr><w:pStyle w:val="Heading2"/></w:pPr><w:r><w:t>2.1 润滑周期</w:t></w:r></w:p>
            <w:p><w:r><w:t>导轨每 500 小时加注润滑脂，加注后手动往复三次。</w:t></w:r></w:p>
            <w:tbl>
              <w:tr>
                <w:tc><w:p><w:r><w:t>部件</w:t></w:r></w:p></w:tc>
                <w:tc><w:p><w:r><w:t>周期</w:t></w:r></w:p></w:tc>
              </w:tr>
              <w:tr>
                <w:tc><w:p><w:r><w:t>夹爪</w:t></w:r></w:p></w:tc>
                <w:tc><w:p><w:r><w:t>每月</w:t></w:r></w:p></w:tc>
              </w:tr>
            </w:tbl>
          </w:body>
        </w:document>
        """;

    // ──────────── 验收：支持 PDF / DOCX / XLSX / TXT / MD，出处含文件名称与页码或章节 ────────────

    [Fact]
    public void Import_SupportsPdfDocxXlsxTxtMd_AndCitesPageOrSection()
    {
        using var fixture = new Fixture();

        var pdfPath = fixture.WriteBytes("ABB电气原理图.pdf", BuildPdf(
            ["ABB Robot Station Electrical Schematic V2.1", "Main circuit breaker QF1 and safety relay K1"],
            ["Air pressure switch SP1 wiring: check air supply pressure sensor"]));
        var docxPath = fixture.WriteBytes("机械使用手册.docx", BuildDocx(DocxMechanical));
        var xlsxPath = fixture.WriteBytes("日点检表.xlsx", BuildXlsx());
        var txtPath = fixture.WriteFile("PLC报警代码表.txt", TxtAlarmTable);
        var mdPath = fixture.WriteFile("ABB机器人操作手册.md", MdRobotManual);

        var pdf = fixture.Service.Import(new KnowledgeImportRequest(pdfPath, "customer-a", "ABB 电气原理图", KnowledgeDocType.ElectricalSchematic, "ABB机器人工作站", "IRB 6700", "V2.1"), Now);
        var docx = fixture.Service.Import(new KnowledgeImportRequest(docxPath, "customer-a", "机械使用手册", KnowledgeDocType.MechanicalManual, "ABB机器人工作站", "IRB 6700", "V2.0"), Now);
        var xlsx = fixture.Service.Import(new KnowledgeImportRequest(xlsxPath, "customer-a", "日点检表", KnowledgeDocType.InspectionChecklist, "冲压机1", "JH21-160", "V1.0"), Now);
        var txt = fixture.Service.Import(new KnowledgeImportRequest(txtPath, "customer-a", "PLC 报警代码表", KnowledgeDocType.PlcAlarmTable, "ABB机器人工作站", "IRB 6700", "V2.1"), Now);
        var md = fixture.Service.Import(new KnowledgeImportRequest(mdPath, "customer-a", "ABB 机器人操作手册", KnowledgeDocType.RobotManual, "ABB机器人工作站", "IRB 6700", "V2.2"), Now);

        Assert.True(pdf.Success, pdf.Message);
        Assert.True(docx.Success, docx.Message);
        Assert.True(xlsx.Success, xlsx.Message);
        Assert.True(txt.Success, txt.Message);
        Assert.True(md.Success, md.Message);
        Assert.Equal(KnowledgeFormat.Pdf, pdf.Document!.Format);
        Assert.Equal(KnowledgeFormat.Docx, docx.Document!.Format);
        Assert.Equal(KnowledgeFormat.Xlsx, xlsx.Document!.Format);
        Assert.Equal(KnowledgeFormat.Txt, txt.Document!.Format);
        Assert.Equal(KnowledgeFormat.Md, md.Document!.Format);
        Assert.Equal(2, pdf.Document.PageCount);
        Assert.All(new[] { pdf, docx, xlsx, txt, md }, result => Assert.True(result.Document!.ChunkCount > 0));

        // 独立目录布局：AI/knowledge.db + documents/ + indexes/ + attachments/
        Assert.True(File.Exists(fixture.Store.DatabasePath));
        Assert.True(Directory.Exists(fixture.Store.DocumentsDirectory));
        Assert.True(Directory.Exists(fixture.Store.IndexesDirectory));
        Assert.True(Directory.Exists(fixture.Store.AttachmentsDirectory));
        Assert.True(File.Exists(pdf.Document.StoredPath));
        Assert.StartsWith(Path.Combine(fixture.Store.DocumentsDirectory, "customer-a"), pdf.Document.StoredPath, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(Path.Combine(fixture.Store.IndexesDirectory, "customer-a", pdf.Document.Id + ".json")));

        // PDF：按页命中，出处显示文件名称 + 第 2 页
        var pdfHits = fixture.Service.Search(new KnowledgeSearchRequest(
            "pressure sensor", "customer-a", Device: "ABB机器人工作站", Model: "IRB 6700", Version: "V2.1", DocType: KnowledgeDocType.ElectricalSchematic));
        var pdfHit = Assert.Single(pdfHits.Hits);
        Assert.Equal(2, pdfHit.PageNumber);
        Assert.Equal("ABB电气原理图.pdf", pdfHit.Document.FileName);
        var pdfText = AssistantKnowledgeVocabulary.FormatSearchResult(pdfHits);
        Assert.Contains("ABB电气原理图.pdf", pdfText);
        Assert.Contains("第 2 页", pdfText);

        // DOCX：按标题样式分章节，出处显示章节
        var docxHits = fixture.Service.Search(new KnowledgeSearchRequest("润滑脂", "customer-a"));
        var docxHit = Assert.Single(docxHits.Hits);
        Assert.Equal("第2章 夹具维护 / 2.1 润滑周期", docxHit.Section);
        var docxText = AssistantKnowledgeVocabulary.FormatSearchResult(docxHits);
        Assert.Contains("机械使用手册.docx", docxText);
        Assert.Contains("章节：第2章 夹具维护 / 2.1 润滑周期", docxText);
        // 表格内容也被解析
        var tableHits = fixture.Service.Search(new KnowledgeSearchRequest("夹爪 每月", "customer-a"));
        Assert.Contains(tableHits.Hits, hit => hit.Section == "第2章 夹具维护 / 2.1 润滑周期");

        // XLSX：按工作表分块，出处显示工作表
        var xlsxHits = fixture.Service.Search(new KnowledgeSearchRequest("绿色区域", "customer-a"));
        var xlsxHit = Assert.Single(xlsxHits.Hits);
        Assert.Equal("日点检表", xlsxHit.Section);
        var xlsxText = AssistantKnowledgeVocabulary.FormatSearchResult(xlsxHits);
        Assert.Contains("日点检表.xlsx", xlsxText);
        Assert.Contains("工作表：日点检表", xlsxText);

        // TXT：按“第 N 章”分章节
        var txtHits = fixture.Service.Search(new KnowledgeSearchRequest("E-1024", "customer-a"));
        var txtHit = Assert.Single(txtHits.Hits);
        Assert.Equal("第1章 气压系统报警", txtHit.Section);
        Assert.Contains("章节：第1章 气压系统报警", AssistantKnowledgeVocabulary.FormatSearchResult(txtHits));

        // MD：按标题层级分章节
        var mdHits = fixture.Service.Search(new KnowledgeSearchRequest("过滤减压阀", "customer-a"));
        Assert.NotEmpty(mdHits.Hits);
        Assert.Contains(mdHits.Hits, hit => hit.Section == "ABB 机器人操作手册 / 3 气源系统");
        Assert.Contains("章节：ABB 机器人操作手册 / 3 气源系统", AssistantKnowledgeVocabulary.FormatSearchResult(mdHits));
    }

    [Fact]
    public void Search_FiltersByDeviceModelVersionAndDocType()
    {
        using var fixture = new Fixture();
        var txt = fixture.WriteFile("PLC报警代码表.txt", TxtAlarmTable);
        var md = fixture.WriteFile("ABB机器人操作手册.md", MdRobotManual);
        var press = fixture.WriteFile("冲压机维修记录.txt", "维修记录\n气压低报警处理：更换过滤减压阀并清理气路。");
        Assert.True(fixture.Service.Import(new KnowledgeImportRequest(txt, "customer-a", null, KnowledgeDocType.PlcAlarmTable, "ABB机器人工作站", "IRB 6700", "V2.1"), Now).Success);
        Assert.True(fixture.Service.Import(new KnowledgeImportRequest(md, "customer-a", null, KnowledgeDocType.RobotManual, "ABB机器人工作站", "IRB 6700", "V2.2"), Now).Success);
        Assert.True(fixture.Service.Import(new KnowledgeImportRequest(press, "customer-a", null, KnowledgeDocType.MaintenanceRecord, "冲压机1", "JH21-160", "V1.0"), Now).Success);

        var all = fixture.Service.Search(new KnowledgeSearchRequest("气压低报警", "customer-a"));
        Assert.Equal(3, all.TotalMatches);
        Assert.Equal(3, all.Hits.Select(hit => hit.Document.Id).Distinct().Count());

        var byDevice = fixture.Service.Search(new KnowledgeSearchRequest("气压低报警", "customer-a", Device: "冲压机1"));
        Assert.Single(byDevice.Hits);
        Assert.Equal("冲压机1", byDevice.Hits[0].Document.DeviceName);

        var byModel = fixture.Service.Search(new KnowledgeSearchRequest("气压低报警", "customer-a", Model: "IRB 6700"));
        Assert.Equal(2, byModel.TotalMatches);
        Assert.All(byModel.Hits, hit => Assert.Equal("IRB 6700", hit.Document.DeviceModel));

        var byVersion = fixture.Service.Search(new KnowledgeSearchRequest("气压低报警", "customer-a", Version: "V2.2"));
        var versionHit = Assert.Single(byVersion.Hits);
        Assert.Equal("V2.2", versionHit.Document.Version);
        Assert.Equal(KnowledgeFormat.Md, versionHit.Document.Format);

        var byType = fixture.Service.Search(new KnowledgeSearchRequest("气压低报警", "customer-a", DocType: KnowledgeDocType.PlcAlarmTable));
        var typeHit = Assert.Single(byType.Hits);
        Assert.Equal("PLC报警代码表.txt", typeHit.Document.FileName);

        var combined = fixture.Service.Search(new KnowledgeSearchRequest("气压低报警", "customer-a", Device: "ABB机器人工作站", Model: "IRB 6700", Version: "V2.2", DocType: KnowledgeDocType.RobotManual));
        Assert.Single(combined.Hits);

        // 目录同样支持按设备 / 型号 / 版本 / 类型筛选
        Assert.Equal(3, fixture.Service.List("customer-a").Count);
        Assert.Single(fixture.Service.List("customer-a", device: "冲压机1"));
        Assert.Equal(2, fixture.Service.List("customer-a", model: "IRB 6700").Count);
        Assert.Single(fixture.Service.List("customer-a", version: "V2.1"));
        Assert.Single(fixture.Service.List("customer-a", docType: KnowledgeDocType.MaintenanceRecord));

        var listText = AssistantKnowledgeVocabulary.FormatDocumentList(
            fixture.Service.List("customer-a", device: "冲压机1"), "customer-a", "冲压机1", "", "", null);
        Assert.Contains("冲压机维修记录.txt", listText);
        Assert.Contains("冲压机1", listText);
        Assert.DoesNotContain("ABB机器人操作手册", listText);
    }

    // ──────────── 验收：完全离线检索 ────────────

    [Fact]
    public void Search_IsFullyOffline_AndWorksWithoutWebOrNetworkTools()
    {
        using var fixture = new Fixture();
        var txt = fixture.WriteFile("PLC报警代码表.txt", TxtAlarmTable);
        Assert.True(fixture.Service.Import(new KnowledgeImportRequest(txt, "customer-a", null, KnowledgeDocType.PlcAlarmTable, "ABB机器人工作站", "IRB 6700", "V2.1"), Now).Success);

        // 只注入本地知识库服务：没有 SQL、文件读取、联网工具，检索照常工作
        var broker = new AssistantToolBroker(
            null!,
            null!,
            new RoleAuth(UserRole.Operator),
            sql: null,
            files: null,
            web: null,
            actions: null,
            memory: null,
            diagnosis: null,
            cache: null,
            knowledge: fixture.Service);

        var text = broker.Execute(
            AssistantActionPolicy.ToolSearchKnowledge,
            JsonSerializer.Serialize(new { query = "气压低报警", device = "这台", version = "V2.1" }),
            Now,
            "ABB机器人工作站",
            "气压低报警怎么处理",
            CancellationToken.None);

        Assert.Contains("知识库检索「气压低报警」", text);
        Assert.Contains("PLC报警代码表.txt", text);
        Assert.Contains("章节：第1章 气压系统报警", text);
        Assert.Contains("检查气源压力", text);
        Assert.Contains("回答时请注明文件名称和页码或章节", text);
        Assert.Equal(AssistantActionLevel.L0, AssistantActionPolicy.Classify(AssistantActionPolicy.ToolSearchKnowledge));
        Assert.Equal(AssistantActionLevel.L0, AssistantActionPolicy.Classify(AssistantActionPolicy.ToolListKnowledge));
    }

    // ──────────── 验收：不同客户的资料严格隔离 ────────────

    [Fact]
    public void Customers_AreStrictlyIsolated()
    {
        using var fixture = new Fixture();
        var customerA = new KnowledgeBaseService(fixture.Store, "customer-a");
        var customerB = new KnowledgeBaseService(fixture.Store, "customer-b");
        var source = fixture.WriteFile("PLC报警代码表.txt", TxtAlarmTable);

        var importedA = customerA.Import(new KnowledgeImportRequest(source, "", null, KnowledgeDocType.PlcAlarmTable, "ABB机器人工作站", "IRB 6700", "V2.1"), Now);
        Assert.True(importedA.Success, importedA.Message);
        Assert.Equal("customer-a", importedA.Document!.CustomerId);

        // 同一份文件可以为另一个客户单独导入，各自保存副本，互不覆盖
        var importedB = customerB.Import(new KnowledgeImportRequest(source, "", null, KnowledgeDocType.PlcAlarmTable, "ABB机器人工作站", "IRB 6700", "V2.1"), Now.AddMinutes(1));
        Assert.True(importedB.Success, importedB.Message);
        Assert.Equal("customer-b", importedB.Document!.CustomerId);
        Assert.NotEqual(importedA.Document.Id, importedB.Document.Id);
        Assert.NotEqual(importedA.Document.StoredPath, importedB.Document.StoredPath);
        Assert.StartsWith(Path.Combine(fixture.Store.DocumentsDirectory, "customer-a"), importedA.Document.StoredPath, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(Path.Combine(fixture.Store.DocumentsDirectory, "customer-b"), importedB.Document.StoredPath, StringComparison.OrdinalIgnoreCase);

        // B 客户只搜到自己的资料
        var hitsB = customerB.Search(new KnowledgeSearchRequest("气压低报警"));
        Assert.Equal(importedB.Document.Id, Assert.Single(hitsB.Hits).Document.Id);
        Assert.Equal("customer-b", hitsB.CustomerId);
        Assert.All(customerB.List(), document => Assert.Equal("customer-b", document.CustomerId));

        // B 看不到、也删不掉 A 的资料
        var lookup = customerB.Lookup(null, importedA.Document.Id);
        Assert.False(lookup.Found);
        var deleteByB = customerB.Delete(null, importedA.Document.Id, Now);
        Assert.False(deleteByB.Success);
        Assert.NotNull(fixture.Store.GetDocument("customer-a", importedA.Document.Id));
        Assert.Equal(importedA.Document.ChunkCount, fixture.Store.CountChunks("customer-a"));
        Assert.Equal(importedB.Document.ChunkCount, fixture.Store.CountChunks("customer-b"));

        // 删除 B 的资料不影响 A
        var deleteB = customerB.Delete(null, importedB.Document.Id, Now);
        Assert.True(deleteB.Success, deleteB.Message);
        Assert.Empty(customerB.Search(new KnowledgeSearchRequest("气压低报警")).Hits);
        Assert.Single(customerA.Search(new KnowledgeSearchRequest("气压低报警")).Hits);
        Assert.False(File.Exists(importedB.Document.StoredPath));
        Assert.True(File.Exists(importedA.Document.StoredPath));

        // 未指定客户时使用服务默认客户（构造参数 / KANBAN_CUSTOMER_ID / default）
        Assert.Equal("customer-a", customerA.CustomerId);
        Assert.Equal("customer-b", customerB.CustomerId);
        Assert.Equal("default", KnowledgeBaseService.NormalizeCustomer(null));
    }

    // ──────────── 验收：资料删除后同步清除索引 ────────────

    [Fact]
    public void Delete_RemovesDocumentAndIndexSynchronously()
    {
        using var fixture = new Fixture();
        var txt = fixture.WriteFile("PLC报警代码表.txt", TxtAlarmTable);
        var md = fixture.WriteFile("ABB机器人操作手册.md", MdRobotManual);
        var first = fixture.Service.Import(new KnowledgeImportRequest(txt, "customer-a"), Now);
        var second = fixture.Service.Import(new KnowledgeImportRequest(md, "customer-a"), Now.AddMinutes(1));
        Assert.True(first.Success && second.Success);

        var totalChunks = first.Document!.ChunkCount + second.Document!.ChunkCount;
        Assert.Equal(totalChunks, fixture.Store.CountIndexEntries());
        Assert.Equal(totalChunks, fixture.Store.CountChunks("customer-a"));
        Assert.NotEmpty(fixture.Service.Search(new KnowledgeSearchRequest("E-1024", "customer-a")).Hits);
        Assert.NotEmpty(fixture.Service.Search(new KnowledgeSearchRequest("过滤减压阀", "customer-a")).Hits);

        // 按文件名删除：同一事务内清除文档、片段与 FTS 索引，并删除原件与索引清单
        var removed = fixture.Service.Delete("customer-a", "PLC报警代码表.txt", Now.AddMinutes(2));
        Assert.True(removed.Success, removed.Message);
        Assert.Equal(first.Document.ChunkCount, removed.RemovedChunks);
        Assert.Empty(fixture.Service.Search(new KnowledgeSearchRequest("E-1024", "customer-a")).Hits);
        Assert.Equal(second.Document.ChunkCount, fixture.Store.CountIndexEntries());
        Assert.Equal(second.Document.ChunkCount, fixture.Store.CountChunks("customer-a"));
        Assert.Null(fixture.Store.GetDocument("customer-a", first.Document.Id));
        Assert.False(File.Exists(first.Document.StoredPath));
        Assert.False(File.Exists(Path.Combine(fixture.Store.IndexesDirectory, "customer-a", first.Document.Id + ".json")));
        // 另一份资料不受影响
        Assert.NotEmpty(fixture.Service.Search(new KnowledgeSearchRequest("过滤减压阀", "customer-a")).Hits);

        // 再次删除同一份资料：明确提示找不到
        var again = fixture.Service.Delete("customer-a", first.Document.Id, Now.AddMinutes(3));
        Assert.False(again.Success);
        Assert.Contains("没有找到", again.Message);

        // 按文档 ID 删除最后一份：索引表清空
        var last = fixture.Service.Delete("customer-a", second.Document.Id, Now.AddMinutes(4));
        Assert.True(last.Success, last.Message);
        Assert.Equal(0, fixture.Store.CountIndexEntries());
        Assert.Equal(0, fixture.Store.CountChunks("customer-a"));
        Assert.Empty(fixture.Service.List("customer-a"));
        Assert.Empty(fixture.Service.Search(new KnowledgeSearchRequest("过滤减压阀", "customer-a")).Hits);
    }

    // ──────────── 格式校验与错误提示 ────────────

    [Fact]
    public void Import_RejectsUnsupportedMissingEmptyCorruptAndDuplicateFiles()
    {
        using var fixture = new Fixture();

        var csv = fixture.WriteFile("设备清单.csv", "名称,数量\n夹具,2");
        var unsupported = fixture.Service.Import(new KnowledgeImportRequest(csv, "customer-a"), Now);
        Assert.False(unsupported.Success);
        Assert.Contains("只支持 PDF、DOCX、XLSX、TXT、MD", unsupported.Message);
        Assert.Contains(".csv", unsupported.Message);

        var missing = fixture.Service.Import(new KnowledgeImportRequest(Path.Combine(fixture.SourceDirectory, "不存在.pdf"), "customer-a"), Now);
        Assert.False(missing.Success);
        Assert.Contains("没有找到要导入的文件", missing.Message);

        var empty = fixture.Service.Import(new KnowledgeImportRequest(fixture.WriteFile("空.txt", "  \n\n "), "customer-a"), Now);
        Assert.False(empty.Success);
        Assert.Contains("没有可提取的文字内容", empty.Message);

        var corrupt = fixture.Service.Import(new KnowledgeImportRequest(fixture.WriteBytes("损坏.pdf", Encoding.ASCII.GetBytes("not a pdf")), "customer-a"), Now);
        Assert.False(corrupt.Success);
        Assert.Contains("PDF 文件无法解析或已损坏", corrupt.Message);

        var txt = fixture.WriteFile("PLC报警代码表.txt", TxtAlarmTable);
        var first = fixture.Service.Import(new KnowledgeImportRequest(txt, "customer-a"), Now);
        Assert.True(first.Success);
        var duplicate = fixture.Service.Import(new KnowledgeImportRequest(txt, "customer-a"), Now.AddMinutes(1));
        Assert.False(duplicate.Success);
        Assert.Contains("已经导入过", duplicate.Message);
        Assert.Contains(first.Document!.Id, duplicate.Message);
        Assert.Single(fixture.Service.List("customer-a"));
        Assert.Equal(first.Document.ChunkCount, fixture.Store.CountIndexEntries());
    }

    [Fact]
    public void DocType_ParsesTwelveSupportedKindsAndAliases()
    {
        var expected = new Dictionary<string, KnowledgeDocType>
        {
            ["PLC 报警代码表"] = KnowledgeDocType.PlcAlarmTable,
            ["ABB 机器人手册"] = KnowledgeDocType.RobotManual,
            ["电气原理图"] = KnowledgeDocType.ElectricalSchematic,
            ["机械使用手册"] = KnowledgeDocType.MechanicalManual,
            ["气动原理图"] = KnowledgeDocType.PneumaticSchematic,
            ["维修记录"] = KnowledgeDocType.MaintenanceRecord,
            ["SOP"] = KnowledgeDocType.Sop,
            ["FMEA"] = KnowledgeDocType.Fmea,
            ["点检表"] = KnowledgeDocType.InspectionChecklist,
            ["备件清单"] = KnowledgeDocType.SparePartsList,
            ["设备验收文件"] = KnowledgeDocType.AcceptanceDocument,
            ["工艺参数说明"] = KnowledgeDocType.ProcessParameter,
        };
        Assert.Equal(12, expected.Count);
        foreach (var (name, type) in expected)
        {
            Assert.True(AssistantKnowledgeVocabulary.TryParseDocType(name, out var parsed), name);
            Assert.Equal(type, parsed);
            Assert.Equal(name, AssistantKnowledgeVocabulary.DocTypeName(type));
        }

        Assert.True(AssistantKnowledgeVocabulary.TryParseDocType("", out var other));
        Assert.Equal(KnowledgeDocType.Other, other);
        Assert.True(AssistantKnowledgeVocabulary.TryParseDocType("PlcAlarmTable", out var byEnum));
        Assert.Equal(KnowledgeDocType.PlcAlarmTable, byEnum);
        Assert.True(AssistantKnowledgeVocabulary.TryParseDocType("作业指导书", out var alias));
        Assert.Equal(KnowledgeDocType.Sop, alias);
        Assert.True(AssistantKnowledgeVocabulary.TryParseDocType("ABB机器人手册", out var robot));
        Assert.Equal(KnowledgeDocType.RobotManual, robot);
        Assert.False(AssistantKnowledgeVocabulary.TryParseDocType("菜谱", out _));
        Assert.Contains("不支持的资料类型", AssistantKnowledgeVocabulary.FormatDocTypeInvalid("菜谱"));
    }

    // ──────────── 中文长问句 / 切分 / 工具与权限 ────────────

    [Fact]
    public void LongChineseQuestion_StillMatchesByAdjacentBigrams()
    {
        using var fixture = new Fixture();
        var md = fixture.WriteFile("ABB机器人操作手册.md", MdRobotManual);
        Assert.True(fixture.Service.Import(new KnowledgeImportRequest(md, "customer-a", null, KnowledgeDocType.RobotManual, "ABB机器人工作站", "IRB 6700", "V2.2"), Now).Success);

        // 整句连写超过 6 个汉字：拆成相邻二元组做 OR，仍能命中“气压低报警”所在章节
        var result = fixture.Service.Search(new KnowledgeSearchRequest("气压低报警是什么原因", "customer-a"));
        Assert.True(result.TotalMatches >= 1);
        Assert.Contains(result.Hits, hit => hit.Section == "ABB 机器人操作手册 / 3 气源系统");

        // 多词查询按 AND 组合
        var both = fixture.Service.Search(new KnowledgeSearchRequest("气压低报警 过滤减压阀", "customer-a"));
        Assert.NotEmpty(both.Hits);
        var none = fixture.Service.Search(new KnowledgeSearchRequest("气压低报警 不存在的词汇", "customer-a"));
        Assert.True(none.IsEmpty);
        Assert.Contains("没有找到", AssistantKnowledgeVocabulary.FormatSearchResult(none));
    }

    [Fact]
    public void Chunker_SplitsLongParagraphWithOverlap_AndKeepsLocation()
    {
        var longText = string.Concat(Enumerable.Repeat("气压低报警检查气源压力。", 120));
        var blocks = new[]
        {
            new KnowledgeExtractedBlock(3, "", longText),
            new KnowledgeExtractedBlock(4, "", "短段落"),
        };

        var chunks = KnowledgeChunker.Chunk(blocks);

        Assert.True(chunks.Count >= 4);
        for (var i = 0; i < chunks.Count; i++)
        {
            Assert.True(chunks[i].Content.Length <= KnowledgeChunker.MaxChunkChars);
            Assert.Equal(i < chunks.Count - 1 ? 3 : 4, chunks[i].PageNumber);
        }
        Assert.Equal(Enumerable.Range(0, chunks.Count), chunks.Select(chunk => chunk.ChunkIndex));
        // 超长段落相邻片段有重叠，不会丢内容
        Assert.True(chunks[0].Content[^20..].Intersect(chunks[1].Content[..KnowledgeChunker.OverlapChars]).Count() > 0);
        Assert.Equal("短段落", chunks[^1].Content);
    }

    [Fact]
    public void Broker_KnowledgeTools_RespectRoleAndApproval()
    {
        using var fixture = new Fixture();
        var approvals = new FakeApprover();
        var store = new AssistantActionStore(fixture.Settings);
        var audit = new AssistantActionAuditService();
        var actions = new AssistantActionService(
            store,
            new AssistantActionApprovalService(approvals, audit),
            audit,
            null,
            null,
            null,
            fixture.Service);

        var operatorBroker = new AssistantToolBroker(null!, null!, new RoleAuth(UserRole.Operator), actions: actions, knowledge: fixture.Service);
        var engineerBroker = new AssistantToolBroker(null!, null!, new RoleAuth(UserRole.Engineer), actions: actions, knowledge: fixture.Service);

        // 角色可见性：检索 / 目录所有角色可读；导入 / 删除只对工程师及以上开放
        var operatorTools = AssistantToolCatalog.ForRole(UserRole.Operator).Select(tool => tool.Name).ToList();
        Assert.Contains(AssistantActionPolicy.ToolSearchKnowledge, operatorTools);
        Assert.Contains(AssistantActionPolicy.ToolListKnowledge, operatorTools);
        Assert.DoesNotContain(AssistantActionPolicy.ToolImportKnowledge, operatorTools);
        Assert.DoesNotContain(AssistantActionPolicy.ToolDeleteKnowledge, operatorTools);
        var engineerTools = AssistantToolCatalog.ForRole(UserRole.Engineer).Select(tool => tool.Name).ToList();
        Assert.Contains(AssistantActionPolicy.ToolImportKnowledge, engineerTools);
        Assert.Contains(AssistantActionPolicy.ToolDeleteKnowledge, engineerTools);

        var txt = fixture.WriteFile("PLC报警代码表.txt", TxtAlarmTable);
        var importArgs = JsonSerializer.Serialize(new
        {
            path = txt,
            device = "这台",
            model = "IRB 6700",
            version = "V2.1",
            doc_type = "PLC报警代码表",
            title = "PLC 报警代码表",
        });

        // 操作工调用导入被拒绝，且没有写入任何资料
        var denied = operatorBroker.Execute(AssistantActionPolicy.ToolImportKnowledge, importArgs, Now, "ABB机器人工作站", "导入资料", CancellationToken.None);
        Assert.Contains("没有权限", denied);
        Assert.Empty(fixture.Service.List("customer-a"));

        // 工程师导入：L1 自动执行并记录
        Assert.Equal(AssistantActionLevel.L1, AssistantActionPolicy.Classify(AssistantActionPolicy.ToolImportKnowledge));
        var imported = engineerBroker.Execute(AssistantActionPolicy.ToolImportKnowledge, importArgs, Now, "ABB机器人工作站", "导入资料", CancellationToken.None);
        Assert.Contains("已导入", imported);
        var document = Assert.Single(fixture.Service.List("customer-a"));
        Assert.Equal("ABB机器人工作站", document.DeviceName);
        Assert.Equal(KnowledgeDocType.PlcAlarmTable, document.DocType);
        Assert.Equal(UserRole.Engineer.ToString(), document.ImportedBy);
        Assert.True(File.Exists(document.StoredPath));

        // 操作工检索：通过工具返回带出处的片段；目录也能列出
        var searchText = operatorBroker.Execute(
            AssistantActionPolicy.ToolSearchKnowledge,
            JsonSerializer.Serialize(new { query = "E-1023", device = "这台" }),
            Now,
            "ABB机器人工作站",
            "E-1023 是什么报警",
            CancellationToken.None);
        Assert.Contains("PLC报警代码表.txt", searchText);
        Assert.Contains("章节：第1章 气压系统报警", searchText);
        Assert.Contains("气压低报警", searchText);
        var listText = operatorBroker.Execute(AssistantActionPolicy.ToolListKnowledge, "{}", Now, null, "知识库有哪些资料", CancellationToken.None);
        Assert.Contains("PLC 报警代码表", listText);
        Assert.Contains("IRB 6700", listText);

        // 删除资料是 L2：需要人工确认
        Assert.Equal(AssistantActionLevel.L2, AssistantActionPolicy.Classify(AssistantActionPolicy.ToolDeleteKnowledge));
        approvals.Result = false;
        var cancelled = engineerBroker.Execute(
            AssistantActionPolicy.ToolDeleteKnowledge,
            JsonSerializer.Serialize(new { id = document.Id }),
            Now.AddMinutes(1),
            null,
            "删除资料",
            CancellationToken.None);
        Assert.Contains("取消", cancelled);
        Assert.Single(fixture.Service.List("customer-a"));
        Assert.NotEmpty(fixture.Service.Search(new KnowledgeSearchRequest("E-1023", "customer-a")).Hits);

        // 操作工直接调用操作服务删除也会被拒绝
        var direct = actions.Execute(
            AssistantActionPolicy.ToolDeleteKnowledge,
            JsonSerializer.Serialize(new { id = document.Id }),
            Now.AddMinutes(1),
            null,
            UserRole.Operator,
            CancellationToken.None);
        Assert.Equal(AssistantActionOutcome.Forbidden, direct.Outcome);
        Assert.Single(fixture.Service.List("customer-a"));

        // 确认后删除：资料、索引、原件同步清除
        approvals.Result = true;
        var deleted = engineerBroker.Execute(
            AssistantActionPolicy.ToolDeleteKnowledge,
            JsonSerializer.Serialize(new { id = document.Id }),
            Now.AddMinutes(2),
            null,
            "删除资料",
            CancellationToken.None);
        Assert.Contains("已删除", deleted);
        Assert.Empty(fixture.Service.List("customer-a"));
        Assert.Empty(fixture.Service.Search(new KnowledgeSearchRequest("E-1023", "customer-a")).Hits);
        Assert.Equal(0, fixture.Store.CountIndexEntries());
        Assert.False(File.Exists(document.StoredPath));
        Assert.NotNull(approvals.Last);
        Assert.Equal(AssistantActionLevel.L2, approvals.Last!.Level);
    }

    [Fact]
    public void MaintenanceAssistant_IdentifiesModel_MatchesAlarmCode_CitesPageAndSection_ExcludesOldVersions_AndFindsHistory()
    {
        using var fixture = new Fixture();
        var devices = new DeviceRepository(fixture.Settings);
        var robot = new Device { Id = "dev-robot", Name = "ABB机器人工作站", MachineType = "IRB 6700" };
        devices.Devices.Add(robot);

        // 导入不同型号和不同版本的手册
        var oldAlarmPath = fixture.WriteFile("PLC报警代码表_V1.txt", "第1章 旧版气压报警\nE-1023 气压低报警：旧版检查步骤（已废弃）。");
        var newAlarmPath = fixture.WriteFile("PLC报警代码表_V2.txt", TxtAlarmTable);
        var otherModelPath = fixture.WriteBytes("冲压机手册.pdf", BuildPdf(["JH21-160 冲压机报警手册", "E-1023 冲压机离合器气压异常，检查双联阀。"]));
        var robotPdfPath = fixture.WriteBytes("ABB操作手册.pdf", BuildPdf(
            ["IRB 6700 Overview and Safety"],
            ["Chapter 3 Air Supply E-1023 Low air pressure: check regulator and main air supply."]));

        fixture.Service.Import(new KnowledgeImportRequest(oldAlarmPath, "customer-a", "PLC 报警代码表", KnowledgeDocType.PlcAlarmTable, "ABB机器人工作站", "IRB 6700", "V1.0"), Now.AddDays(-10));
        fixture.Service.Import(new KnowledgeImportRequest(newAlarmPath, "customer-a", "PLC 报警代码表", KnowledgeDocType.PlcAlarmTable, "ABB机器人工作站", "IRB 6700", "V2.1"), Now);
        fixture.Service.Import(new KnowledgeImportRequest(otherModelPath, "customer-a", "冲压机手册", KnowledgeDocType.PlcAlarmTable, "冲压机1", "JH21-160", "V1.0"), Now);
        fixture.Service.Import(new KnowledgeImportRequest(robotPdfPath, "customer-a", "ABB 操作手册", KnowledgeDocType.RobotManual, "ABB机器人工作站", "IRB 6700", "V2.1"), Now);

        // 写入一条已确认的历史维修案例
        var faultStore = new FaultCaseStore(fixture.Settings);
        faultStore.AddCase(new FaultCaseRecord
        {
            CaseId = "FC-20261220-001",
            CustomerId = "customer-a",
            DeviceId = robot.Id,
            DeviceName = robot.Name,
            DeviceModel = robot.MachineType,
            IncidentId = "INC-1",
            IncidentSignature = "E-1023",
            FirstOutAlarmId = "E-1023",
            FirstOutAlarmName = "气压低报警",
            OccurredAt = Now.AddDays(-3),
            Status = FaultCaseStatus.Confirmed,
            ActualCause = "过滤减压阀膜片老化泄漏",
            Solution = "更换过滤减压阀并校验 0.6 MPa 压力",
        }, [], []);

        var assistant = new DeviceMaintenanceAssistantService(fixture.Service, devices, faultStore);
        var result = assistant.Assist(new MaintenanceAssistRequest(
            Query: "E-1023 气压低怎么排查",
            DeviceName: "ABB机器人工作站"), Now);

        // 1. 自动识别设备型号和对应手册
        Assert.Equal("IRB 6700", result.DeviceModel);
        Assert.Equal("E-1023", result.MatchedAlarmCode);

        // 2. 自动排除不适用的型号与旧版本手册
        Assert.Contains(result.ExcludedManuals, e => e.Document.Title == "冲压机手册" && e.Reason.Contains("型号不匹配"));
        Assert.Contains(result.ExcludedManuals, e => e.Document.Title == "PLC 报警代码表" && e.Document.Version == "V1.0" && e.Reason.Contains("替代"));
        Assert.DoesNotContain(result.ManualHits, h => h.Document.Version == "V1.0");
        Assert.DoesNotContain(result.ManualHits, h => h.Document.DeviceModel == "JH21-160");

        // 3. 自动定位页码与章节
        Assert.Contains(result.ManualHits, h => h.Document.Title == "ABB 操作手册" && h.PageNumber == 2);
        Assert.Contains(result.ManualHits, h => h.Document.Title == "PLC 报警代码表" && h.Section.Contains("气压系统报警"));

        // 4. 自动检索历史维修案例
        Assert.Contains(result.HistoricalCases, c => c.CaseId == "FC-20261220-001");

        // 5. 展示维修建议的依据和适用条件
        Assert.NotEmpty(result.Recommendations);
        var report = result.FormatReport();
        Assert.Contains("依据：", report, StringComparison.Ordinal);
        Assert.Contains("适用条件：", report, StringComparison.Ordinal);
        Assert.Contains("IRB 6700", report, StringComparison.Ordinal);
        Assert.Contains("FC-20261220-001", report, StringComparison.Ordinal);
    }

    // ──────────── 测试夹具与文件构造 ────────────

    private sealed class Fixture : IDisposable
    {
        private readonly string _configDirectory;

        public Fixture()
        {
            _configDirectory = "KanbanKnowledgeTests_" + Guid.NewGuid().ToString("N");
            Settings = new AppSettings { ConfigDirectory = _configDirectory };
            Store = new KnowledgeStore(Settings);
            Service = new KnowledgeBaseService(Store, "customer-a");
            SourceDirectory = Path.Combine(AppSettings.DataRoot, _configDirectory, "sources");
            Directory.CreateDirectory(SourceDirectory);
        }

        public AppSettings Settings { get; }
        public KnowledgeStore Store { get; }
        public KnowledgeBaseService Service { get; }
        public string SourceDirectory { get; }

        public string WriteFile(string name, string content)
        {
            var path = Path.Combine(SourceDirectory, name);
            File.WriteAllText(path, content, new UTF8Encoding(false));
            return path;
        }

        public string WriteBytes(string name, byte[] bytes)
        {
            var path = Path.Combine(SourceDirectory, name);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        public void Dispose()
        {
            var root = Path.Combine(AppSettings.DataRoot, _configDirectory);
            try
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private sealed class FakeApprover : IAssistantActionApprover
    {
        public bool Result { get; set; } = true;
        public AssistantActionPreview? Last { get; private set; }

        public bool Approve(AssistantActionPreview preview)
        {
            Last = preview;
            return Result;
        }
    }

    private sealed class RoleAuth : IAuthorizationService
    {
        public RoleAuth(UserRole role) => Role = role;

        public UserRole Role { get; }

        public bool IsInRole(UserRole required) => Role.AtLeast(required);

        public bool CanManageDevices => Role.IsEngineerOrAbove();

        public bool CanManageSystem => Role.IsAdmin();

        public event EventHandler? AuthorizationChanged
        {
            add { }
            remove { }
        }
    }

    /// <summary>构造最小可解析的多页 PDF（Helvetica + WinAnsi 文本），用于验证 PDF 文本与页码提取。</summary>
    private static byte[] BuildPdf(params string[][] pages)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
        };
        var kids = new List<string>();
        for (var i = 0; i < pages.Length; i++)
        {
            var pageNumber = 4 + i * 2;
            var contentNumber = pageNumber + 1;
            kids.Add($"{pageNumber} 0 R");
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >> >> /Contents {contentNumber} 0 R >>");
            var content = new StringBuilder("BT /F1 12 Tf 14 TL 72 720 Td ");
            for (var line = 0; line < pages[i].Length; line++)
            {
                if (line > 0)
                    content.Append("T* ");
                content.Append('(').Append(EscapePdf(pages[i][line])).Append(") Tj ");
            }
            content.Append("ET");
            var stream = content.ToString();
            objects.Add($"<< /Length {Encoding.ASCII.GetByteCount(stream)} >>\nstream\n{stream}\nendstream");
        }
        objects[1] = $"<< /Type /Pages /Kids [{string.Join(' ', kids)}] /Count {pages.Length} >>";

        var builder = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(builder.Length);
            builder.Append(i + 1).Append(" 0 obj\n").Append(objects[i]).Append("\nendobj\n");
        }
        var xref = builder.Length;
        builder.Append("xref\n0 ").Append(objects.Count + 1).Append('\n');
        builder.Append("0000000000 65535 f \n");
        foreach (var offset in offsets)
            builder.Append(offset.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        builder.Append("trailer\n<< /Size ").Append(objects.Count + 1).Append(" /Root 1 0 R >>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
        return Encoding.ASCII.GetBytes(builder.ToString());
    }

    private static string EscapePdf(string text)
        => text.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("(", "\\(", StringComparison.Ordinal)
            .Replace(")", "\\)", StringComparison.Ordinal);

    private static byte[] BuildDocx(string documentXml)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry("word/document.xml");
            using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            writer.Write(documentXml);
        }
        return stream.ToArray();
    }

    private static byte[] BuildXlsx()
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(archive, "xl/workbook.xml",
                """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                  <sheets><sheet name="日点检表" sheetId="1" r:id="rId1"/></sheets>
                </workbook>
                """);
            WriteEntry(archive, "xl/_rels/workbook.xml.rels",
                """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
                </Relationships>
                """);
            WriteEntry(archive, "xl/sharedStrings.xml",
                """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" count="6" uniqueCount="6">
                  <si><t>序号</t></si>
                  <si><t>点检项目</t></si>
                  <si><t>标准</t></si>
                  <si><t>气压</t></si>
                  <si><t>压力表指针在绿色区域</t></si>
                  <si><t>夹爪无松动</t></si>
                </sst>
                """);
            WriteEntry(archive, "xl/worksheets/sheet1.xml",
                """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <sheetData>
                    <row r="1">
                      <c r="A1" t="s"><v>0</v></c>
                      <c r="B1" t="s"><v>1</v></c>
                      <c r="C1" t="s"><v>2</v></c>
                    </row>
                    <row r="2">
                      <c r="A2"><v>1</v></c>
                      <c r="B2" t="s"><v>3</v></c>
                      <c r="C2" t="s"><v>4</v></c>
                    </row>
                    <row r="3">
                      <c r="A3"><v>2</v></c>
                      <c r="B3" t="inlineStr"><is><t>夹具</t></is></c>
                      <c r="C3" t="s"><v>5</v></c>
                    </row>
                  </sheetData>
                </worksheet>
                """);
        }
        return stream.ToArray();
    }

    private static void WriteEntry(ZipArchive archive, string name, string content)
    {
        var entry = archive.CreateEntry(name);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
