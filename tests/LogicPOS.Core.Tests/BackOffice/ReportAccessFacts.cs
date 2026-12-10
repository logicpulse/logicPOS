using LogicPOS.Core.BackOffice;
using LogicPOS.Core.FrontOffice;

namespace LogicPOS.Core.Tests.BackOffice;

public sealed class ReportAccessFacts
{
    [Fact]
    public void Receipts_list_needs_its_own_permission()
    {
        Assert.Equal("REPORT_RECEIPTS_LIST", ReportAccess.RequiredPermission("receipts-list"));
    }

    [Fact]
    public void Profile_without_the_permission_does_not_see_receipts_list_but_keeps_the_other_reports()
    {
        var visible = ReportAccess.Visible(ReportCatalog.All, FrontOfficeAccess.None.Allows);

        Assert.DoesNotContain(visible, item => item.Key == "receipts-list");
        Assert.Contains(visible, item => item.Key == "customer-balance-summary");
        Assert.Equal(ReportCatalog.All.Count - 1, visible.Count);
    }

    [Fact]
    public void Profile_with_the_permission_sees_receipts_list()
    {
        var visible = ReportAccess.Visible(ReportCatalog.All, token => token == "REPORT_RECEIPTS_LIST");

        Assert.Contains(visible, item => item.Key == "receipts-list");
    }

    [Fact]
    public void Unrestricted_access_sees_the_whole_catalog()
    {
        var visible = ReportAccess.Visible(ReportCatalog.All, FrontOfficeAccess.All.Allows);

        Assert.Equal(ReportCatalog.All.Count, visible.Count);
    }
}
