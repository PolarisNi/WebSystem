using System.Reflection;

namespace WebSystem.Data;

/// <summary>
/// 读取程序集内嵌的答题建表 SQL 脚本
/// </summary>
public static class QuizSchema
{
    public static string Sql { get; } = Read();

    private static string Read()
    {
        var name = typeof(QuizSchema).Assembly.GetManifestResourceNames()
            .Single(resource => resource.EndsWith("QuizSchema.sql", StringComparison.Ordinal));
        using var stream = typeof(QuizSchema).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("缺少答题建表脚本。");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
