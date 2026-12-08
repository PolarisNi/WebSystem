using Microsoft.Data.SqlClient;

namespace WebSystem.Data;

/// <summary>
/// 数据库连接工厂，负责打开业务库及 master 系统库连接
/// </summary>
public sealed class AppDb(IConfiguration configuration)
{
    private readonly string _connectionString = configuration.GetConnectionString("Default")
        ?? throw new InvalidOperationException("Missing ConnectionStrings:Default.");

    public SqlConnection OpenConnection()
    {
        var connection = new SqlConnection(_connectionString);
        connection.Open();
        return connection;
    }

    public SqlConnection OpenMasterConnection()
    {
        var builder = new SqlConnectionStringBuilder(_connectionString)
        {
            InitialCatalog = "master"
        };
        var connection = new SqlConnection(builder.ConnectionString);
        connection.Open();
        return connection;
    }
}
