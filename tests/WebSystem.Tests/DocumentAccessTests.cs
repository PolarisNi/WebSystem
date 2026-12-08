using WebSystem.Services;

namespace WebSystem.Tests;

public sealed class DocumentAccessTests
{
    [Theory]
    [InlineData(false, true, false, false, false)]
    [InlineData(true, true, false, false, true)]
    [InlineData(true, false, true, false, true)]
    [InlineData(true, false, false, true, true)]
    [InlineData(true, false, false, false, false)]
    public void EditRequiresAnExistingDocumentAndAGrantedRole(
        bool exists, bool isAdmin, bool isCreator, bool invited, bool expected)
    {
        Assert.Equal(expected, DocumentAccess.CanEdit(exists, isAdmin, isCreator, invited));
    }

    [Theory]
    [InlineData(true, true, false, true)]
    [InlineData(true, false, true, true)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, true, false)]
    public void DeleteAndInviteStayWithAdminOrCreator(bool exists, bool isAdmin, bool isCreator, bool expected)
    {
        Assert.Equal(expected, DocumentAccess.CanDelete(exists, isAdmin, isCreator));
        Assert.Equal(expected, DocumentAccess.CanInvite(exists, isAdmin, isCreator));
    }

    [Fact]
    public void RevokeSkipsAdminAndCreator()
    {
        Assert.False(DocumentAccess.CanRevoke(true, false));
        Assert.False(DocumentAccess.CanRevoke(false, true));
        Assert.True(DocumentAccess.CanRevoke(false, false));
    }
}
