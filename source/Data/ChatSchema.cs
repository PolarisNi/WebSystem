using System.Reflection;

namespace WebSystem.Data;

/// <summary>
/// 读取程序集内嵌的即时聊天建表 SQL 脚本
/// </summary>
public static class ChatSchema
{
    public static string Sql { get; } = Read();

    private static string Read()
    {
        var name = typeof(ChatSchema).Assembly.GetManifestResourceNames()
            .Single(resource => resource.EndsWith("ChatSchema.sql", StringComparison.Ordinal));
        using var stream = typeof(ChatSchema).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("缺少即时聊天建表脚本。");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
