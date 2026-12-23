using MainAPP.Services;
using Xunit;

namespace MainAPP.Tests.Unit;

/// <summary>
/// P1-07 工具集裁剪：工具目录膨胀到 60+ 个后，全量 schema 体积接近 19K token，
/// 超过本地 16K 上下文的输入预算，会让工具结果被截断成兜底文案。
/// 裁剪器按意图挑出够用的工具子集，保证 schema 体积落在预算内。
/// </summary>
[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public sealed class AssistantToolSelectorTests
{
    private static IReadOnlyList<AssistantToolSpec> AllTools => AssistantToolCatalog.All;

    [Fact]
    public void FullCatalog_SchemaTokens_ExceedLocalContextBudget()
    {
        // 前提：全量 schema 已经超预算，因此裁剪是必需的而不是可选优化。
        var full = AssistantPrompt.EstimateTools(AllTools);
        var localBudget = AssistantPrompt.LocalContextTokens - AssistantPrompt.ReservedReplyTokens;
        Assert.True(full > localBudget, $"schema={full} should exceed local budget={localBudget}");
    }

    [Fact]
    public void Select_KeepsSchemaWithinBudget_AndAlwaysKeepsRelevantTools()
    {
        var intent = new AssistantIntent(
            AssistantIntentKind.ProductionQuery, "production", true, "query_output", 1);
        var budget = AssistantPrompt.LocalContextTokens - AssistantPrompt.ReservedReplyTokens;

        var selection = AssistantToolSelector.Select(AllTools, "今天产量多少", intent, budget);

        Assert.True(selection.SchemaTokens <= budget,
            $"schema={selection.SchemaTokens} should be <= budget={budget}");
        Assert.Contains(selection.Included, tool => tool.Name == "query_output");
        Assert.Contains(selection.Included, tool => tool.Name == "list_snapshots");
        Assert.NotEmpty(selection.Excluded);
    }

    [Fact]
    public void Select_DoesNotTrim_WhenEverythingFits()
    {
        // 预算足够大时不裁剪，保持旧行为（模型仍能看到全部工具）。
        var selection = AssistantToolSelector.Select(
            AllTools, "今天产量多少", null, int.MaxValue / 4);

        Assert.Equal(AllTools.Count, selection.Included.Count);
        Assert.Empty(selection.Excluded);
    }

    [Fact]
    public void Select_KeepsSpecialisedTools_ForQualityAndFaultQuestions()
    {
        var budget = AssistantPrompt.LocalContextTokens - AssistantPrompt.ReservedReplyTokens;

        var quality = AssistantToolSelector.Select(AllTools, "最近不良率是不是升高了", null, budget);
        Assert.Contains(quality.Included, tool => tool.Name == "diagnose_defect_rate_rise");
        Assert.Contains(quality.Included, tool => tool.Name == "analyze_quality_trend");
        Assert.Contains(quality.Included, tool => tool.Name == "query_inspections");

        var fault = AssistantToolSelector.Select(AllTools, "查一下这个故障的历史维修经验", null, budget);
        Assert.Contains(fault.Included, tool => tool.Name == "query_fault_experience");
        Assert.Contains(fault.Included, tool => tool.Name == "list_fault_cases");

        var knowledge = AssistantToolSelector.Select(AllTools, "找一下设备手册里的接线说明", null, budget);
        Assert.Contains(knowledge.Included, tool => tool.Name == "search_knowledge");
    }

    [Fact]
    public void Select_KeepsAlwaysUsefulTools_EvenForFocusedQuestion()
    {
        var intent = new AssistantIntent(
            AssistantIntentKind.DeviceStatus, "device_status", true, "list_runtime", 1);
        var budget = AssistantPrompt.LocalContextTokens - AssistantPrompt.ReservedReplyTokens;

        var selection = AssistantToolSelector.Select(AllTools, "当前设备状态", intent, budget);

        Assert.Contains(selection.Included, tool => tool.Name == "list_runtime");
        Assert.Contains(selection.Included, tool => tool.Name == "list_status");
    }

    [Fact]
    public void Select_PrefersToolsMatchingQuestionKeywords()
    {
        var budget = AssistantPrompt.LocalContextTokens - AssistantPrompt.ReservedReplyTokens;

        var alarm = AssistantToolSelector.Select(AllTools, "最近有哪些报警", null, budget);
        Assert.Contains(alarm.Included, tool => tool.Name == "list_alarms");

        var workOrder = AssistantToolSelector.Select(AllTools, "工单进度怎么样", null, budget);
        Assert.Contains(workOrder.Included, tool => tool.Name == "list_work_orders");
    }

    [Fact]
    public void Select_PreservesCatalogOrder_InIncludedTools()
    {
        var intent = new AssistantIntent(
            AssistantIntentKind.RootCause, "root_cause", false, null, 2);
        var budget = AssistantPrompt.LocalContextTokens - AssistantPrompt.ReservedReplyTokens;

        var selection = AssistantToolSelector.Select(AllTools, "为什么今天产量下降", intent, budget);

        var expectedOrder = AllTools
            .Select((tool, index) => (tool.Name, index))
            .Where(item => selection.Included.Any(tool => tool.Name == item.Name))
            .OrderBy(item => item.index)
            .Select(item => item.Name)
            .ToArray();
        var actualOrder = selection.Included.Select(tool => tool.Name).ToArray();
        Assert.Equal(expectedOrder, actualOrder);
    }

    [Fact]
    public void Select_HandlesEmptyToolList()
    {
        var selection = AssistantToolSelector.Select([], "今天产量多少", null, 1000);
        Assert.Empty(selection.Included);
        Assert.Empty(selection.Excluded);
    }
}
