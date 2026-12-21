using System.Runtime.CompilerServices;
using System.Text.Json;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using MainAPP.Models;
using MainAPP.Services;
using MainAPP.ViewModels;
using OxyPlot.Axes;
using OxyPlot.Series;
using Xunit;

namespace MainAPP.Tests.Unit;

[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public class AssistantChartTests
{
    // ──────────── 工具目录 ────────────

    [Fact]
    public void Tool_IsOfferedToEveryRole_WithChartParameters()
    {
        foreach (var role in new[] { UserRole.Operator, UserRole.Engineer, UserRole.Admin })
        {
            var tool = Assert.Single(AssistantToolCatalog.ForRole(role), item => item.Name == "render_chart");
            Assert.Equal("图表", tool.Title);
            Assert.Equal(["type", "title", "labels", "series"], tool.Parameters.Select(param => param.Name));
            Assert.True(tool.Parameters.Single(param => param.Name == "type").Required);
            Assert.True(tool.Parameters.Single(param => param.Name == "labels").Required);
            Assert.True(tool.Parameters.Single(param => param.Name == "series").Required);
            Assert.False(tool.Parameters.Single(param => param.Name == "title").Required);
        }
    }

    [Fact]
    public void Describe_ReturnsTheBuildSummaryOrTheProblem()
    {
        var ok = AssistantChartFactory.Describe(LineArgs());
        Assert.Contains("已生成折线图", ok, StringComparison.Ordinal);
        Assert.Contains("产量趋势", ok, StringComparison.Ordinal);

        var bad = AssistantChartFactory.Describe("""{"type":"radar"}""");
        Assert.StartsWith("图表没有生成：", bad, StringComparison.Ordinal);
    }

    // ──────────── 参数解析与成图 ────────────

    [Fact]
    public void Factory_BuildsLineChart_FromStringEncodedArrays()
    {
        var args = JsonSerializer.Serialize(new
        {
            type = "line",
            title = "产量趋势",
            labels = "[\"08:00\",\"09:00\",\"10:00\"]",
            series = "[{\"name\":\"产量\",\"values\":[10,20,30]}]",
        });

        Assert.True(AssistantChartFactory.TryBuild(args, out var model, out var message));
        Assert.NotNull(model);
        Assert.Equal("产量趋势", model!.Title);
        Assert.Contains("已生成折线图《产量趋势》", message, StringComparison.Ordinal);

        var line = Assert.IsType<LineSeries>(Assert.Single(model.Series));
        Assert.Equal("产量", line.Title);
        Assert.Equal([10d, 20d, 30d], line.Points.Select(point => point.Y));
        Assert.Equal([0d, 1d, 2d], line.Points.Select(point => point.X));
        var category = Assert.Single(model.Axes.OfType<CategoryAxis>());
        Assert.Equal(AxisPosition.Bottom, category.Position);
        Assert.Equal(["08:00", "09:00", "10:00"], category.ItemsSource.Cast<string>());
        var value = Assert.IsType<LinearAxis>(Assert.Single(model.Axes.Where(axis => axis is not CategoryAxis)));
        Assert.Equal(AxisPosition.Left, value.Position);
    }

    [Fact]
    public void Factory_BuildsLineChart_FromNativeJsonArrays()
    {
        var args = """
        {
          "type": "line",
          "labels": ["周一", "周二"],
          "series": [
            { "name": "一车间", "values": [100, 120] },
            { "name": "二车间", "values": [90, 140] }
          ]
        }
        """;

        Assert.True(AssistantChartFactory.TryBuild(args, out var model, out _));
        Assert.Equal(2, model!.Series.Count);
        var lines = model.Series.OfType<LineSeries>().ToList();
        Assert.Equal(["一车间", "二车间"], lines.Select(series => series.Title));
        Assert.Equal([100d, 120d], lines[0].Points.Select(point => point.Y));
        Assert.Equal([90d, 140d], lines[1].Points.Select(point => point.Y));
    }

    [Fact]
    public void Factory_BuildsBarChart_WithCategoryOnLeftAxis()
    {
        var args = """
        {
          "type": "bar",
          "title": "各班次 OEE",
          "labels": ["早班", "中班", "夜班"],
          "series": [{ "name": "OEE", "values": [0.85, 0.9, 0.78] }]
        }
        """;

        Assert.True(AssistantChartFactory.TryBuild(args, out var model, out var message));
        Assert.Contains("已生成柱状图《各班次 OEE》", message, StringComparison.Ordinal);

        var bar = Assert.IsType<BarSeries>(Assert.Single(model!.Series));
        Assert.Equal("OEE", bar.Title);
        // 类目轴自下而上排，倒序后第一项「早班」落在最上方
        Assert.Equal([0.78, 0.9, 0.85], bar.Items.Select(item => item.Value));
        var category = Assert.Single(model.Axes.OfType<CategoryAxis>());
        Assert.Equal(AxisPosition.Left, category.Position);
        Assert.Equal(["夜班", "中班", "早班"], category.ItemsSource.Cast<string>());
        var value = Assert.IsType<LinearAxis>(Assert.Single(model.Axes.Where(axis => axis is not CategoryAxis)));
        Assert.Equal(AxisPosition.Bottom, value.Position);
    }

    [Fact]
    public void Factory_BuildsPieChart_FromSingleSeries()
    {
        var args = """
        {
          "type": "pie",
          "title": "状态占比",
          "labels": ["运行", "报警", "待机"],
          "series": [{ "name": "时长", "values": [70, 20, 10] }]
        }
        """;

        Assert.True(AssistantChartFactory.TryBuild(args, out var model, out var message));
        Assert.Contains("已生成饼图《状态占比》", message, StringComparison.Ordinal);

        var pie = Assert.IsType<PieSeries>(Assert.Single(model!.Series));
        Assert.Equal(["运行", "报警", "待机"], pie.Slices.Select(slice => slice.Label));
        Assert.Equal([70d, 20d, 10d], pie.Slices.Select(slice => slice.Value));
    }

    [Theory]
    [InlineData("", "没有收到图表参数")]
    [InlineData("not json", "不是有效的 JSON")]
    [InlineData("[]", "JSON 对象")]
    [InlineData("""{"type":"radar","labels":["a"],"series":[{"values":[1]}]}""", "type 只能是")]
    [InlineData("""{"type":"line","labels":[],"series":[{"values":[]}]}""", "labels 不能为空")]
    [InlineData("""{"type":"line","labels":["a",""],"series":[{"values":[1,2]}]}""", "空类目")]
    [InlineData("""{"type":"line","labels":["a","b"],"series":[{"name":"产量","values":[1]}]}""", "对不上")]
    [InlineData("""{"type":"line","labels":["a","b"],"series":[{"name":"产量","values":[1,"x"]}]}""", "不是数字")]
    [InlineData("""{"type":"line","labels":["a"],"series":[]}""", "series 不能为空")]
    [InlineData("""{"type":"pie","labels":["a","b"],"series":[{"values":[1,2]},{"values":[3,4]}]}""", "饼图只支持一个序列")]
    [InlineData("""{"type":"pie","labels":["a","b"],"series":[{"values":[1,-2]}]}""", "不能是负数")]
    [InlineData("""{"type":"pie","labels":["a","b"],"series":[{"values":[0,0]}]}""", "合计要大于 0")]
    public void Factory_RejectsInvalidSpec(string args, string expectedProblem)
    {
        Assert.False(AssistantChartFactory.TryBuild(args, out var model, out var message));
        Assert.Null(model);
        Assert.StartsWith("图表没有生成：", message, StringComparison.Ordinal);
        Assert.Contains(expectedProblem, message, StringComparison.Ordinal);
    }

    [Fact]
    public void Factory_RejectsTooManyPointsAndSeries()
    {
        var labels = string.Join(",", Enumerable.Range(0, AssistantChartFactory.MaxPoints + 1).Select(index => $"\"{index}\""));
        var tooManyPoints = $$"""{"type":"line","labels":[{{labels}}],"series":[{"values":[{{string.Join(",", Enumerable.Repeat("1", AssistantChartFactory.MaxPoints + 1))}}]}]}""";
        Assert.False(AssistantChartFactory.TryBuild(tooManyPoints, out _, out var pointMessage));
        Assert.Contains("最多 60 个类目", pointMessage, StringComparison.Ordinal);

        var series = string.Join(",", Enumerable.Range(0, AssistantChartFactory.MaxSeries + 1).Select(_ => """{"name":"s","values":[1]}"""));
        var tooManySeries = $$"""{"type":"bar","labels":["a"],"series":[{{series}}]}""";
        Assert.False(AssistantChartFactory.TryBuild(tooManySeries, out _, out var seriesMessage));
        Assert.Contains("最多 6 个序列", seriesMessage, StringComparison.Ordinal);
    }

    // ──────────── 对话集成 ────────────

    [Fact]
    public async Task Send_AttachesTheChartToTheReplyBubble_BeforeTheTextArrives()
    {
        var chat = new ChartChat(LineArgs(), "这是昨天的产量趋势。");
        var broker = new ChartBroker();
        var vm = new AssistantViewModel(chat, new AssistantContextStore(() => null), tools: broker, settings: RemoteSettings());

        vm.Draft = "画一下昨天产量趋势";
        await vm.SendCommand.ExecuteAsync(null);

        Assert.Equal(2, vm.Messages.Count);
        var reply = vm.Messages[1];
        Assert.True(reply.IsUser == false);
        Assert.True(reply.HasChart);
        var line = Assert.IsType<LineSeries>(Assert.Single(reply.Chart!.Series));
        Assert.Equal("产量", line.Title);
        Assert.Equal("这是昨天的产量趋势。", reply.Text);
        Assert.Contains("图表", reply.QueryTrace, StringComparison.Ordinal);
        Assert.Equal("", reply.Notice);
        Assert.False(vm.HasError);
        Assert.Contains("已生成折线图", Assert.Single(broker.Results), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Send_InvalidChartArgs_KeepsTextOnlyReply()
    {
        var chat = new ChartChat(
            """{"type":"line","labels":["08:00"],"series":[{"name":"产量","values":[1,2]}]}""",
            "先看文字结果。");
        var broker = new ChartBroker();
        var vm = new AssistantViewModel(chat, new AssistantContextStore(() => null), tools: broker, settings: RemoteSettings());

        vm.Draft = "画一下";
        await vm.SendCommand.ExecuteAsync(null);

        var reply = vm.Messages[1];
        Assert.False(reply.HasChart);
        Assert.Null(reply.Chart);
        Assert.Equal("先看文字结果。", reply.Text);
        Assert.Contains("图表没有生成：", Assert.Single(broker.Results), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Send_ChartWithoutText_IsKeptWhenTheAnswerFails()
    {
        var chat = new ChartChat(LineArgs(), "");
        var broker = new ChartBroker();
        var vm = new AssistantViewModel(chat, new AssistantContextStore(() => null), tools: broker, settings: RemoteSettings());

        vm.Draft = "画一下昨天产量趋势";
        await vm.SendCommand.ExecuteAsync(null);

        Assert.True(vm.HasError);
        var reply = vm.Messages[1];
        Assert.True(reply.HasChart);
        Assert.Equal("", reply.Text);
    }

    private static string LineArgs() => """
    {
      "type": "line",
      "title": "产量趋势",
      "labels": "[\"08:00\",\"09:00\"]",
      "series": "[{\"name\":\"产量\",\"values\":[10,20]}]"
    }
    """;

    private static AppSettings RemoteSettings()
    {
        var settings = new AppSettings();
        settings.AiModel.Enabled = true;
        settings.AiModel.EndpointUrl = "http://127.0.0.1:9/";
        settings.AiModel.ApiKey = "test-key";
        settings.AiModel.ModelName = "test-model";
        return settings;
    }

    private sealed class ChartChat : ILocalLlamaChatClient
    {
        private readonly string _chartArgs;
        private readonly string _reply;
        private int _round;

        public ChartChat(string chartArgs, string reply)
        {
            _chartArgs = chartArgs;
            _reply = reply;
        }

        public Task<string> CompleteAsync(LlmEndpoint endpoint, string system, string user, CancellationToken cancellationToken = default)
            => Task.FromResult(_reply);

        public async IAsyncEnumerable<string> StreamAsync(
            LlmEndpoint endpoint,
            string system,
            string user,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return _reply;
            await Task.CompletedTask;
        }

        public async IAsyncEnumerable<AssistantChatDelta> StreamRoundAsync(
            LlmEndpoint endpoint,
            IReadOnlyList<AssistantChatMessage> messages,
            IReadOnlyList<AssistantToolSpec> tools,
            bool allowTools,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            if (_round++ == 0)
                yield return new AssistantChatDelta(null, [new AssistantToolCall("c1", "render_chart", _chartArgs)]);
            else if (_reply.Length > 0)
                yield return new AssistantChatDelta(_reply, null);
            await Task.CompletedTask;
        }
    }

    private sealed class ChartBroker : IAssistantToolBroker
    {
        public IReadOnlyList<AssistantToolSpec> Tools => AssistantToolCatalog.All;

        public List<string> Results { get; } = [];

        public string Execute(
            string name,
            string argumentsJson,
            DateTime now,
            string? selectedDeviceName,
            string userQuestion,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = name == AssistantChartFactory.ToolName
                ? AssistantChartFactory.Describe(argumentsJson)
                : "合格 10 件";
            Results.Add(result);
            return result;
        }
    }
}
