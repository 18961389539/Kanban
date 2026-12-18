using System.IO;
using Kanban.Collector.Core.Services;
using MainAPP.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace MainAPP.Tests.Unit;

[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public sealed class AssistantSqlExecutorTests : IDisposable
{
    private readonly string _dir;
    private readonly AssistantSqlExecutor _executor;

    public AssistantSqlExecutorTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "kanban-sql-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        var settings = new AppSettings { ConfigDirectory = _dir };
        _executor = new AssistantSqlExecutor(settings, NullLogger<AssistantSqlExecutor>.Instance);
        using var connection = new SqliteConnection($"Data Source={Path.Combine(_dir, "work_orders.db")}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            "CREATE TABLE WorkOrders (Id INTEGER PRIMARY KEY, OrderNo TEXT NOT NULL, Status TEXT);" +
            "INSERT INTO WorkOrders VALUES (1, 'WO-1', 'Open'), (2, 'WO-2', 'Open');";
        command.ExecuteNonQuery();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch
        {
            // 临时目录清理失败不影响测试结果。
        }
    }

    [Fact]
    public void Query_ReturnsHeaderRowsAndCount()
    {
        var result = _executor.Execute("query_sql", "work_orders", "SELECT Id, OrderNo FROM WorkOrders ORDER BY Id", CancellationToken.None);

        Assert.Contains("Id | OrderNo", result, StringComparison.Ordinal);
        Assert.Contains("1 | WO-1", result, StringComparison.Ordinal);
        Assert.Contains("2 | WO-2", result, StringComparison.Ordinal);
        Assert.Contains("共 2 行", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Query_IgnoresKeywordsInStringsAndComments_AndReadsAllowsSchemaLookup()
    {
        var result = _executor.Execute(
            "query_sql",
            "work_orders",
            "SELECT 'DELETE FROM WorkOrders' AS note, (SELECT COUNT(*) FROM sqlite_master WHERE type = 'table') AS tables -- DROP TABLE WorkOrders\n;",
            CancellationToken.None);

        Assert.Contains("DELETE FROM WorkOrders", result, StringComparison.Ordinal);
        Assert.Contains("| 1", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Query_RejectsWritesMultipleStatementsAndUnknownDatabases()
    {
        Assert.Contains("只支持 SELECT", _executor.Execute("query_sql", "work_orders", "DELETE FROM WorkOrders", CancellationToken.None), StringComparison.Ordinal);
        Assert.Contains("一次只能执行一条", _executor.Execute("query_sql", "work_orders", "SELECT 1; DROP TABLE WorkOrders", CancellationToken.None), StringComparison.Ordinal);
        Assert.Contains("没有这个数据库", _executor.Execute("query_sql", "settings", "SELECT 1", CancellationToken.None), StringComparison.Ordinal);
        Assert.Contains("数据库文件不存在", _executor.Execute("query_sql", "quality", "SELECT 1", CancellationToken.None), StringComparison.Ordinal);
        Assert.Equal(2, CountRows());
    }

    [Fact]
    public void Query_CapsRowsAtMaxReadRows()
    {
        using (var connection = new SqliteConnection($"Data Source={Path.Combine(_dir, "work_orders.db")}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                "WITH RECURSIVE seq(n) AS (SELECT 1 UNION ALL SELECT n + 1 FROM seq WHERE n < 260) " +
                "INSERT INTO WorkOrders (OrderNo, Status) SELECT 'WO-' || n, 'Open' FROM seq;";
            command.ExecuteNonQuery();
        }

        var result = _executor.Execute("query_sql", "work_orders", "SELECT OrderNo FROM WorkOrders", CancellationToken.None);

        Assert.Contains($"只列前 {AssistantSqlExecutor.MaxReadRows} 行", result, StringComparison.Ordinal);
        var dataLines = result.Split('\n').Length - 2;
        Assert.Equal(AssistantSqlExecutor.MaxReadRows, dataLines);
    }

    [Fact]
    public void Write_UpdatesAndInsertsWithReportedCount()
    {
        var update = _executor.Execute("execute_sql", "work_orders", "UPDATE WorkOrders SET Status = 'Closed' WHERE Id = 1", CancellationToken.None);
        var insert = _executor.Execute("execute_sql", "work_orders", "INSERT INTO WorkOrders (Id, OrderNo, Status) VALUES (3, 'WO-3', 'Open')", CancellationToken.None);

        Assert.Contains("影响 1 行", update, StringComparison.Ordinal);
        Assert.Contains("影响 1 行", insert, StringComparison.Ordinal);
        Assert.Equal(3, CountRows());
        Assert.Contains("Closed", _executor.Execute("query_sql", "work_orders", "SELECT Status FROM WorkOrders WHERE Id = 1", CancellationToken.None), StringComparison.Ordinal);
    }

    [Fact]
    public void Write_RejectsDdlAndWherelessUpdates()
    {
        Assert.Contains("只支持 INSERT", _executor.Execute("execute_sql", "work_orders", "DROP TABLE WorkOrders", CancellationToken.None), StringComparison.Ordinal);
        Assert.Contains("必须带 WHERE", _executor.Execute("execute_sql", "work_orders", "UPDATE WorkOrders SET Status = 'X'", CancellationToken.None), StringComparison.Ordinal);
        Assert.Contains("必须带 WHERE", _executor.Execute("execute_sql", "work_orders", "DELETE FROM WorkOrders", CancellationToken.None), StringComparison.Ordinal);
        Assert.Contains("一次只能执行一条", _executor.Execute("execute_sql", "work_orders", "DELETE FROM WorkOrders WHERE Id = 1; DROP TABLE WorkOrders", CancellationToken.None), StringComparison.Ordinal);
        Assert.Contains("一次只能执行一条", _executor.Execute("execute_sql", "work_orders", "DELETE FROM WorkOrders WHERE Id = 1; DELETE FROM WorkOrders WHERE Id = 2", CancellationToken.None), StringComparison.Ordinal);
        Assert.Equal(2, CountRows());
    }

    [Fact]
    public void Write_RollsBackWhenAffectedRowsExceedTheCap()
    {
        using (var connection = new SqliteConnection($"Data Source={Path.Combine(_dir, "work_orders.db")}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                "WITH RECURSIVE seq(n) AS (SELECT 1 UNION ALL SELECT n + 1 FROM seq WHERE n < 510) " +
                "INSERT INTO WorkOrders (OrderNo, Status) SELECT 'WO-' || n, 'Open' FROM seq;";
            command.ExecuteNonQuery();
        }

        var result = _executor.Execute("execute_sql", "work_orders", "DELETE FROM WorkOrders WHERE Id > 0", CancellationToken.None);

        Assert.Contains("已回滚", result, StringComparison.Ordinal);
        Assert.Equal(512, CountRows());
    }

    private long CountRows()
    {
        using var connection = new SqliteConnection($"Data Source={Path.Combine(_dir, "work_orders.db")}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM WorkOrders;";
        return (long)command.ExecuteScalar()!;
    }
}
