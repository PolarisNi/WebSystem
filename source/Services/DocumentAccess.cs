namespace WebSystem.Services;

/// <summary>
/// 在线表格编辑与删除权限判定辅助类
/// </summary>
public static class DocumentAccess
{
    public static bool CanEdit(bool documentExists, bool isAdmin, bool isCreator, bool invitedCanEdit)
        => documentExists && (isAdmin || isCreator || invitedCanEdit);

    public static bool CanDelete(bool documentExists, bool isAdmin, bool isCreator)
        => documentExists && (isAdmin || isCreator);

    public static bool CanInvite(bool documentExists, bool isAdmin, bool isCreator)
        => documentExists && (isAdmin || isCreator);

    public static bool CanRevoke(bool isAdminTarget, bool isCreatorTarget)
        => !isAdminTarget && !isCreatorTarget;
}
